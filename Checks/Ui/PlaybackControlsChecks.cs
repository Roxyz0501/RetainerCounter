using System.Numerics;
using Dalamud.Bindings.ImGui;
using RetainerCounter;

internal static unsafe partial class Program
{
    // Click the rendered label, so font size, translations and the toolbar can move
    // independently of the inventory and review fixtures.
    private static Vector2 LabelPoint(string text, string language, float minX = 0)
    {
        var font = FontProxy.Faces[LocalizedFonts.Face(language)];
        var glyphs = text.Where(c => !char.IsWhiteSpace(c)).Select(c =>
        {
            var glyph = font.FindGlyphNoFallback(c);
            if (glyph == null) throw new InvalidOperationException($"Missing glyph {c} in {text}");
            return new Vector2(glyph->U0, glyph->V0);
        }).ToArray();
        var data = ImGui.GetDrawData();
        Vector2? best = null;
        for (int list = 0; list < data.CmdListsCount; list++)
        {
            var vertices = new ImDrawListPtr(data.CmdLists[list]).VtxBuffer;
            for (int i = 0; i + 4 * glyphs.Length <= vertices.Size; i++)
            {
                int j = 0;
                for (; j < glyphs.Length; j++)
                    if (vertices[i + 4 * j].Uv != glyphs[j]) break;
                if (j != glyphs.Length) continue;
                var point = (vertices[i].Pos + vertices[i + 2].Pos) / 2;
                if (point.X < minX) continue;
                if (best == null || point.Y < best.Value.Y - 3 ||
                    (Math.Abs(point.Y - best.Value.Y) <= 3 && point.X < best.Value.X))
                    best = point;
            }
        }
        return best ?? throw new InvalidOperationException($"No visible {language} label '{text}'");
    }

    private sealed class UiPlaybackHost : ISaleHost
    {
        public ulong Cid => 1;
        public bool Ready => true;
        public bool TravelSafe => true;
        // The UI fixture owns no framework ticks or game interaction.
        public bool Switch(Line line) => throw new NotSupportedException();
        public bool BeginDesk() => throw new NotSupportedException();
        public void Release() => throw new NotSupportedException();
        public DeskResult Prepare() => throw new NotSupportedException();
        public DeskResult Sell(Stack item) => throw new NotSupportedException();
        public DeskResult Confirmation(Stack item) => throw new NotSupportedException();
        public DeskResult Close() => throw new NotSupportedException();
        public Snapshot? Capture() => throw new NotSupportedException();
        public bool Allowed(Line line) => throw new NotSupportedException();
        public Wallet? Balance() => throw new NotSupportedException();
        public void Record(Guid id, Line line, string action) => throw new NotSupportedException();
    }
}
