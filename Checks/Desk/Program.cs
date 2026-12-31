using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina;
using Lumina.Data;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using RetainerCounter;

if (args.Length != 1) throw new ArgumentException("Pass the path to the installed game's sqpack directory.");
using var game = new GameData(args[0], new LuminaOptions { CacheFileResources = false });
int passed = 0;
void Check(bool condition)
{
    if (!condition) throw new InvalidDataException($"Native contract check {passed + 1} failed.");
    passed++;
}
foreach (var language in new[] { Language.English, Language.Japanese, Language.German, Language.French })
{
    var addons = game.GetExcelSheet<Addon>(language) ?? throw new InvalidDataException("Missing Addon sheet.");
    var sell = addons.GetRow(5480).Text.ExtractText();
    var market = addons.GetRow(99).Text.ExtractText();
    Check(sell.Length > 0 && market.Length > 0 && sell != market);
    Check(addons.GetRow(2378).Text.ToMacroString().Contains("lnum1"));
    Check(addons.GetRow(2383).Text.ExtractText().Length > 0);
    var saleTemplate = addons.GetRow(3407).Text.ToMacroString();
    Check(new[] { "lnum1", "lnum2", "lnum3" }.All(saleTemplate.Contains));
    foreach (var (sheet, index) in new[] { ("custom/000/CmnDefRetainerCall_00010", 215u), ("custom/005/CmnDefRetainerBell_00544", 52u) })
    {
        var rows = game.GetExcelSheet<RawRow>(language, sheet) ?? throw new InvalidDataException("Missing retainer sheet.");
        var prompt = rows.GetRow(index);
        string message = prompt.ReadColumn(1).ToString()!;
        Check(RetainerDesk.MatchesDismissal(prompt, message));
        Check(!RetainerDesk.MatchesDismissal(prompt, message + "?"));
        Check(!RetainerDesk.MatchesDismissal(prompt, sell));
    }
    unsafe
    {
        var values = new AtkValue[32];
        fixed (AtkValue* v = values)
        fixed (byte* vendor = Encoding.UTF8.GetBytes(sell + "\0"))
        fixed (byte* board = Encoding.UTF8.GetBytes(market + "\0"))
        fixed (byte* name = Encoding.UTF8.GetBytes("Test Retainer\0"))
        {
            v[0].Type = AtkValueType.UInt;
            v[0].UInt = 3;
            v[8] = new() { Type = AtkValueType.ManagedString, String = board };
            v[9] = new() { Type = AtkValueType.ManagedString, String = vendor };
            Check(RetainerDesk.FindSaleEntry(v, 11, sell) == 1);
            Check(RetainerDesk.FindSaleEntry(v, 10, sell) == -1);
            Check(RetainerDesk.FindSaleEntry(v, 13, sell) == -1);
            v[12] = new() { Type = AtkValueType.Int, Int = 1 };
            Check(RetainerDesk.FindSaleEntry(v, 14, sell) == -1);
            v[12].Int = 0;
            Check(RetainerDesk.FindSaleEntry(v, 14, sell) == 1);
            v[3].UInt = 2;
            Check(RetainerDesk.FindSaleEntry(v, 14, sell) == -1);
            v[3].UInt = 0;
            v[10] = v[9];
            Check(RetainerDesk.FindSaleEntry(v, 11, sell) == -1);
            v[10] = default;
            v[9].Type = AtkValueType.String;
            Check(RetainerDesk.FindSaleEntry(v, 11, sell) == 1);
            v[9] = v[8];
            Check(RetainerDesk.FindSaleEntry(v, 11, sell) == -1);
            v[13] = new() { Type = AtkValueType.String, String = name };
            v[21] = new() { Type = AtkValueType.Bool, Bool = true };
            Check(RetainerDesk.AvailableRetainer(v, 22, 1, "Test Retainer"));
            Check(!RetainerDesk.AvailableRetainer(v, 22, 1, "Another Retainer"));
            Check(!RetainerDesk.AvailableRetainer(v, 21, 1, "Test Retainer"));
            v[21].Bool = false;
            Check(!RetainerDesk.AvailableRetainer(v, 22, 1, "Test Retainer"));
        }
    }
}
Console.WriteLine($"{passed} checks passed against live game data and synthetic UI rows.");
