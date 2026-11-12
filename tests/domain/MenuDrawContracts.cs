using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Flow;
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
            var drawn = Draw(name, disc, program, screen);
            if (drawn == null) { Console.WriteLine($"MENU_DRAW screen={name} not drawn by C# yet"); continue; }
            if (Environment.GetEnvironmentVariable("MENU_DRAW_DUMP") is { Length: > 0 } dump) File.WriteAllLines(Path.Combine(dump, name + ".drawn.txt"), drawn);
            int first = Enumerable.Range(0, Math.Min(drawn.Length, expected.Length)).FirstOrDefault(i => drawn[i] != expected[i], -1);
            var vram = Vram(name, disc, program, screen); int vramFailures = failures.Count;
            var (texels, unshown) = CompareTexels(screen, expected, vram.Vram, name, failures);
            if (first < 0 && drawn.Length == expected.Length)
            {
                passed++; lines += drawn.Length;
                Console.WriteLine($"MENU_DRAW screen={name} lines={drawn.Length} equal texels={texels} texels_shown={(failures.Count == vramFailures ? "equal" : "differ")} words_differing_in_unshown_bits={unshown}");
                continue;
            }
            if (first < 0) first = Math.Min(drawn.Length, expected.Length);
            failures.Add($"screen {name}: {drawn.Length} lines drawn, {expected.Length} retail; first difference at {first}:\n  retail {(first < expected.Length ? expected[first] : "-")}\n  drawn  {(first < drawn.Length ? drawn[first] : "-")}");
        }
        foreach (var failure in failures) Console.WriteLine("MENU_DRAW_FAIL " + failure);
        if (failures.Count != 0) throw new Exception($"{failures.Count} menu screens differ from the retail menu program.");
        Console.WriteLine($"XENO_MENU_DRAW_PASS screens={passed} lines={lines}");
    }

    /// <summary>
    /// The campaign a screen is drawn over: New Game, then the merchant session the oracle played first (its pad inputs into
    /// the one shop state, merchant 1), whose gold must come out as retail's.
    /// </summary>
    private static XenoWorld Played(XenoDisc disc, JsonElement screen)
    {
        var world = XenoNewGame.Create(disc);
        if (!screen.TryGetProperty("shop_inputs", out var inputs) || inputs.GetArrayLength() == 0) return world;
        var shop = new ShopState(DiscMenuCatalogs.For(disc).Merchants); var receipt = new PresentationReceipt(-1, 0, 1);
        if (!shop.Request(world, receipt, 1)) throw new Exception("Merchant 1 did not open.");
        foreach (var input in inputs.EnumerateArray()) shop.Press(input.GetInt32(), world.PartyFrameMask);
        if (world.Gold != screen.GetProperty("gold").GetUInt32()) throw new Exception($"The played merchant session left {world.Gold} gold, retail {screen.GetProperty("gold").GetUInt32()}.");
        return world;
    }

    private static MenuItemsView ItemsView(XenoDisc disc, MenuProgram program, XenoWorld world, MainMenuState state, JsonElement screen)
    {
        state.Press(MainMenuInput.Down); state.Press(MainMenuInput.Down); state.Press(MainMenuInput.Down);
        var items = new ItemsScreenState(DiscMenuCatalogs.For(disc).MainMenu.Items);
        if (!items.Open(state)) throw new Exception("Items did not open.");
        // The script's presses after the Confirm that opened the entry, each one frame of the list.
        bool open = false;
        foreach (var code in screen.GetProperty("script").EnumerateArray().Select(static c => c.GetInt32()))
        {
            if (open && code != 8) items.Frame(code);
            open |= code == 4;
        }
        return MenuItemsScreen.View(disc, program, items, state.Cursor, screen.GetProperty("list_cursor_calls").GetInt32(), 0);
    }

    /// <summary>The oracle's script: Up three times (Exit -> File -> Gear -> Abilities), Confirm: the first listed member's
    /// list, the list cursor's ticks retail's calls of 801db0a8 up to the recorded frame.</summary>
    private static MenuAbilitiesView AbilitiesView(XenoDisc disc, MenuProgram program, XenoWorld world, MainMenuState state, JsonElement screen)
    {
        state.Press(MainMenuInput.Up); state.Press(MainMenuInput.Up); state.Press(MainMenuInput.Up);
        var abilities = new AbilitiesScreenState(DiscMenuCatalogs.For(disc).MainMenu.Abilities!);
        if (!abilities.Open(state, state.Member)) throw new Exception("Abilities did not open.");
        bool open = false;
        foreach (var code in screen.GetProperty("script").EnumerateArray().Select(static c => c.GetInt32()))
        {
            if (open && code != 8) abilities.Frame(code);
            open |= code == 4;
        }
        int listed = 0; foreach (int member in state.Party) if (member >= 0) listed++;
        return MenuAbilitiesScreen.View(disc, program, abilities, state.Cursor, listed, screen.GetProperty("list_cursor_calls").GetInt32());
    }

    private static string[]? Draw(string name, XenoDisc disc, MenuProgram program, JsonElement screen)
    {
        var world = Played(disc, screen); var table = new MenuOrderTable();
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
            // The merchant (tests/validate_shop_draw_retail.py, merchant 1): its first screen, cursor on Buy (801cc9xx starts it at 2).
            case "shop-main": MenuShopScreen.Main(MenuProgram.Load(disc, 7), XenoFont.Load(disc), 2, table); break;
            case "equip":
            {
                // The oracle's script: Down twice (Exit -> Status -> Equip), Confirm: Equip on the first listed member.
                state.Press(MainMenuInput.Down); state.Press(MainMenuInput.Down);
                var equip = new EquipScreenState(DiscMenuCatalogs.For(disc).MainMenu.Equipment);
                if (!equip.Open(state, state.Member)) throw new Exception("Equip did not open.");
                equip.Frame(EquipScreenState.NoInput);
                int listed = 0; foreach (int member in state.Party) if (member >= 0) listed++;
                MenuEquipScreen.Draw(program, MenuEquipScreen.View(disc, program, equip, state.Cursor, listed), table); break;
            }
            case "items" or "items-bag" or "items-bag-right":
            {
                // The oracle's script: Down three times (Exit -> Status -> Equip -> Items), Confirm; the list cursor's ticks
                // are retail's calls of 801db0a8 up to the recorded frame.
                MenuItemsScreen.Draw(program, ItemsView(disc, program, world, state, screen), table); break;
            }
            case "gear":
            {
                // The oracle's script: Up twice (Exit -> File -> Gear), Confirm: the first member with a Gear.
                state.Press(MainMenuInput.Up); state.Press(MainMenuInput.Up);
                var gear = new GearScreenState(DiscMenuCatalogs.For(disc).MainMenu.Gear!);
                if (!gear.Open(state)) throw new Exception("Gear did not open.");
                MenuGearScreen.Draw(program, MenuGearScreen.View(disc, program, gear, state, 0), table); break;
            }
            case "abilities" or "abilities-next":
                MenuAbilitiesScreen.Draw(program, AbilitiesView(disc, program, world, state, screen), table); break;
            // Mode 2 (the title's load screen): 801c6aa0 starts the cursor at 1 (Continue) outside mode 0.
            case "title": MenuTitleScreen.Draw(program, 1, table); break;
            default: return null;
        }
        return table.Drawn().SelectMany(static packet => packet.Lines()).ToArray();
    }

    /// <summary>The VRAM the menu program has filled when the screen is drawn (same New Game state).</summary>
    private static MenuVram Vram(string name, XenoDisc disc, MenuProgram program, JsonElement screen)
    {
        var world = Played(disc, screen); var state = new MainMenuState(); state.Open(world, 0, 0);
        var vram = new MenuVram(program, XenoFont.Load(disc), disc); var installed = XenoNames.Load(disc);
        // The merchant's first screen: its text items (801cbc88 -> 801c5cbc, row base 2).
        if (name.StartsWith("shop", StringComparison.Ordinal)) { vram.MenuTexts(MenuShopScreen.ItemTextIds(MenuProgram.Load(disc, 7)), MenuShopScreen.ItemRowBase); return vram; }
        for (int slot = 0; slot < 3; slot++)
        {
            int character = state.Party[slot]; if (character < 0) continue;
            vram.Portrait(slot, character); vram.PartyStrips(slot, character, world.Roster.Get(character).Gear.Id, id => world.Names.Resolve(id, installed[id]));
        }
        if (name.StartsWith("items", StringComparison.Ordinal))
        {
            var text = MenuText.For(disc);
            vram.ItemsPage(ItemsView(disc, program, world, state, screen), text.ItemName, text.ItemDescription, text.Quantity);
        }
        if (name.StartsWith("abilities", StringComparison.Ordinal))
        {
            var text = MenuText.For(disc);
            vram.AbilitiesPage(AbilitiesView(disc, program, world, state, screen), text.EtherName, text.EtherDescription, text.Quantity);
        }
        if (name == "status") { var record = world.Roster.Get(state.Party[0]); vram.StatusPage(record.WeaponId, record.Accessories); }
        if (name == "gear") { int first = 0; while (!state.HasGear[first]) first++; var record = world.Roster.Get(state.Party[first]); var g = record.Gear; vram.GearPage(record.Mounted, g.WeaponId, g.SecondGunId, g.Accessories); }
        if (name == "equip") { var record = world.Roster.Get(state.Party[state.Member]); vram.EquipPage(record.Id, record.WeaponId, record.Accessories); }
        return vram;
    }

    /// <summary>
    /// Every texel each textured retail packet samples, as the GPU shows it: its index through the packet's page depth, then
    /// the colour word of its CLUT entry (index and colour from the retail VRAM recorded by the oracle and from the C# menu
    /// VRAM). A 4-bit text strip carries two texts, one per CLUT; bits the packet's CLUT does not show are not compared
    /// (they hold the shared render buffer's leftovers, 801e7e68 reuses work[558h]), only counted.
    /// </summary>
    private static (int Texels, int Unshown) CompareTexels(JsonElement screen, string[] lines, PsxVram mine, string name, List<string> failures)
    {
        var retail = new Dictionary<(int, int), int>();
        foreach (var rect in screen.GetProperty("vram").EnumerateArray())
        {
            int x = rect.GetProperty("x").GetInt32(), y = rect.GetProperty("y").GetInt32(), w = rect.GetProperty("w").GetInt32(), h = rect.GetProperty("h").GetInt32();
            var bytes = Convert.FromHexString(rect.GetProperty("words").GetString()!);
            for (int i = 0; i < w * h; i++) retail[(x + i % w, y + i / w)] = bytes[i * 2] | bytes[i * 2 + 1] << 8;
        }
        int texels = 0; var unshown = new HashSet<(int, int)>();
        foreach (string line in lines)
        {
            if (!line.StartsWith("2c", StringComparison.Ordinal) && !line.StartsWith("2d", StringComparison.Ordinal) && !line.StartsWith("2e", StringComparison.Ordinal) && !line.StartsWith("2f", StringComparison.Ordinal)) continue;
            var parts = line.Split(' '); var uv = parts[3].Trim('(', ')').Split(")(").Select(static p => p.Split(',').Select(int.Parse).ToArray()).ToArray();
            int clut = Convert.ToInt32(parts[4][5..], 16), page = Convert.ToInt32(parts[5][5..], 16), depth = page >> 7 & 3;
            int u0 = uv.Min(static t => t[0]), u1 = uv.Max(static t => t[0]), v0 = uv.Min(static t => t[1]), v1 = uv.Max(static t => t[1]);
            int tx = (page & 15) * 64, ty = (page >> 4 & 1) * 256, cx = (clut & 63) * 16, cy = clut >> 6;
            for (int v = v0; v <= Math.Min(v1, 255); v++)
                for (int u = u0; u <= Math.Min(u1, 255); u++)
                {
                    int perWord = 4 >> depth, x = tx + u / perWord, y = ty + v;
                    if (!retail.TryGetValue((x, y), out int word)) continue;
                    int mineWord = mine[x, y];
                    if (depth == 2) { if (word != mineWord) { failures.Add($"screen {name}: 15-bit texel ({x},{y}) is {mineWord:x4}, retail {word:x4}"); return (texels, unshown.Count); } texels++; continue; }
                    int bits = 16 / perWord, shift = u % perWord * bits, mask = (1 << bits) - 1;
                    int index = word >> shift & mask, mineIndex = mineWord >> shift & mask;
                    int colour = retail.TryGetValue((cx + index, cy), out int c) ? c : -1, mineColour = mine[cx + mineIndex, cy];
                    if (colour != mineColour) { failures.Add($"screen {name}: texel ({x},{y}) u={u} through CLUT {clut:x4} is {mineColour:x4} (index {mineIndex}), retail {colour:x4} (index {index})"); return (texels, unshown.Count); }
                    if (word != mineWord) unshown.Add((x, y));
                    texels++;
                }
        }
        return (texels, unshown.Count);
    }
}
