using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using RetainerCounter;
using Roxyz0501.Dalamud.CommonUi;

internal static unsafe partial class Program
{
    private static string clipboard = "";
    private static int clipboardWrites;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CaptureClipboard(void* _, byte* text)
    {
        clipboard = Marshal.PtrToStringUTF8((nint)text) ?? "";
        ++clipboardWrites;
    }

    private static string DrawText(Action draw)
    {
        ImGui.NewFrame();
        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(ImGui.GetIO().DisplaySize);
        ImGui.LogToClipboard();
        draw();
        ImGui.LogFinish();
        ImGui.Render();
        return clipboard;
    }

    private static ImGuiTable CommandTable()
    {
        var tables = ImGui.GetCurrentContext().Tables.Buf;
        for (int i = 0; i < tables.Size; i++)
            if (tables[i].LastFrameActive == ImGui.GetFrameCount() && tables[i].OuterWindow != null)
                return tables[i];
        throw new InvalidOperationException("Missing command table.");
    }

    private static void CheckCommandRows(string code, Action draw, Action frame, Action<Vector2> click)
    {
        var text = DrawText(draw);
        foreach (string key in new[] { "CommandToggle", "CommandStop" })
        {
            var description = Loc.Get(code, key);
            Check(description != key && text.Contains(description), code + " rendered " + key);
        }
        Check(text.Contains("/retainercounter") && text.Contains("stop"), code + " command and subcommand");
        frame();
        var table = CommandTable();
        Check(table.ColumnsCount == 4 && table.CurrentRow == 2, code + " header and two rows, one subcommand column");

        // Obtain both data-row heights from the slash glyphs in the command column.
        // This works even when the description wraps differently after a language change.
        var positions = new List<float>();
        var first = table.Columns.Data[0];
        var slash = FontProxy.Faces[LocalizedFonts.Face(code)].FindGlyphNoFallback('/');
        var topLeft = new Vector2(slash->U0, slash->V0);
        var vertices = table.InnerWindow->DrawList->VtxBuffer;
        for (int i = 0; i < vertices.Size; i++)
        {
            var vertex = vertices[i];
            if (vertex.Uv == topLeft && vertex.Pos.X >= first.MinX && vertex.Pos.X < first.MaxX)
                positions.Add(vertex.Pos.Y + 2);
        }
        var rows = positions.Distinct().Order().ToArray();
        Check(rows.Length == 2, code + " two visible slash inputs");
        var copyX = table.Columns.Data[3].WorkMinX + 8;
        foreach (var (row, expected) in rows.Zip(new[] { "/retainercounter", "/retainercounter stop" }))
        {
            int before = clipboardWrites;
            click(new(copyX, row));
            Check(clipboardWrites == before + 1 && clipboard == expected, code + " copies " + expected);
        }
    }

    private static void CheckSyntheticCommands(Action<StandardPluginCommands> replace, Action draw,
        Action frame, Action<Vector2> click)
    {
        var text = new InfoText("Example", "例", "Beispiel", "Exemple", "예", "例子", "範例");
        foreach (var (row, columnCount, expected) in new[]
        {
            (new PluginCommand("/demo", text), 3, "/demo"),
            (new PluginCommand("/demo", text, arguments: "\"Two Words\""), 3, "/demo \"Two Words\""),
            (new PluginCommand("/demo", text, ["preset", "load"], "\"Two Words\" 7"),
                5, "/demo preset load \"Two Words\" 7"),
        })
        {
            replace(new StandardPluginCommands(row));
            frame(); frame();
            var rendered = DrawText(draw);
            Check(rendered.Contains("Subcommand 1") == (columnCount > 3)
                  && rendered.Contains("Subcommand 2") == (columnCount > 4), "depth headers for " + expected);
            frame();
            var table = CommandTable();
            Check(table.ColumnsCount == columnCount && table.CurrentRow == 1, "column count for " + expected);
            var calls = clipboardWrites;
            click(new(table.Columns.Data[columnCount - 1].WorkMinX + 8, table.RowPosY1 + 8));
            Check(clipboardWrites == calls + 1 && clipboard == expected, "clipboard preserves full input " + expected);
        }
        replace(new StandardPluginCommands());
        frame(); frame();
        Check(DrawText(draw).Contains("This plugin has no commands."), "empty command reference message");
        var tables = ImGui.GetCurrentContext().Tables.Buf;
        for (var i = 0; i < tables.Size; i++)
            Check(tables[i].LastFrameActive != ImGui.GetFrameCount(), "empty reference has no command table");
    }
}
