using RetainerCounter;

int checks = SelectionChecks.Run();
void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException(label);
    checks++;
}

var nq = new Stack(0, 0, 451, 5, false, "1/0");
var hq = nq with { Hq = true, Slot = 2 };
Line SellLine(ulong cid, Stack? item = null) => new(cid, "Sample Character", "World" + cid, item ?? nq, 10);

void RouteChecks()
{
    var port = new Desk();
    var run = new Batch(port);
    port.Bags[1] = [hq, nq];
    port.Bags[2] = [nq];
    run.Start([SellLine(2), SellLine(1, hq), SellLine(1)], 0);
    long tick = 0;
    void Step() => run.Tick(++tick);
    void Complete(ulong cid, Stack item)
    {
        Check(run.Phase == Stage.Receipt && run.Current?.Cid == cid && run.Current.Item == item, "character and slot order");
        var sale = port.Journal.Last();
        Check(sale.Action == "intent" && sale.Id != Guid.Empty && sale.Line == run.Current, "durable intent precedes sell");
        port.Bags[cid] = port.Bags[cid].Where(s => s != item).ToArray();
        port.Gil += 10u * (uint)item.Quantity;
        Step();
        Check(port.Journal.Last() == (sale.Id, sale.Line, "confirmed"), "receipt has same transaction and item");
    }
    Step(); Step(); Step();
    Complete(1, nq);
    Check(run.Remaining == 2 && run.DisplayLine?.Item == hq, "remaining includes the next stack and other characters");
    Step();
    Check(run.Remaining == 2, "pending receipt still counts");
    Complete(1, hq);
    Check(run.Remaining == 1 && run.DisplayLine?.Cid == 1, "closing retains the outgoing character");
    Step(); Step();
    Check(run.DisplayLine?.Cid == 2 && run.Remaining == 1, "switch shows the destination");
    Check(run.Phase == Stage.Arrival && port.Switches.SequenceEqual([2UL]) && port.Releases == 1, "one switch after first retainer released");
    run.Logout(); port.Cid = 0; Step();
    Check(run.Phase == Stage.Arrival && port.Sales.Count == 2, "logout during requested switch");
    port.Cid = 2; port.SnapshotCid = 1; Step();
    Check(run.Phase == Stage.Arrival, "stale previous character inventory is not accepted");
    port.SnapshotCid = null; Step(); Step(); Step(); Step();
    Complete(2, nq);
    Check(run.Remaining == 0 && run.DisplayLine?.Cid == 2, "last close shows zero remaining");
    Step();
    Check(!run.Active && run.Message == "Finished" && run.Confirmed == 3 && run.Skipped == 0 &&
          port.Starts == 2 && port.Releases == 2 && port.Sales.Count == 3, "two characters complete without duplicate sales");

    foreach (var wrong in new[] { true, false })
    {
        port = new Desk();
        run = new Batch(port);
        run.Start([SellLine(2)], 0); run.Tick(1);
        if (wrong) { port.Cid = 3; run.Tick(2); } else run.Tick(180_001);
        run.Tick(360_002);
        Check(!run.Active && run.Message == (wrong ? "ChangedCharacter" : "TravelTimeout") &&
              port.Switches.Count == 1 && port.Sales.Count == 0, "wrong content ID or travel timeout stops");
    }
}

(Desk Host, Batch Run) Open(Stack[]? items = null)
{
    var port = new Desk();
    port.Bags[1] = items ?? [nq, hq];
    var run = new Batch(port);
    run.Start([SellLine(1)], 0);
    run.Tick(1); run.Tick(2);
    if (run.Phase != Stage.Check) throw new InvalidOperationException("Desk did not open");
    return (port, run);
}

void ReceiptChecks()
{
    foreach (string change in new[] { "removed", "moved", "quantity", "quality", "fingerprint", "protected", "item" })
    {
        var (port, run) = Open();
        if (change == "protected") port.Allow = false;
        else port.Bags[1] = change switch
        {
            "removed" => [],
            "moved" => [nq with { Slot = 3 }],
            "quantity" => [nq with { Quantity = 4 }],
            "quality" => [nq with { Hq = true }],
            "item" => [nq with { ItemId = 849 }],
            _ => [nq with { Fingerprint = "protected" }],
        };
        run.Tick(3); run.Tick(4);
        Check(run.Skipped == 1 && run.Remaining == 0 && run.Confirmed == 0 && !run.Active && port.Sales.Count == 0 &&
              port.Journal.Count == 0 && port.Releases == 1, "skip changed or excluded stack: " + change);
    }

    foreach (string missing in new[] { "wallet", "retainer", "count", "empty", "amount", "negative" })
    {
        var other = nq with { Slot = 1, Quantity = 3 };
        var (port, run) = Open([nq, other, hq]);
        run.Tick(3);
        port.Bags[1] = [other, hq];
        port.Gil += 50;
        if (missing == "retainer") port.Retainer++;
        if (missing == "amount") port.Gil++;
        if (missing == "negative") port.Gil -= 100;
        if (missing == "count") port.Bags[1] = [other with { Quantity = other.Quantity + 1 }, hq];
        if (missing == "empty") port.Bags[1] = [nq, other, hq];
        if (missing == "wallet") port.NoWallet = true;
        for (int i = 4; i < 12; i++) run.Tick(i);
        run.Tick(16_000); run.Tick(32_000);
        Check(!run.Active && run.Message == "Uncertain" && port.Journal.Count == 1 &&
              port.Sales.Count == 1 && run.Confirmed == 0 && port.Releases == 1,
              "ambiguous sale never automatically retried: " + missing);
    }
    {
        var (port, run) = Open();
        run.Tick(3); run.Stop();
        Check(run.Message == "Uncertain" && port.Releases == 1 && port.Sales.Count == 1, "cancel after submission");
        run.Stop(); run.Tick(33);
        Check(port.Releases == 1 && port.Sales.Count == 1, "cancel idempotence");
    }
    {
        var (port, run) = Open();
        run.Stop(); run.Tick(33);
        Check(run.Message == "Stopped" && port.Sales.Count == 0 && port.Releases == 1, "cancel before submission");
    }
    {
        var (port, run) = Open();
        run.Tick(3); run.Logout();
        Check(run.Message == "Uncertain" && port.Sales.Count == 1 && port.Releases == 1, "unexpected logout in flight");
    }
    {
        var (port, run) = Open();
        port.Gil = 999_999_950; run.Tick(3);
        Check(run.Message == "GilLimit" && port.Sales.Count == 0 && port.Journal.Count == 0, "retainer gil cap");
    }
    {
        var (port, run) = Open();
        port.Retainer = 0; run.Tick(3); run.Tick(16_000);
        Check(port.Sales.Count == 0 && port.Journal.Count == 0, "unknown retainer identity");
    }
    {
        var (port, run) = Open();
        port.ThrowOnRecord = true;
        try { run.Tick(3); } catch (IOException) { }
        Check(!run.Active && port.Sales.Count == 0 && port.Releases == 1, "failed intent persistence blocks sale");
    }
    {
        var (port, run) = Open();
        run.Tick(3); port.Allow = false; run.Tick(4);
        Check(!run.Active && port.ConfirmPrompts == 0 && port.Sales.Count == 1, "protection added before confirmation");
    }
    foreach (var invalid in new[]
         {
             new[] { SellLine(0) }, [SellLine(1), SellLine(1)], [SellLine(1) with { Price = 0 }],
             [SellLine(1, nq with { Quantity = 0 })], [SellLine(1, nq with { ItemId = 0 })],
             [SellLine(1, nq with { Slot = 35 })], [SellLine(1, nq with { Bag = -1 })],
         })
    {
        var port = new Desk();
        var run = new Batch(port);
        try { run.Start(invalid, 0); } catch (ArgumentException) { }
        Check(!run.Active && port.Sales.Count == 0, "malformed plan rejected");
    }
}

void StorageChecks(string root)
{
    long now = 0;
    var path = Path.Combine(root, "prefs.json");
    bool Valid(Preferences value) => value.Version == 1;
    using (var store = new Store<Preferences>(path, Valid, clock: () => now))
    {
        store.Tick(); now = 60_000; store.Tick();
        Check(store.Writes == 0 && !File.Exists(path), "unchanged cycles perform no writes");
        store.Edit(p => p.Language = "en"); store.Edit(p => p.Language = "ja");
        now += 59_999; store.Tick(); Check(store.Writes == 0, "autosave waits 60 seconds");
        now++; store.Tick(); Check(store.Writes == 1 && store.LogicalBytes == new FileInfo(path).Length, "coalesced single write");
        store.Edit(p => p.Language = "de"); store.Edit(p => p.Language = "ja");
        now += 60_000; store.Tick();
        Check(store.Writes == 1, "reverted setting has no write");
        foreach (string language in new[] { "fr", "de", "en", "ko" }) { store.Edit(p => p.Language = language); store.Flush(); }
        Check(store.Writes == 5 && Directory.GetFiles(root, "*.bak.*").Length == 3, "retain three backup generations");
        store.Edit(p => p.Language = "ja");
    }
    using (var saved = new Store<Preferences>(path, Valid))
        Check(saved.Value.Language == "ja" && saved.Writes == 0, "shutdown flush and unchanged startup");
    File.WriteAllText(path, "{");
    using (var restored = new Store<Preferences>(path, Valid))
        Check(restored.Value.Language == "ko" && restored.Writes == 1 && restored.Notice == "ConfigRecovered", "repair invalid primary from latest valid copy");
    File.WriteAllText(path, """{"Version":99}""");
    using (var newer = new Store<Preferences>(path, Valid))
    {
        newer.Edit(p => p.Language = "ko"); newer.Flush();
        Check(newer.IsReadOnly && newer.Writes == 0 && File.ReadAllText(path) == """{"Version":99}""", "future version preserved");
    }
    bool failing = true;
    using (var retry = new Store<Preferences>(Path.Combine(root, "blocked.json"), Valid, beforeCommit: () =>
        { if (failing) throw new IOException("Synthetic failure"); }))
    {
        retry.Edit(p => p.Notify = false);
        for (int i = 0; i < 8; i++) retry.Flush();
        Check(retry.Attempts == 3 && retry.Writes == 0 && retry.Notice == "ConfigSaveStopped", "bounded retry");
        failing = false; retry.Retry();
        Check(retry.Writes == 1 && retry.Attempts == 4, "explicit retry after storage recovers");
    }
    var dir = Path.Combine(root, "bags");
    var snap = new Snapshot(1, "Example", "World", [nq]);
    using (var archive = new InventoryArchive(dir, (_, _) => { }))
    {
        archive.Accept(snap); archive.Flush();
        var first = archive.Get(1)!.ChangedAt;
        var file = Directory.GetFiles(dir, "*.json").Single();
        var stamp = File.GetLastWriteTimeUtc(file);
        for (int i = 0; i < 4; i++) { archive.Accept(snap with { Stacks = [nq with { }] }); archive.Flush(); }
        Check(archive.Get(1)!.ChangedAt == first && File.GetLastWriteTimeUtc(file) == stamp &&
              Directory.GetFiles(dir).Length == 1, "no repeated snapshot writes or backup rotation");
        foreach (var malformed in new[] { snap with { Cid = 0 }, snap with { Name = "" },
                     snap with { Stacks = [nq, nq with { ItemId = 99 }] }, snap with { Stacks = [nq with { Bag = 4 }] } })
        {
            Check(!InventoryArchive.Valid(malformed), "reject malformed snapshots");
            archive.Accept(malformed);
        }
        archive.Accept(snap with { Stacks = [hq] });
    }
    using (var archive = new InventoryArchive(dir, (_, _) => { }))
        Check(archive.Get(1)?.Inventory?.Stacks.SequenceEqual([hq]) == true, "load persisted changed snapshot");
    File.Delete(Directory.GetFiles(dir, "*.json").Single());
    using (var recovered = new InventoryArchive(dir, (_, _) => { }))
        Check(recovered.Get(1)?.Inventory?.Stacks.SequenceEqual([nq]) == true, "backup-only character recovery");
}

RouteChecks();
ReceiptChecks();
PlaybackChecks.Run(Check);
var scratch = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "synthetic-" + Guid.NewGuid().ToString("N")));
try
{
    StorageChecks(scratch.FullName);
    var day = new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero);
    var journal = new SaleJournal(scratch.FullName);
    var id = Guid.NewGuid();
    journal.Append(day, id, SellLine(1), "intent");
    journal.Append(day.AddSeconds(2).ToOffset(TimeSpan.FromHours(9)), id, SellLine(1), "confirmed");
    string first = Path.Combine(scratch.FullName, "2026-12-31.jsonl");
    string second = Path.Combine(scratch.FullName, "2027-01-01.jsonl");
    var intent = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(first))!;
    var confirmed = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(second))!;
    Check((string?)intent["action"] == "intent" && (string?)confirmed["action"] == "confirmed", "UTC midnight split");
    Check((Guid?)intent["transaction"] == id && (Guid?)confirmed["transaction"] == id, "cross-day transaction identity");
    File.AppendAllText(first, "truncated");
    journal.Append(day, Guid.NewGuid(), SellLine(2), "intent");
    var rows = File.ReadAllLines(first);
    Check(rows.Length == 3 && rows[1] == "truncated" && (ulong?)System.Text.Json.Nodes.JsonNode.Parse(rows[2])!["Cid"] == 2, "append after torn record");
}
finally { scratch.Delete(recursive: true); }
Console.WriteLine($"{checks} offline checks passed.");

namespace RetainerCounter
{
    internal enum DeskResult { Waiting, Done, Failed }

    internal sealed class Desk : ISaleHost
    {
        public ulong Cid { get; set; } = 1;
        public ulong? SnapshotCid { get; set; }
        public bool Ready { get; set; } = true;
        public bool TravelSafe => true;
        public bool Allow = true, NoWallet, ThrowOnRecord, WaitingForMenu;
        public int Starts, Releases, ConfirmPrompts, SellCalls, CloseCalls;
        public uint Gil = 100;
        public ulong Retainer = 101;
        public readonly List<ulong> Switches = [];
        public readonly List<Stack> Sales = [];
        public readonly Dictionary<ulong, Stack[]> Bags = [];
        public readonly List<(Guid Id, Line Line, string Action)> Journal = [];
        public bool Switch(Line line) { Switches.Add(line.Cid); return true; }
        public bool BeginDesk() { Starts++; return true; }
        public void Release() => Releases++;
        public DeskResult Prepare() => DeskResult.Done;
        public DeskResult Sell(Stack item)
        {
            if (Journal.LastOrDefault().Action != "intent") throw new InvalidOperationException("No durable intent before dispatch");
            SellCalls++;
            if (WaitingForMenu) return DeskResult.Waiting;
            Sales.Add(item);
            return DeskResult.Done;
        }
        public DeskResult Confirmation(Stack item) { ConfirmPrompts++; return DeskResult.Waiting; }
        public DeskResult Close() { CloseCalls++; return DeskResult.Done; }
        public Snapshot? Capture() => Bags.TryGetValue(Cid, out var items)
            ? new Snapshot(SnapshotCid ?? Cid, "Example", "World", items) : null;
        public bool Allowed(Line line) => Allow;
        public Wallet? Balance() => NoWallet ? null : new Wallet(Retainer, Gil);
        public void Record(Guid id, Line line, string action)
        {
            if (ThrowOnRecord) throw new IOException("Synthetic journal failure");
            Journal.Add((id, line, action));
        }
    }
}
