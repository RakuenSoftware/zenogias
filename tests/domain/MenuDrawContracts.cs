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
            var vram = Vram(name, disc, program); int rects = 0, words = 0, vramFailures = failures.Count;
            foreach (var rect in screen.GetProperty("vram").EnumerateArray())
            {
                int x = rect.GetProperty("x").GetInt32(), y = rect.GetProperty("y").GetInt32(), w = rect.GetProperty("w").GetInt32(), h = rect.GetProperty("h").GetInt32();
                var retail = Convert.FromHexString(rect.GetProperty("words").GetString()!);
                for (int i = 0; i < w * h; i++)
                {
                    int value = retail[i * 2] | retail[i * 2 + 1] << 8, mine = vram.Vram[x + i % w, y + i / w];
                    if (value != mine) { failures.Add($"screen {name}: VRAM ({x + i % w},{y + i / w}) of rect ({x},{y},{w},{h}) is {mine:x4}, retail {value:x4}"); break; }
                    words++;
                }
                rects++;
            }
            if (first < 0 && drawn.Length == expected.Length)
            {
                passed++; lines += drawn.Length;
                Console.WriteLine($"MENU_DRAW screen={name} lines={drawn.Length} equal vram_rects={rects} words={words} vram={(failures.Count == vramFailures ? "equal" : "differs")}");
                continue;
            }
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
            case "main": MenuMainScreen.Draw(program, MenuViews.Main(world, state.Party, state.Cursor, 0), table); break;
            case "status":
            {
                // The oracle's script: Down (Exit -> Status), Confirm.
                state.Press(MainMenuInput.Down); var status = new StatusScreenState(DiscMenuCatalogs.For(disc).MainMenu.Equipment);
                if (!status.Open(state)) throw new Exception("Status did not open.");
                int listed = 0; foreach (int member in state.Party) if (member >= 0) listed++;
                MenuStatusScreen.Draw(program, MenuStatusScreen.View(disc, status, state.Cursor, listed, 0), table); break;
            }
            default: return null;
        }
        return table.Drawn().SelectMany(static packet => packet.Lines()).ToArray();
    }

    /// <summary>The VRAM the menu program has filled when the screen is drawn (same New Game state).</summary>
    private static MenuVram Vram(string name, XenoDisc disc, MenuProgram program)
    {
        var world = XenoNewGame.Create(disc); var state = new MainMenuState(); state.Open(world, 0, 0);
        var vram = new MenuVram(program, XenoFont.Load(disc), disc); var installed = XenoNames.Load(disc);
        for (int slot = 0; slot < 3; slot++)
        {
            int character = state.Party[slot]; if (character < 0) continue;
            vram.Portrait(slot, character); vram.NameStrip(slot, character, id => world.Names.Resolve(id, installed[id]));
        }
        return vram;
    }
}
