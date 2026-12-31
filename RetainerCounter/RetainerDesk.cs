using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RetainerCounter;

internal enum DeskResult { Waiting, Done, Failed }

internal sealed unsafe class RetainerDesk(IGameGui gui, IObjectTable objects, ITargetManager targets,
    ICondition conditions, IPlayerState player, IDataManager data, ISeStringEvaluator text, IKeyState keys)
{
    private enum Step { Idle, List, Menu, Inventory, Ready, Dismiss, Leave, ConfirmedDismissal, Closed }
    // AutoRetainer can map any key to its quick sell/entrust shortcuts.
    private readonly VirtualKey[] shortcutKeys = keys.GetValidVirtualKeys().Concat(keys.GetExtendedVirtualKeys()).Distinct().ToArray();
    private Step step;
    private ulong user, retainer;
    private nint inventoryWindow;
    private Stack? menuStack, dispatched;
    private uint menuOwner;
    private bool promptConfirmed;
    private long nextTalk;
    private int talkClicks;
    private string bellName = "";

    private AtkUnitBase* Window(string name)
    {
        var addon = gui.GetAddonByName<AtkUnitBase>(name);
        return addon != null && addon->IsReady && addon->IsVisible ? addon : null;
    }

    private AtkUnitBase* RetainerBag()
    {
        var addon = Window("InventoryRetainer");
        return addon != null ? addon : Window("InventoryRetainerLarge");
    }

    private AtkUnitBase* PlayerBag()
    {
        var addon = Window("Inventory");
        if (addon == null) addon = Window("InventoryLarge");
        return addon != null ? addon : Window("InventoryExpansion");
    }

    public bool BellOpen => conditions[ConditionFlag.OccupiedSummoningBell] || Window("RetainerList") != null ||
        RetainerBag() != null || Window("RetainerSellList") != null;

    private bool IsSession => user != 0 && player.IsLoaded && player.ContentId == user;
    private bool HasModal => Window("SelectYesno") != null || Window("InputNumeric") != null ||
        Window("Shop") != null || Window("RetainerSell") != null || Window("RetainerSellList") != null;

    private RetainerManager.Retainer* Active()
    {
        if (!IsSession || retainer == 0 || !conditions[ConditionFlag.OccupiedSummoningBell]) return null;
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady || manager->LastSelectedRetainerId != retainer) return null;
        var active = manager->GetActiveRetainer();
        return active != null && active->RetainerId == retainer ? active : null;
    }

    public ulong RetainerId => Active() == null ? 0 : retainer;

    public uint? PlayerGil
    {
        get
        {
            if (!Ready()) return null;
            var manager = InventoryManager.Instance();
            var currency = manager == null ? null : manager->GetInventoryContainer(InventoryType.Currency);
            return currency == null || !currency->IsLoaded || currency->Items == null || currency->Size <= 0
                ? null : manager->GetGil();
        }
    }

    public void Reset()
    {
        step = Step.Idle;
        user = retainer = 0;
        menuStack = dispatched = null;
        inventoryWindow = 0;
        menuOwner = 0;
        promptConfirmed = false;
        nextTalk = 0;
        talkClicks = 0;
    }

    public DeskResult Prepare()
    {
        if (!player.IsLoaded || player.ContentId == 0 || HasModal || Window("ContextMenu") != null) return DeskResult.Failed;
        if (step == Step.Idle)
        {
            // Start only a new interaction. A pre-existing bell could belong to the user or another plugin.
            if (BellOpen || Window("Talk") != null || Window("SelectString") != null) return DeskResult.Failed;
            var self = objects.LocalPlayer;
            var system = TargetSystem.Instance();
            if (self == null || system == null || conditions[ConditionFlag.InCombat] || conditions[ConditionFlag.Casting] ||
                conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51]) return DeskResult.Failed;
            if (bellName.Length == 0) bellName = data.GetExcelSheet<EObjName>().GetRow(2000401).Singular.ExtractText();
            var bell = objects.Where(o => o.IsTargetable && o.ObjectKind is ObjectKind.EventObj or ObjectKind.HousingEventObject
                && string.Equals(o.Name.TextValue, bellName, StringComparison.OrdinalIgnoreCase))
                .Select(o => (Object: o, Distance: Vector3.Distance(self.Position, o.Position)))
                .Where(o => o.Distance <= 4.6f).OrderBy(o => o.Distance).FirstOrDefault();
            if (bell.Object == null || !system->IsObjectInViewRange((NativeObject*)bell.Object.Address)) return DeskResult.Failed;
            user = player.ContentId;
            targets.Target = bell.Object;
            step = Step.List;
            system->InteractWithObject((NativeObject*)bell.Object.Address, true);
            return DeskResult.Waiting;
        }
        if (!IsSession) return DeskResult.Failed;
        if (step == Step.List)
        {
            var list = Window("RetainerList");
            if (list == null || !conditions[ConditionFlag.OccupiedSummoningBell]) return DeskResult.Waiting;
            var manager = RetainerManager.Instance();
            if (manager == null || !manager->IsReady || list->AtkValues == null) return DeskResult.Waiting;
            var count = Math.Min(10, (int)manager->GetRetainerCount());
            for (int i = 0; i < count; i++)
            {
                var row = manager->GetRetainerBySortedIndex((uint)i);
                if (row == null || row->RetainerId == 0 ||
                    !AvailableRetainer(list->AtkValues, list->AtkValuesCount, i, row->NameString)) continue;
                retainer = row->RetainerId;
                AtkValue* args = stackalloc AtkValue[4];
                args[0] = new() { Type = AtkValueType.Int, Int = 2 };
                args[1] = new() { Type = AtkValueType.UInt, UInt = (uint)i };
                args[2] = args[3] = default;
                step = Step.Menu;
                list->FireCallback(4, args, true);
                return DeskResult.Waiting;
            }
            return DeskResult.Failed;
        }
        if (step == Step.Menu)
        {
            var active = Active();
            if (active == null) return DeskResult.Waiting;
            if (Window("Talk") != null) return AdvanceRetainerTalk(active);
            var menu = Window("SelectString");
            if (menu == null) return DeskResult.Waiting;
            var entry = text.EvaluateFromAddon(2378, [(uint)active->ItemCount]).ExtractText();
            if (!SelectOption(menu, entry)) return DeskResult.Failed;
            step = Step.Inventory;
            return DeskResult.Waiting;
        }
        if (step == Step.Inventory)
        {
            var bag = RetainerBag();
            var inventory = InventoryManager.Instance();
            var page = inventory == null ? null : inventory->GetInventoryContainer(InventoryType.RetainerPage1);
            if (bag == null || PlayerBag() == null || Active() == null || page == null || !page->IsLoaded) return DeskResult.Waiting;
            inventoryWindow = (nint)bag;
            step = Step.Ready;
        }
        return Ready() ? DeskResult.Done : DeskResult.Failed;
    }

    private bool Ready() => step == Step.Ready && Active() != null && inventoryWindow != 0 &&
        (nint)RetainerBag() == inventoryWindow;

    internal static bool AvailableRetainer(AtkValue* values, int length, int index, string expected)
    {
        if (values == null || (uint)index >= 10 || expected.Length == 0) return false;
        int offset = 3 + 10 * index;
        return length > offset + 8 && values[offset + 8].Type == AtkValueType.Bool && values[offset + 8].Bool &&
            Text(&values[offset]) == expected;
    }

    private static string Text(AtkValue* value) => value != null &&
        value->Type is AtkValueType.String or AtkValueType.ManagedString && value->String.Value != null
        ? new ReadOnlySeStringSpan(value->String.Value).ExtractText() : "";

    private static bool SelectOption(AtkUnitBase* addon, string expected)
    {
        var menu = &((AddonSelectString*)addon)->PopupMenu.PopupMenu;
        if (expected.Length == 0 || menu->EntryCount is < 1 or > 32 || menu->EntryNames == null || menu->List == null)
            return false;
        int match = -1;
        for (int i = 0; i < menu->EntryCount; i++)
        {
            var name = menu->EntryNames[i].Value;
            if (name == null || new ReadOnlySeStringSpan(name).ExtractText() != expected) continue;
            if (match >= 0 || !Enabled(menu->List, i)) return false;
            match = i;
        }
        if (match < 0) return false;
        addon->FireCallbackInt(match);
        return true;
    }

    private static bool Enabled(AtkComponentList* list, int i)
    {
        if (list == null || i < 0 || i >= list->ListLength || list->GetItemDisabledState(i)) return false;
        var renderer = list->GetItemRenderer(i);
        return renderer != null && renderer->OwnerNode != null && renderer->IsEnabled;
    }

    // A retainer greeting or farewell is the only Talk window advanced. Identify its speaker from its text nodes.
    private DeskResult AdvanceRetainerTalk(RetainerManager.Retainer* active)
    {
        var addon = Window("Talk");
        if (addon == null || active == null) return DeskResult.Waiting;
        if (Environment.TickCount64 < nextTalk) return DeskResult.Waiting;
        if (talkClicks >= 6 || addon->UldManager.NodeList == null || addon->UldManager.NodeListCount > 512)
            return DeskResult.Failed;
        var name = active->NameString;
        for (int i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->Type != NodeType.Text || ((AtkTextNode*)node)->NodeText.ToString() != name) continue;
            var stage = AtkStage.Instance();
            if (stage == null) return DeskResult.Failed;
            AtkEvent input = new() { Target = &stage->AtkEventTarget, Listener = (AtkEventListener*)addon };
            AtkEventData mouse = default;
            nextTalk = Environment.TickCount64 + 800;
            talkClicks++;
            addon->ReceiveEvent(AtkEventType.MouseClick, 0, &input, &mouse);
            return DeskResult.Waiting;
        }
        return DeskResult.Waiting;
    }

    private static InventoryItem* BagSlot(Stack item)
    {
        if ((uint)item.Bag >= 4 || (uint)item.Slot >= 35) return null;
        var inventory = InventoryManager.Instance();
        var bag = inventory == null ? null : inventory->GetInventoryContainer((InventoryType)item.Bag);
        if (bag == null || !bag->IsLoaded || bag->Items == null || bag->Size != 35) return null;
        var slot = bag->GetInventorySlot(item.Slot);
        var flags = item.Hq ? InventoryItem.ItemFlags.HighQuality : 0;
        return slot != null && !slot->IsSymbolic && slot->Slot == item.Slot && slot->ItemId == item.ItemId &&
            slot->Flags == flags && slot->Quantity == item.Quantity ? slot : null;
    }

    public DeskResult Sell(Stack item)
    {
        if (!Ready() || HasModal || Window("SelectString") != null || Window("Talk") != null || dispatched == item)
            return DeskResult.Failed;
        if (Array.Exists(shortcutKeys, key => keys[key])) return DeskResult.Waiting;
        var slot = BagSlot(item);
        var inventory = PlayerBag();
        var agent = AgentInventoryContext.Instance();
        if (slot == null || inventory == null || agent == null) return DeskResult.Failed;
        var menu = Window("ContextMenu");
        if (menuStack == null)
        {
            if (menu != null) return DeskResult.Failed;
            menuStack = item;
            menuOwner = inventory->Id;
            agent->OpenForItemSlot((InventoryType)item.Bag, item.Slot, 0, menuOwner);
            return DeskResult.Waiting;
        }
        if (item != menuStack || inventory->Id != menuOwner) return DeskResult.Failed;
        if (menu == null) return DeskResult.Waiting;
        if (agent->OwnerAddonId != menuOwner || menu->BlockedParentId != menuOwner || agent->TargetInventoryId != (InventoryType)item.Bag ||
            agent->TargetInventorySlotId != item.Slot || agent->TargetInventorySlot != slot) return DeskResult.Failed;

        var expected = text.EvaluateFromAddon(5480).ExtractText();
        var match = FindSaleEntry(menu->AtkValues, menu->AtkValuesCount, expected);
        var list = menu->GetComponentListById(2);
        if (match < 0 || !Enabled(list, match)) return DeskResult.Failed;
        var renderer = list->GetItemRenderer(match);
        if (renderer == null || renderer->ButtonTextNode == null ||
            new ReadOnlySeStringSpan(renderer->ButtonTextNode->NodeText.StringPtr).ExtractText() != expected)
            return DeskResult.Failed;
        // Send the same list-item event as a click. Dalamud maps the displayed index
        // back to the original game entry if other plugins inserted menu rows.
        dispatched = item;
        menuStack = null;
        promptConfirmed = false;
        list->DispatchItemEvent(match, AtkEventType.ListItemClick);
        return DeskResult.Done;
    }

    // ContextMenu has eight header values, followed by labels and optional per-row disabled flags.
    internal static int FindSaleEntry(AtkValue* values, int length, string expected)
    {
        if (values == null || length < 9 || expected.Length == 0 || values[0].Type != AtkValueType.UInt) return -1;
        var count = (int)values[0].UInt;
        if (count is < 1 or > 32 || (length != 8 + count && length != 8 + count * 2)) return -1;
        int match = -1;
        for (int i = 0; i < count; i++)
        {
            var entry = &values[8 + i];
            if (Text(entry) != expected) continue;
            if (match >= 0 ||
                new ReadOnlySeStringSpan(entry->String.Value).PayloadCount != 1) return -1;
            if (length > 8 + count)
            {
                var flag = values[8 + count + i];
                if (flag.Type != AtkValueType.Int || flag.Int != 0) return -1;
            }
            if (((values[2].UInt | values[3].UInt) & (1u << i)) != 0) return -1;
            match = i;
        }
        return match;
    }

    public DeskResult Confirmation(Stack item)
    {
        if (!Ready() || dispatched != item || Window("RetainerSell") != null || Window("InputNumeric") != null ||
            Window("SelectString") != null || Window("Shop") != null) return DeskResult.Failed;
        var dialog = (AddonSelectYesno*)Window("SelectYesno");
        if (dialog == null) return DeskResult.Done;
        if (promptConfirmed) return DeskResult.Waiting;
        if (dialog->PromptText == null || dialog->YesButton == null || !dialog->YesButton->IsEnabled ||
            dialog->ConfirmCheckBox != null && dialog->ConfirmCheckBox->OwnerNode != null &&
            dialog->ConfirmCheckBox->OwnerNode->IsVisible() || BagSlot(item) == null) return DeskResult.Failed;
        var row = data.GetExcelSheet<Item>().GetRowOrDefault(item.ItemId);
        if (row == null) return DeskResult.Failed;
        uint unit = row.Value.PriceLow;
        if (item.Hq || row.Value.ItemUICategory.RowId == 58) unit += (unit + 9) / 10;
        var total = (long)unit * item.Quantity;
        if (unit == 0 || total > int.MaxValue) return DeskResult.Failed;
        var expected = text.EvaluateFromAddon(3407, [item.ItemId, (uint)item.Quantity, (uint)total]).ExtractText();
        var actual = new ReadOnlySeStringSpan(dialog->PromptText->NodeText.StringPtr).ExtractText();
        if (expected.Length == 0 || actual != expected) return DeskResult.Failed;
        promptConfirmed = true;
        ((AtkUnitBase*)dialog)->FireCallbackInt(0);
        return DeskResult.Waiting;
    }

    private DeskResult ConfirmDismissal(AddonSelectYesno* dialog)
    {
        if (step != Step.Leave || dispatched == null || Active() == null || dialog->PromptText == null ||
            dialog->YesButton == null || !dialog->YesButton->IsEnabled) return DeskResult.Failed;
        var message = new ReadOnlySeStringSpan(dialog->PromptText->NodeText.StringPtr).ExtractText();
        if (message.Length == 0 || !(IsBuybackWarning("custom/000/CmnDefRetainerCall_00010", 215, message) ||
            IsBuybackWarning("custom/005/CmnDefRetainerBell_00544", 52, message))) return DeskResult.Failed;
        step = Step.ConfirmedDismissal;
        ((AtkUnitBase*)dialog)->FireCallbackInt(0);
        return DeskResult.Waiting;
    }

    private bool IsBuybackWarning(string sheetName, uint rowId, string message)
    {
        var sheet = data.GetExcelSheet<RawRow>(name: sheetName);
        return sheet.TryGetRow(rowId, out var row) && MatchesDismissal(row, message);
    }

    internal static bool MatchesDismissal(RawRow row, string message)
    {
        if (message.Length == 0 || row.Columns.Count < 2) return false;
        var key = row.ReadString(row.GetColumnOffset(0)).ExtractText();
        return key.EndsWith("_ASK_RETURN_WITH_BUYBACK", StringComparison.Ordinal) &&
            row.ReadString(row.GetColumnOffset(1)).ExtractText() == message;
    }

    public DeskResult Close()
    {
        if (!IsSession || Window("ContextMenu") != null) return DeskResult.Failed;
        var prompt = (AddonSelectYesno*)Window("SelectYesno");
        if (prompt != null)
        {
            if (step == Step.ConfirmedDismissal) return DeskResult.Waiting;
            return ConfirmDismissal(prompt);
        }
        if (HasModal) return DeskResult.Failed;
        if (!BellOpen && Window("Talk") == null && Window("SelectString") == null)
        {
            Reset();
            return DeskResult.Done;
        }
        if (step == Step.Ready)
        {
            if (!Ready()) return DeskResult.Failed;
            var agent = AgentRetainer.Instance();
            if (agent == null || !agent->IsAgentActive()) return DeskResult.Failed;
            step = Step.Dismiss;
            agent->Hide();
            return DeskResult.Waiting;
        }
        var list = Window("RetainerList");
        if (list != null && step is Step.Dismiss or Step.Leave or Step.ConfirmedDismissal)
        {
            step = Step.Closed;
            AtkValue cancel = new() { Type = AtkValueType.Int, Int = -1 };
            list->FireCallback(1, &cancel, false);
            return DeskResult.Waiting;
        }
        if (step is Step.Leave or Step.Dismiss or Step.ConfirmedDismissal)
        {
            var active = Active();
            if (Window("Talk") != null) return AdvanceRetainerTalk(active);
            var menu = Window("SelectString");
            if (step == Step.Dismiss && menu != null)
            {
                if (active == null || !SelectOption(menu, text.EvaluateFromAddon(2383).ExtractText())) return DeskResult.Failed;
                step = Step.Leave;
            }
        }
        return DeskResult.Waiting;
    }
}
