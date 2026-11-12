using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno.Tests.Domain;

/// <summary>
/// The menu drawing against the retail menu program run under unicorn (tests/validate_menu_draw_retail.py): for each
/// recorded screen the packets the C# draws for the same state (New Game, the same pad script) must equal the retail order
/// table line for line. Arguments: --menu-draw-cases=FILE --disc-image=&lt;disc1.bin&gt;.
/// </summary>
internal static class MenuDrawContracts
{
    public static void Run(string file, string image)
    {
        using var cases = JsonDocument.Parse(File.ReadAllText(file));
        var disc = XenoDisc.OpenImage(image); var program = MenuProgram.Load(disc);
        int passed = 0, lines = 0; var failures = new List<string>();
        foreach (var screen in cases.RootElement.GetProperty("screens").EnumerateArray())
        {
            string name = screen.GetProperty("name").GetString()!;
            var expected = screen.GetProperty("lines").EnumerateArray().Select(static line => line.GetString()!).ToArray();
            var drawn = Draw(name, disc, program);
            if (drawn == null) { Console.WriteLine($"MENU_DRAW screen={name} not drawn by C# yet"); continue; }
            if (Environment.GetEnvironmentVariable("MENU_DRAW_DUMP") is { Length: > 0 } dump) File.WriteAllLines(Path.Combine(dump, name + ".drawn.txt"), drawn);
            int first = Enumerable.Range(0, Math.Min(drawn.Length, expected.Length)).FirstOrDefault(i => drawn[i] != expected[i], -1);
            if (first < 0 && drawn.Length == expected.Length) { passed++; lines += drawn.Length; Console.WriteLine($"MENU_DRAW screen={name} lines={drawn.Length} equal"); continue; }
            if (first < 0) first = Math.Min(drawn.Length, expected.Length);
            failures.Add($"screen {name}: {drawn.Length} lines drawn, {expected.Length} retail; first difference at {first}:\n  retail {(first < expected.Length ? expected[first] : "-")}\n  drawn  {(first < drawn.Length ? drawn[first] : "-")}");
        }
        foreach (var failure in failures) Console.WriteLine("MENU_DRAW_FAIL " + failure);
        if (failures.Count != 0) throw new Exception($"{failures.Count} menu screens differ from the retail menu program.");
        Console.WriteLine($"XENO_MENU_DRAW_PASS screens={passed} lines={lines}");
    }

    private static string[]? Draw(string name, XenoDisc disc, MenuProgram program)
    {
        var world = XenoNewGame.Create(disc); var table = new MenuOrderTable();
        var state = new MainMenuState(); state.Open(world, 0, 0);
        switch (name)
        {
            case "main": MenuMainScreen.Draw(program, MenuViews.Main(world, state.Party, state.Cursor, 0), table, MenuWindowsHook); break;
            default: return null;
        }
        return table.Drawn().SelectMany(static packet => packet.Lines()).ToArray();
    }

    /// <summary>The top level's windows (money 0, play time 1), set by the window builder once it exists.</summary>
    internal static Action<MenuOrderTable>? MenuWindowsHook;
}
