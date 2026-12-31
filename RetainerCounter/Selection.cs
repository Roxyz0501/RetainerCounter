namespace RetainerCounter;

internal static class Selection
{
    public static int AddMatching(ulong sourceCid, IEnumerable<Stack> sourceSelected,
        IEnumerable<BagFile> characters, Dictionary<ulong, HashSet<Stack>> selections, Func<Stack, bool> sellable,
        bool allCharacters, bool bothQualities)
    {
        var requested = sourceSelected.ToHashSet();
        if (requested.Count == 0) return 0;
        var snapshots = characters.Select(file => file.Inventory).OfType<Snapshot>().ToArray();
        var source = snapshots.FirstOrDefault(snapshot => snapshot.Cid == sourceCid);
        if (source == null) return 0;
        var kinds = source.Stacks.Where(item => requested.Contains(item) && sellable(item))
            .Select(item => (item.ItemId, !bothQualities && item.Hq)).ToHashSet();
        if (kinds.Count == 0) return 0;

        int added = 0;
        foreach (var target in snapshots)
        {
            if (!allCharacters && target.Cid != sourceCid) continue;
            selections.TryGetValue(target.Cid, out var selected);
            var occupied = selected?.Select(item => (item.Bag, item.Slot)).ToHashSet() ?? [];
            foreach (var item in target.Stacks)
            {
                if (!kinds.Contains((item.ItemId, !bothQualities && item.Hq)) ||
                    !sellable(item) || !occupied.Add((item.Bag, item.Slot)))
                    continue;
                selected ??= selections[target.Cid] = [];
                selected.Add(item);
                added++;
            }
        }
        return added;
    }
}
