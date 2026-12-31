using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;

namespace RetainerCounter;

internal static class InventoryGrid
{
    private const uint Gold = 0xff82d9ff;
    private const uint White = 0xfff5f5f5;
    private static readonly ConditionalWeakTable<Snapshot, Stack?[]> Pages = new();

    public static void Draw(Snapshot snapshot, InventoryReader reader, ITextureProvider textures,
        HashSet<Stack> selected, bool locked, Func<string, string> t, ImFontPtr gameFont = default)
    {
        var slots = Pages.GetValue(snapshot, static value =>
        {
            var cells = new Stack?[InventoryReader.Bags * InventoryReader.Slots];
            foreach (var item in value.Stacks)
                if (item.Bag is >= 0 and < InventoryReader.Bags && item.Slot is >= 0 and < InventoryReader.Slots)
                    cells[item.Bag * InventoryReader.Slots + item.Slot] = item;
            return cells;
        });

        if (!ImGui.BeginTabBar("###InventoryBags")) return;
        try
        {
            string bagLabel = t("Bag");
            for (int bag = 0; bag < InventoryReader.Bags; bag++)
            {
                if (!ImGui.BeginTabItem($"{bagLabel} {bag + 1}###Bag{bag}")) continue;
                try
                {
                    float cell = MathF.Round(ImGui.GetTextLineHeight() * 2.65f);
                    float gap = MathF.Max(2, MathF.Round(cell * 0.075f));
                    ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(gap));
                    try
                    {
                        for (int i = 0; i < InventoryReader.Slots; i++)
                        {
                            if (i % 5 != 0) ImGui.SameLine();
                            var item = slots[bag * InventoryReader.Slots + i];
                            ImGui.PushID(i);
                            try { Cell(cell, item, reader, textures, selected, locked, t, gameFont); }
                            finally { ImGui.PopID(); }
                        }
                    }
                    finally { ImGui.PopStyleVar(); }
                }
                finally { ImGui.EndTabItem(); }
            }
        }
        finally { ImGui.EndTabBar(); }
    }

    private static void Cell(float size, Stack? item, InventoryReader reader, ITextureProvider textures,
        HashSet<Stack> selected, bool locked, Func<string, string> t, ImFontPtr gameFont)
    {
        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(size);
        var draw = ImGui.GetWindowDrawList();
        if (item == null)
        {
            ImGui.Dummy(new Vector2(size));
            draw.AddRectFilled(min, max, 0xff22201f, 4);
            draw.AddRect(min, max, 0xff47403b, 4);
            return;
        }

        bool allowed = reader.Sellable(item);
        bool clicked = ImGui.Button("##Slot", new Vector2(size));
        if (clicked && allowed && !locked && !selected.Remove(item))
        {
            selected.RemoveWhere(s => s.Bag == item.Bag && s.Slot == item.Slot);
            selected.Add(item);
        }
        bool marked = selected.Contains(item);
        bool hovered = ImGui.IsItemHovered();
        bool focused = ImGui.IsItemFocused();
        draw.AddRectFilled(min, max, marked ? 0xff3a4a53 : 0xff373331, 4);
        uint id = reader.Icon(item);
        var texture = id == 0 ? null : textures.GetFromGameIcon(new GameIconLookup(id, item.Hq)).GetWrapOrDefault();
        if (texture != null)
            draw.AddImage(texture.Handle, min + new Vector2(3), max - new Vector2(3),
                Vector2.Zero, Vector2.One, allowed ? 0xffffffff : 0xff929292);
        else
            draw.AddText(min + new Vector2(4), White, $"#{item.ItemId}");

        if (item.Quantity > 1)
        {
            var quantity = item.Quantity.ToString(CultureInfo.InvariantCulture);
            var pos = max - ImGui.CalcTextSize(quantity) - new Vector2(3, 1);
            draw.AddRectFilled(pos - new Vector2(2, 0), max - Vector2.One, 0xd5272322, 2);
            draw.AddText(pos, White, quantity);
        }
        if (item.Hq)
        {
            var pos = min + new Vector2(3, 1);
            draw.AddText(pos + Vector2.One, 0xff161616, "HQ");
            draw.AddText(pos, Gold, "HQ");
        }
        if (marked)
        {
            float inset = size * .13f;
            var center = new Vector2(max.X - inset - 2, min.Y + inset + 2);
            draw.AddCircleFilled(center, inset, Gold);
            draw.AddLine(center + new Vector2(-.55f, 0) * inset, center + new Vector2(-.15f, .4f) * inset, 0xff30231c, 1.8f);
            draw.AddLine(center + new Vector2(-.15f, .4f) * inset, center + new Vector2(.6f, -.46f) * inset, 0xff30231c, 1.8f);
        }
        draw.AddRect(min, max, marked ? Gold : hovered || focused ? White : 0xff776b60, 4,
            ImDrawFlags.None, marked || focused ? 2.5f : 1);

        if (!hovered && !focused) return;
        ImGui.BeginTooltip();
        try
        {
            if (!gameFont.IsNull) ImGui.PushFont(gameFont);
            try { ImGui.TextUnformatted(reader.Name(item)); }
            finally { if (!gameFont.IsNull) ImGui.PopFont(); }
            ImGui.TextUnformatted($"{(item.Hq ? "HQ  " : "")}× {item.Quantity:N0}");
            ImGui.TextUnformatted(allowed ? $"{t("UnitPrice")}  {reader.UnitPrice(item):N0}" : t("Protected"));
        }
        finally { ImGui.EndTooltip(); }
    }
}
