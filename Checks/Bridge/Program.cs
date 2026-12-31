using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using RetainerCounter;

var cid = 42UL;
var target = new RetainerCharacter(cid, "Test Hero", "Home");
var rows = new List<RetainerCharacter> { target };
var ids = new List<ulong> { cid };
bool busy = false, multi = false, paused = false, switchAvailable = true, registered = true;
bool currentRosterAvailable = true;
int currentReads = 0, legacyReads = 0;
var protectedId = 100U;
var writes = new List<bool>();
var dispatches = new List<string>();
var channels = new Dictionary<string, object>
{
    ["AutoRetainer.GetRegisteredCIDs"] = Gate<ICallGateSubscriber<List<ulong>>>(() => ids, () => registered),
    ["AutoRetainer.GetCurrentSEAccountOfflineData"] = Gate<ICallGateSubscriber<List<RetainerCharacter>>>(
        () => { ++currentReads; return rows; }, () => currentRosterAvailable),
    ["AutoRetainer.GetConfig.OfflineData"] = Gate<ICallGateSubscriber<List<RetainerCharacter>>>(
        () => { ++legacyReads; return rows; }),
    ["AutoRetainer.PluginState.IsBusy"] = Gate<ICallGateSubscriber<bool>>(() => busy),
    ["AutoRetainer.GetMultiModeEnabled"] = Gate<ICallGateSubscriber<bool>>(() => multi),
    ["AutoRetainer.GetSuppressed"] = Gate<ICallGateSubscriber<bool>>(() => paused),
    ["Lifestream.ChangeCharacter"] = Gate<ICallGateSubscriber<string,string,int?>>(
        () => throw new Exception("Switch must go through AutoRetainer"), () => switchAvailable),
    ["AutoRetainer.SetSuppressed"] = Fake.For<ICallGateSubscriber<bool, object>>((m, a) =>
    {
        if (m.Name == "get_HasAction") return true;
        if (m.Name != "InvokeAction" || a is not [bool enabled]) throw new InvalidOperationException();
        writes.Add(enabled);
        paused = enabled;
        return null;
    }),
    ["AutoRetainer.PluginState.IsItemProtected"] = Fake.For<ICallGateSubscriber<uint, bool>>((m, a) =>
        m.Name switch { "get_HasFunction" => true, "InvokeFunc" => (uint)a[0]! == protectedId, _ => throw new InvalidOperationException() }),
};

var pi = Fake.For<IDalamudPluginInterface>((m, a) => m.Name == "GetIpcSubscriber" && a is [string name]
    ? channels[name] : throw new InvalidOperationException());
var commands = Fake.For<ICommandManager>((m, a) =>
{
    if (m.Name != "ProcessCommand" || a is not [string command]) throw new InvalidOperationException();
    dispatches.Add(command);
    return true;
});
using var bridge = new RetainerBridge(pi, commands);
bool Switch() => bridge.Switch(cid, target.Name, target.World);
int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    ++checks;
}

Check(bridge.Ready && bridge.Known(cid, target.Name, target.World), "idle registration");
Check(currentReads == 1 && legacyReads == 0, "prefer current account's roster");
var second = new RetainerCharacter(84, "Other Hero", "Home");
ids.Add(second.CID);
rows.Add(second);
Check(bridge.KnownAll([(cid, target.Name, target.World), (second.CID, second.Name, second.World)]) &&
    currentReads == 2 && legacyReads == 0, "two distinct targets use one roster read");
ids.Remove(second.CID);
rows.Remove(second);
currentRosterAvailable = false;
Check(bridge.Known(cid, target.Name, target.World) && legacyReads == 1, "old provider compatibility");
currentRosterAvailable = true;
Check(!bridge.Known(cid, target.Name, "Foreign"), "wrong world");
Check(!bridge.Known(cid, "Test\nHero", target.World), "malformed address");
Check(bridge.IsProtected(protectedId) && !bridge.IsProtected(200) && bridge.IsProtected(0), "provider item protection");
registered = false;
Check(!Switch(), "provider unavailable");
registered = true;
ids.Clear();
Check(!Switch(), "removed registration");
ids.Add(cid);
rows.Add(target with { CID = 9 });
Check(!Switch(), "same address with second CID");
rows[1] = target with { World = "Foreign" };
Check(!Switch(), "same CID with second address");
rows.RemoveAt(1);
switchAvailable = false;
Check(!bridge.CanSwitch && !Switch(), "switch provider unavailable");
switchAvailable = true;
Check(bridge.CanSwitch, "switch provider available");
multi = true;
Check(!bridge.Ready && !bridge.TryBeginBell() && !Switch(), "other multi mode session");
multi = false;
busy = true;
Check(!bridge.Ready && !bridge.TryBeginBell() && !Switch(), "other active process");
busy = false;
paused = true;
Check(!bridge.TryBeginBell() && bridge.EndBell() && paused && writes.Count == 0, "foreign pause preserved");
paused = false;
Check(bridge.TryBeginBell() && bridge.Ready && bridge.TryBeginBell(), "pause held once");
Check(!Switch() && dispatches.Count == 0 && writes.SequenceEqual([true]), "switch prevented while bell open");
Check(bridge.EndBell() && !paused && bridge.EndBell() && writes.SequenceEqual([true, false]), "restore once");
Check(Switch() && dispatches.SequenceEqual(["/autoretainer relog Test Hero@Home"]), "dispatch exact AutoRetainer command");
Check(bridge.TryBeginBell(), "reacquire");
paused = false;
Check(!bridge.Ready && !bridge.TryBeginBell(), "lost pause blocks further actions");
paused = true;
Check(bridge.EndBell() && paused && writes.Count == 3, "leave subsequent owner's pause alone");
paused = false;
Check(bridge.TryBeginBell(), "final acquire");
bridge.Dispose();
Check(!paused && writes[^1] == false, "dispose releases");
Console.WriteLine($"Passed {checks} bridge checks.");

static T Gate<T>(Func<object?> value, Func<bool>? available = null) where T : class =>
    Fake.For<T>((m, _) => m.Name switch {
        "get_HasFunction" => available?.Invoke() ?? true,
        "InvokeFunc" => value(),
        _ => throw new InvalidOperationException(m.Name)
    });

public class Fake : DispatchProxy
{
    private Func<MethodInfo, object?[], object?> dispatch = null!;

    public static T For<T>(Func<MethodInfo, object?[], object?> invoke) where T : class
    {
        var service = Create<T, Fake>();
        ((Fake)(object)service).dispatch = invoke;
        return service;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args) => dispatch(method!, args ?? []);
}
