namespace RetainerCounter;

internal sealed record Stack(int Bag, int Slot, uint ItemId, int Quantity, bool Hq, string Fingerprint);
internal sealed record Snapshot(ulong Cid, string Name, string World, Stack[] Stacks);
internal sealed class Preferences
{
    public int Version { get; set; } = 1;
    public string? Language { get; set; }
    public bool Notify { get; set; } = true;
}

internal sealed class BagFile
{
    public int Version { get; set; } = 1;
    public Snapshot? Inventory { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

internal sealed class InventoryArchive : IDisposable
{
    private const int Limit = 128;
    private readonly Dictionary<ulong, Store<BagFile>> files = [];
    private readonly string directory;
    private readonly Action<string, Exception?> report;
    public IEnumerable<BagFile> Characters => files.Values.Select(s => s.Value).Where(v => v.Inventory != null);

    public InventoryArchive(string directory, Action<string, Exception?> report)
    {
        this.directory = directory;
        this.report = report;
        if (!Directory.Exists(directory)) return;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json*"))
        {
            // Backup-only characters remain recoverable if their primary file disappeared.
            var stem = Path.GetFileName(path).Split('.')[0];
            if (stem.Length != 16 || !ulong.TryParse(stem, System.Globalization.NumberStyles.AllowHexSpecifier,
                    System.Globalization.CultureInfo.InvariantCulture, out var cid) || cid == 0 ||
                files.ContainsKey(cid)) continue;
            if (files.Count >= Limit) break;
            files[cid] = Open(cid);
        }
    }

    private Store<BagFile> Open(ulong cid) => new(Path.Combine(directory, $"{cid:X16}.json"),
        f => f.Inventory is { } c && c.Cid == cid && Valid(c), report);

    internal static bool Valid(Snapshot c) => c.Cid != 0 && !string.IsNullOrWhiteSpace(c.Name)
        && !string.IsNullOrWhiteSpace(c.World) && c.Name.Length <= 64 && c.World.Length <= 64
        && c.Stacks is {Length: <= 140} && c.Stacks.All(s => s != null && s.Bag is >= 0 and < 4
            && s.Slot is >= 0 and < 35 && s.ItemId > 0 && s.Quantity is > 0 and <= 9999
            && s.Fingerprint is {Length: <= 2048})
        && c.Stacks.Select(s => (s.Bag, s.Slot)).Distinct().Count() == c.Stacks.Length;

    public void Accept(Snapshot current)
    {
        if (!Valid(current)) return;
        if (!files.TryGetValue(current.Cid, out var file))
        {
            if (files.Count >= Limit) return;
            files.Add(current.Cid, file = Open(current.Cid));
        }
        var prior = file.Value.Inventory;
        if (prior != null && prior.Name == current.Name && prior.World == current.World
            && prior.Stacks.AsSpan().SequenceEqual(current.Stacks)) return;
        file.Edit(f => { f.Inventory = current; f.ChangedAt = DateTimeOffset.Now; });
    }

    public BagFile? Get(ulong cid) => files.GetValueOrDefault(cid)?.Value;
    public void Flush() { foreach (var file in files.Values) file.Flush(); }
    public void Retry() { foreach (var file in files.Values) file.Retry(); }
    public void Dispose() { foreach (var file in files.Values) file.Dispose(); }
}
