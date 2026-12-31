using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace RetainerCounter;

internal sealed class SaleHost(IClientState client, IPlayerState player, ICondition conditions,
    RetainerBridge bridge, RetainerDesk desk, InventoryReader inventory, string directory) : ISaleHost
{
    private readonly SaleJournal journal = new(directory);
    public ulong Cid => client.IsLoggedIn && player.IsLoaded ? player.ContentId : 0;
    private int releaseFailures;
    private bool deskClosed;
    private long clearSince;
    public bool ReleaseFailed => releaseFailures >= 3;
    public void RetryRelease() => releaseFailures = 0;
    public bool PendingClose { get; private set; }
    public bool Ready => !PendingClose && bridge.Ready;
    public bool TravelSafe => Cid != 0 && !client.IsGPosing && !client.IsPvP && conditions.Any()
        && conditions.OnlyAny(ConditionFlag.NormalConditions, ConditionFlag.UsingFashionAccessory);
    public bool Switch(Line line) => bridge.Switch(line.Cid, line.Name, line.World);
    public bool BeginDesk()
    {
        deskClosed = false;
        return TravelSafe && bridge.TryBeginBell();
    }
    public void Release()
    {
        desk.Reset();
        clearSince = 0;
        releaseFailures = 0;
        PendingClose = true;
        TryRelease();
    }

    public void TryRelease()
    {
        if (!PendingClose || ReleaseFailed) return;
        if (Cid != 0)
        {
            if (desk.BellOpen) { clearSince = 0; return; }
            if (!deskClosed)
            {
                var now = Environment.TickCount64;
                if (clearSince == 0) clearSince = now;
                if (now - clearSince < 1500) return;
            }
        }
        if (bridge.EndBell()) PendingClose = false;
        else ++releaseFailures;
    }
    public DeskResult Prepare() => desk.Prepare();
    public DeskResult Sell(Stack item) => desk.Sell(item);
    public DeskResult Confirmation(Stack item) => desk.Confirmation(item);
    public DeskResult Close()
    {
        var result = desk.Close();
        deskClosed = result == DeskResult.Done;
        return result;
    }
    public Snapshot? Capture() => inventory.Capture();
    public bool Allowed(Line line) => inventory.Sellable(line.Item) && inventory.UnitPrice(line.Item) == line.Price
        && !bridge.IsProtected(line.Item.ItemId);
    public Wallet? Balance() => desk.PlayerGil is { } gil && desk.RetainerId is var id && id != 0 ? new(id, gil) : null;

    public void Record(Guid id, Line line, string action) => journal.Append(DateTimeOffset.UtcNow, id, line, action);
}
