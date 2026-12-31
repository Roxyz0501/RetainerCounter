using System.Globalization;
using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace RetainerCounter;

internal sealed class InventoryReader(IPlayerState player, IObjectTable objects, IGameInventory inventory, IDataManager data)
{
    internal const int Bags = 4;
    internal const int Slots = 35;
    private const string Protected = "protected";
    private readonly Dictionary<uint, ItemInfo> items = [];
    private sealed record ItemInfo(string Name, uint Icon, uint Price, uint Limit, bool Materia, bool Equipment, bool CanHq);

    // Called on the framework thread. A partially loaded or stale bag must never replace a known snapshot.
    public unsafe Snapshot? Capture()
    {
        var local = objects.LocalPlayer;
        if (!player.IsLoaded || player.ContentId == 0 || local == null || local.EntityId != player.EntityId) return null;
        var owner = player.ContentId;
        var name = player.CharacterName;
        var world = player.HomeWorld.ValueNullable?.Name.ExtractText();
        var manager = InventoryManager.Instance();
        if (manager == null || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(world)) return null;
        var gearsets = RaptureGearsetModule.Instance();
        var stacks = new List<Stack>();
        for (int page = 0; page < Bags; page++)
        {
            var bag = manager->GetInventoryContainer((InventoryType)page);
            if (bag == null || !bag->IsLoaded || bag->Items == null || bag->Type != (InventoryType)page || bag->Size != Slots)
                return null;
            var entries = inventory.GetInventoryItems((GameInventoryType)page);
            if (entries.Length != Slots) return null;
            for (int i = 0; i < Slots; i++)
            {
                var native = bag->Items + i;
                if (native->IsSymbolic) return null;
                if (native->ItemId == 0) continue;
                ref readonly var entry = ref entries[i];
                if (entry.InventorySlot != i || entry.ContainerType != (GameInventoryType)page ||
                    entry.Quantity <= 0 || native->ItemId != entry.BaseItemId) return null;
                var info = Info(entry.BaseItemId);
                var fingerprint = Fingerprint(native, info, gearsets);
                stacks.Add(new Stack(page, i, entry.BaseItemId, entry.Quantity, entry.IsHq, fingerprint));
            }
        }
        return player.IsLoaded && player.ContentId == owner ? new Snapshot(owner, name, world, stacks.ToArray()) : null;
    }

    private static unsafe string Fingerprint(InventoryItem* item, ItemInfo info, RaptureGearsetModule* gearsets)
    {
        if (info.Price == 0 || (item->Flags & ~InventoryItem.ItemFlags.HighQuality) != 0 ||
            item->SpiritbondOrCollectability != 0 || item->CrafterContentId != 0 ||
            item->GlamourId != 0 || item->EventId.Id != 0 ||
            item->Materia.ContainsAnyExcept((ushort)0) || item->Stains.ContainsAnyExcept((byte)0) ||
            (info.Equipment && (gearsets == null || RaptureGearsetModule.MemberFunctionPointers.IsItemRegisteredToGearset == null ||
                               gearsets->IsItemRegisteredToGearset(item))))
            return Protected;
        // The stack record already compares bag, slot, item, quantity and HQ. Keep the remaining
        // allowed instance attribute in its identity too. No crafter identifiers are persisted.
        return item->Condition switch
        {
            0 => "1/0",
            30000 => "1/30000",
            _ => "1/" + item->Condition.ToString(CultureInfo.InvariantCulture),
        };
    }

    private ItemInfo Info(uint id)
    {
        if (items.TryGetValue(id, out var known)) return known;
        var result = data.GetExcelSheet<Item>().TryGetRow(id, out var row)
            ? new ItemInfo(row.Name.ExtractText(), row.Icon, row.IsIndisposable || row.AlwaysCollectable ? 0u : row.PriceLow,
                row.StackSize, row.ItemUICategory.RowId == 58, row.EquipSlotCategory.RowId != 0, row.CanBeHq)
            : new ItemInfo($"#{id}", 0, 0, 0, false, false, false);
        if (items.Count >= 4096) items.Clear();
        items[id] = result;
        return result;
    }

    public string Name(Stack stack) => Info(stack.ItemId).Name;
    public uint Icon(Stack stack) => Info(stack.ItemId).Icon;
    public uint UnitPrice(Stack stack)
    {
        var info = Info(stack.ItemId);
        ulong price = info.Price;
        if (stack.Hq || info.Materia) price += (price + 9) / 10;
        return price <= uint.MaxValue ? (uint)price : 0;
    }

    public bool Sellable(Stack stack)
    {
        var info = Info(stack.ItemId);
        return stack.Bag is >= 0 and < Bags && stack.Slot is >= 0 and < Slots &&
            stack.Quantity > 0 && stack.Quantity <= info.Limit && (!stack.Hq || info.CanHq) &&
            stack.Fingerprint is { Length: > 2 and <= 7 } fingerprint && fingerprint.StartsWith("1/", StringComparison.Ordinal) &&
            ushort.TryParse(fingerprint.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out _) && UnitPrice(stack) > 0;
    }
}
