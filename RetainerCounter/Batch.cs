namespace RetainerCounter;

internal sealed record Line(ulong Cid, string Name, string World, Stack Item, uint Price);
internal readonly record struct Wallet(ulong RetainerId, uint Gil)
{
    public bool Credited(Wallet after, long amount) => RetainerId != 0 && RetainerId == after.RetainerId
        && amount > 0 && (long)after.Gil - Gil == amount;
}
internal interface ISaleHost
{
    ulong Cid { get; }
    bool Ready { get; }
    bool TravelSafe { get; }
    bool Switch(Line line);
    bool BeginDesk();
    void Release();
    DeskResult Prepare();
    DeskResult Sell(Stack item);
    DeskResult Confirmation(Stack item);
    DeskResult Close();
    Snapshot? Capture();
    bool Allowed(Line line);
    Wallet? Balance();
    void Record(Guid id, Line line, string action);
}

internal enum Stage { Idle, Route, Arrival, Opening, Check, Selling, Receipt, Closing }
internal sealed class Batch(ISaleHost host)
{
    private Line[] lines = [];
    private int index;
    private bool leased;
    private long deadline;
    private Guid transaction;
    private Wallet before;
    private ulong from;
    private int beforeCount;
    public int Confirmed { get; private set; }
    public int Skipped { get; private set; }
    public int Total => lines.Length;
    public Line? Current => index < Total ? lines[index] : null;
    public Stage Phase { get; private set; }
    public bool Active => Phase != Stage.Idle;
    public string Message { get; private set; } = "";
    public readonly List<(Line Item, string Status)> Results = [];

    public void Start(Line[] plan, long now)
    {
        if (Active || plan.Length == 0) return;
        if (plan.Any(l => l == null || l.Cid == 0 || l.Price == 0 || string.IsNullOrWhiteSpace(l.Name) ||
                string.IsNullOrWhiteSpace(l.World) || l.Item == null || l.Item.ItemId == 0 ||
                l.Item.Quantity is < 1 or > 9999 || l.Item.Bag is < 0 or > 3 || l.Item.Slot is < 0 or > 34 ||
                string.IsNullOrWhiteSpace(l.Item.Fingerprint)) ||
            plan.Select(l => (l.Cid, l.Item.Bag, l.Item.Slot)).Distinct().Count() != plan.Length)
            throw new ArgumentException("Invalid sale plan.");
        // Finish the logged-in character first and visit each remaining character only once.
        lines = plan.GroupBy(l => l.Cid).OrderByDescending(g => g.Key == host.Cid)
            .SelectMany(g => g.OrderBy(l => l.Item.Bag).ThenBy(l => l.Item.Slot)).ToArray();
        index = Confirmed = Skipped = 0;
        Results.Clear();
        Message = "";
        Next(Stage.Route, now, 20);
    }

    private void Next(Stage phase, long now, int seconds)
    {
        Phase = phase;
        deadline = now + seconds * 1000L;
    }

    public void Stop(string message = "Stopped")
    {
        if (!Active) return;
        if (Phase is Stage.Selling or Stage.Receipt)
        {
            Message = "Uncertain";
            if (Current is { } line) Results.Add((line, Message));
        }
        else Message = message;
        Phase = Stage.Idle;
        if (leased) { leased = false; host.Release(); }
    }

    public void Logout()
    {
        if (Phase != Stage.Arrival) Stop("ChangedCharacter");
    }

    public void Tick(long now)
    {
        if (!Active) return;
        try { Step(now); }
        catch { Stop("OperationFailed"); throw; }
    }

    private void Step(long now)
    {
        if (now >= deadline)
        {
            Stop(Phase switch { Stage.Arrival => "TravelTimeout", Stage.Opening => "DeskFailed", _ => "Timeout" });
            return;
        }
        var line = Current;
        if (Phase == Stage.Closing)
        {
            if (host.Cid != lines[index - 1].Cid || !host.Ready) { Stop("ChangedCharacter"); return; }
            var close = host.Close();
            if (close == DeskResult.Failed) { Stop("CloseFailed"); return; }
            if (close == DeskResult.Done)
            {
                leased = false;
                host.Release();
                if (line == null) Stop("Finished");
                else Next(Stage.Route, now, 20);
            }
            return;
        }
        if (line == null) { Stop("Finished"); return; }
        if (Phase == Stage.Route)
        {
            if (!host.Ready || host.Cid == 0) { Stop("ArBusy"); return; }
            if (host.Cid != line.Cid)
            {
                from = host.Cid;
                if (!host.TravelSafe || !host.Switch(line)) { Stop("TravelFailed"); return; }
                Next(Stage.Arrival, now, 180);
                return;
            }
            if (!host.BeginDesk()) { Stop("ArBusy"); return; }
            leased = true;
            Next(Stage.Opening, now, 45);
            return;
        }
        if (Phase == Stage.Arrival)
        {
            var cid = host.Cid;
            if (cid != 0 && cid != from && cid != line.Cid) { Stop("ChangedCharacter"); return; }
            if (cid == line.Cid && host.Ready && host.Capture()?.Cid == cid)
                Next(Stage.Route, now, 20);
            return;
        }
        if (host.Cid != line.Cid) { Stop("ChangedCharacter"); return; }
        if (!host.Ready) { Stop("ArBusy"); return; }
        if (Phase == Stage.Opening)
        {
            var result = host.Prepare();
            if (result == DeskResult.Failed) Stop("DeskFailed");
            if (result == DeskResult.Done) Next(Stage.Check, now, 15);
            return;
        }

        var live = host.Capture();
        if (live == null || live.Cid != line.Cid) return;
        var slot = Array.Find(live.Stacks, s => s.Bag == line.Item.Bag && s.Slot == line.Item.Slot);
        if (Phase == Stage.Receipt)
        {
            if (slot == line.Item && (!host.Allowed(line) || host.Confirmation(line.Item) == DeskResult.Failed))
            { Stop("Uncertain"); return; }
            var after = host.Balance();
            if (slot == null && Count(live, line.Item) == beforeCount - line.Item.Quantity &&
                after.HasValue && before.Credited(after.Value, (long)line.Price * line.Item.Quantity))
            {
                host.Record(transaction, line, "confirmed");
                Results.Add((line, "Sold"));
                Confirmed++;
                Advance(now);
            }
            return;
        }
        if (slot != line.Item || !host.Allowed(line))
        {
            if (Phase == Stage.Selling) { Stop("Uncertain"); return; }
            Results.Add((line, "Changed"));
            Skipped++;
            Advance(now);
            return;
        }
        if (Phase == Stage.Check)
        {
            var wallet = host.Balance();
            if (wallet is null || wallet.Value.RetainerId == 0) return;
            if ((long)wallet.Value.Gil + (long)line.Price * line.Item.Quantity > 999_999_999)
            { Stop("GilLimit"); return; }
            before = wallet.Value;
            beforeCount = Count(live, line.Item);
            transaction = Guid.NewGuid();
            host.Record(transaction, line, "intent");
            Next(Stage.Selling, now, 20);
        }
        else if (host.Balance() != before || Count(live, line.Item) != beforeCount)
        {
            Stop("Uncertain"); return;
        }
        var sell = host.Sell(line.Item);
        if (sell == DeskResult.Failed) Stop("SaleFailed");
        else if (sell == DeskResult.Done) Next(Stage.Receipt, now, 15);
    }

    private static int Count(Snapshot snapshot, Stack item) =>
        snapshot.Stacks.Where(s => s.ItemId == item.ItemId && s.Hq == item.Hq).Sum(s => s.Quantity);

    private void Advance(long now)
    {
        var previous = lines[index++];
        Next(index < Total && lines[index].Cid == previous.Cid ? Stage.Check : Stage.Closing, now, 30);
    }
}
