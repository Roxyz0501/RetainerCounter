using RetainerCounter;

internal static class SelectionChecks
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            checks++;
        }
        var ordinary = new Stack(0, 0, 31, 5, false, "1/0");
        var hq = ordinary with { Hq = true, Slot = 1 };
        var secondKind = ordinary with { ItemId = 91, Hq = true, Slot = 2 };
        var special = ordinary with { ItemId = 72, Slot = 3, Fingerprint = "protected" };
        var extra = ordinary with { Bag = 3, Slot = 34, Quantity = 17 };
        var denied = extra with { Bag = 1, Fingerprint = "protected" };
        var stale = hq with { Quantity = 1 };
        bool Safe(Stack item) => item.Fingerprint == "1/0";
        BagFile Bag(ulong cid, params Stack[] stacks) =>
            new() { Inventory = new Snapshot(cid, "Same Name", cid.ToString(), stacks) };

        BagFile[] archive =
        [
            Bag(11, ordinary, hq, secondKind, special),
            Bag(12, ordinary, hq, secondKind, extra, denied),
            Bag(13, extra, denied, hq),
            Bag(14, hq, special with { Fingerprint = "1/0" }),
            new(),
        ];
        var chosen = new Dictionary<ulong, HashSet<Stack>>
        {
            [11] = [ordinary, secondKind, special, stale],
            [12] = [hq, secondKind, ordinary with { ItemId = 99 }],
        };
        var source = chosen[11].ToHashSet();
        var originalTarget = chosen[12].ToHashSet();
        var added = Selection.AddMatching(11, chosen[11], archive, chosen, Safe, true, false);
        Check(added == 2, "Count newly selected stacks across characters");
        Check(source.SetEquals(chosen[11]), "Preserve source selections");
        Check(originalTarget.IsSubsetOf(chosen[12]) && chosen[12].Contains(extra), "Add all matching stacks without deleting selections");
        Check(!chosen[12].Contains(ordinary), "Never silently replace a changed item at a selected location");
        Check(chosen[13].SetEquals([extra]), "Match base ID and quality independently of bag, slot and quantity");
        Check(!chosen.ContainsKey(14), "Skip unavailable source stacks and avoid creating empty targets");
        Check(Selection.AddMatching(11, chosen[11], archive, chosen, Safe, true, false) == 0, "Repeated selection adds no duplicates");
        Check(Selection.AddMatching(99, source, archive, chosen, Safe, true, true) == 0, "Missing source cannot propagate");
        Check(Selection.AddMatching(11, [], archive, chosen, Safe, true, true) == 0, "Empty source selection");
        Check(Selection.AddMatching(11, [stale, special], archive, chosen, Safe, true, true) == 0, "Reject stale or unsellable source");
        Check(Selection.AddMatching(11, [hq], archive, chosen, Safe, true, false) == 2 &&
              chosen[13].Contains(hq) && chosen[14].Contains(hq), "Explicit HQ selection selects HQ copies on other characters");
        BagFile[] both = [Bag(1, ordinary, extra, hq), Bag(2, ordinary, extra, hq)];
        foreach (var scope in new[] { false, true })
            foreach (var qualities in new[] { false, true })
            {
                var set = new Dictionary<ulong, HashSet<Stack>> { [1] = [ordinary] };
                int result = Selection.AddMatching(1, set[1], both, set, Safe, scope, qualities);
                int current = qualities ? 3 : 2;
                Check(result == (scope ? 2 * current : current) - 1 &&
                      set[1].Count == current && set[1].Contains(hq) == qualities &&
                      (scope ? set[2].SetEquals(set[1]) : !set.ContainsKey(2)), "All four scope/quality combinations");
                Check(Selection.AddMatching(1, set[1], both, set, Safe, scope, qualities) == 0, "Repeat across both scopes and qualities");
            }
        return checks;
    }
}
