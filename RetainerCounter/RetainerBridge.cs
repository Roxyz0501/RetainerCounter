using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace RetainerCounter;

internal sealed record RetainerCharacter(ulong CID, string Name, string World);

internal sealed class RetainerBridge(IDalamudPluginInterface pi, ICommandManager commands) : IDisposable
{
    private readonly ICallGateSubscriber<bool> busy = pi.GetIpcSubscriber<bool>("AutoRetainer.PluginState.IsBusy");
    private readonly ICallGateSubscriber<bool> multi = pi.GetIpcSubscriber<bool>("AutoRetainer.GetMultiModeEnabled");
    private readonly ICallGateSubscriber<bool> suppressed = pi.GetIpcSubscriber<bool>("AutoRetainer.GetSuppressed");
    private readonly ICallGateSubscriber<bool, object> setSuppressed = pi.GetIpcSubscriber<bool, object>("AutoRetainer.SetSuppressed");
    private readonly ICallGateSubscriber<uint, bool> protectedItem = pi.GetIpcSubscriber<uint, bool>("AutoRetainer.PluginState.IsItemProtected");
    private readonly ICallGateSubscriber<List<ulong>> registered = pi.GetIpcSubscriber<List<ulong>>("AutoRetainer.GetRegisteredCIDs");
    private readonly ICallGateSubscriber<List<RetainerCharacter>> accountRoster = pi.GetIpcSubscriber<List<RetainerCharacter>>("AutoRetainer.GetCurrentSEAccountOfflineData");
    private readonly ICallGateSubscriber<List<RetainerCharacter>> legacyRoster = pi.GetIpcSubscriber<List<RetainerCharacter>>("AutoRetainer.GetConfig.OfflineData");
    private readonly ICallGateSubscriber<string, string, int?> switchProvider = pi.GetIpcSubscriber<string, string, int?>("Lifestream.ChangeCharacter");
    private enum BellPause { Idle, Held, Lost }
    private BellPause pause;

    public bool CanSwitch
    {
        get
        {
            try { return switchProvider.HasFunction; }
            catch (Exception) { return false; }
        }
    }

    // AutoRetainer's IsBusy also checks for active Lifestream work. All calls
    // here, including release, run on the framework thread.
    public bool Ready
    {
        get
        {
            try
            {
                if (!suppressed.HasFunction && pause == BellPause.Held) pause = BellPause.Lost;
                if (!busy.HasFunction || !multi.HasFunction || !suppressed.HasFunction ||
                    !setSuppressed.HasAction || !protectedItem.HasFunction) return false;
                var paused = suppressed.InvokeFunc();
                if (pause == BellPause.Held && !paused) pause = BellPause.Lost;
                return pause != BellPause.Lost && paused == (pause == BellPause.Held) &&
                    !busy.InvokeFunc() && !multi.InvokeFunc();
            }
            catch (Exception) { return false; }
        }
    }

    // Check a freshly requested registration before executing a character's
    // queue. AutoRetainer's command selects by address and takes its first
    // match, so an ambiguous address (even a blacklisted duplicate) is unsafe.
    public bool Known(ulong cid, string name, string world) => KnownAll([(cid, name, world)]);

    public bool KnownAll(IEnumerable<(ulong Cid, string Name, string World)> targets)
    {
        var requested = targets.ToArray();
        if (requested.Length == 0) return true;
        if (requested.Any(t => t.Cid == 0 || !ValidPart(t.Name) || !ValidPart(t.World))) return false;
        try
        {
            var roster = accountRoster.HasFunction ? accountRoster : legacyRoster;
            if (!registered.HasFunction || !roster.HasFunction) return false;
            var allowed = registered.InvokeFunc().ToHashSet();
            if (requested.Any(t => !allowed.Contains(t.Cid))) return false;
            var rows = roster.InvokeFunc().Where(row => row != null).ToArray();
            var byId = rows.ToLookup(row => row.CID);
            var byAddress = rows.ToLookup(row => $"{row.Name}@{row.World}", StringComparer.OrdinalIgnoreCase);
            foreach (var target in requested)
            {
                var matches = byId[target.Cid];
                if (matches.Count() != 1 || byAddress[$"{target.Name}@{target.World}"].Count() != 1)
                    return false;
                var match = matches.First();
                if (match.Name != target.Name || match.World != target.World) return false;
            }
            return true;
        }
        catch (Exception) { return false; }
    }

    public bool Switch(ulong cid, string name, string world)
    {
        try
        {
            if (pause != BellPause.Idle || !Ready || !CanSwitch || !Known(cid, name, world)) return false;
            // Dispatch once. AutoRetainer's command doesn't return its
            // internal relog result. The runner verifies the new content ID.
            return commands.ProcessCommand($"/autoretainer relog {name}@{world}");
        }
        catch (Exception) { return false; }
    }

    // The provider exposes a single transient suppression flag. Acquire only
    // from the unclaimed state, just before opening the bell.
    public bool TryBeginBell()
    {
        if (!Ready) return false;
        if (pause == BellPause.Held) return true;
        try
        {
            setSuppressed.InvokeAction(true);
            pause = BellPause.Held;
            if (Ready) return true;
        }
        catch (Exception) { }
        EndBell();
        return false;
    }

    public bool EndBell()
    {
        try
        {
            if (pause == BellPause.Held && suppressed.HasFunction && suppressed.InvokeFunc())
                setSuppressed.InvokeAction(false);
            pause = BellPause.Idle;
            return true;
        }
        catch (Exception) { return false; }
    }

    public bool IsProtected(uint baseItemId)
    {
        try { return baseItemId == 0 || !protectedItem.HasFunction || protectedItem.InvokeFunc(baseItemId); }
        catch (Exception) { return true; }
    }

    public void Dispose() => EndBell();

    private static bool ValidPart(string part) =>
        !string.IsNullOrWhiteSpace(part) && part.Length <= 64 && part == part.Trim() &&
        !part.Equals("Unknown", StringComparison.OrdinalIgnoreCase) &&
        !part.Any(c => c is '@' or '#' or '/' || char.IsControl(c));
}
