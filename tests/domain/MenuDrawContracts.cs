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
            if (name == "title") TitleSettings(program, expected, failures, screen, vram);
            if (first < 0 && drawn.Length == expected.Length)
            {
                passed++; lines += drawn.Length;
                Console.WriteLine($"MENU_DRAW screen={name} lines={drawn.Length} equal texels={texels} texels_shown={(failures.Count == vramFailures ? "equal" : "differ")} words_differing_in_unshown_bits={unshown}");
                continue;
            }
            if (first < 0) first = Math.Min(drawn.Length, expected.Length);
            failures.Add($"screen {name}: {drawn.Length} lines drawn, {expected.Length} retail; first difference at {first}:\n  retail {(first < expected.Length ? expected[first] : "-")}\n  drawn  {(first < drawn.Length ? drawn[first] : "-")}");
        }
        if (cases.RootElement.TryGetProperty("wearers", out var wearers)) Wearers(disc, wearers, failures);
        foreach (var failure in failures) Console.WriteLine("MENU_DRAW_FAIL " + failure);
        if (failures.Count != 0) throw new Exception($"{failures.Count} menu screens differ from the retail menu program.");
        Console.WriteLine($"XENO_MENU_DRAW_PASS screens={passed} lines={lines}");
    }

    /// <summary>
    /// The merchant's wearer test (801cdba0) and its changes (801ce480) as retail computed them on the New Game records for
    /// every character weapon and accessory id (tests/validate_shop_draw_retail.py): the C# wearers
    /// (<see cref="MenuShopBuyScreen.Wears"/>, the accessories) and <see cref="MenuShopBuyScreen.Changes"/> on the one roster.
    /// </summary>
    private static void Wearers(XenoDisc disc, JsonElement cases, List<string> failures)
    {
        var world = XenoNewGame.Create(disc); var text = MenuText.For(disc); int count = 0, worn = 0, gunner = 0;
        foreach (var entry in cases.EnumerateArray())
        {
            int kind = entry.GetProperty("kind").GetInt32(), id = entry.GetProperty("item").GetInt32(), item = (kind + 1) << 8 | id, mask = 0;
            // Ids past the kernel table read beyond it in retail; the merchants' stock and the records never name them.
            if (id >= (kind == 0 ? text.WeaponRecords : text.AccessoryRecords)) continue;
            for (int character = 0; character < 11; character++)
            {
                var record = world.Roster.Get(character);
                if (kind == 0 ? MenuShopBuyScreen.Wears(record, id) : Array.IndexOf(record.Accessories, id) >= 0) mask |= 1 << character;
                var expected = entry.GetProperty("changes")[character];
                var (attack, attackFalls, defence, defenceFalls) = MenuShopBuyScreen.Changes(text, record, item);
                int[] mine = [attack, attackFalls ? 1 : 0, defence, defenceFalls ? 1 : 0];
                for (int i = 0; i < 4; i++)
                    if (mine[i] != expected[i].GetInt32()) { failures.Add($"801ce480 kind {kind} id {id:x2} character {character}: {string.Join(",", mine)}, retail {string.Join(",", expected.EnumerateArray())}"); return; }
                if (character == 4 && kind == 0) gunner++;
            }
            if (mask != entry.GetProperty("mask").GetInt32()) { failures.Add($"801cdba0 kind {kind} id {id:x2}: mask {mask:x}, retail {entry.GetProperty("mask").GetInt32():x}"); return; }
            if (mask != 0) worn++;
            count++;
        }
        Console.WriteLine($"MENU_DRAW_SHOP_WEARERS cases={count} worn={worn} character4_weapon_changes={gunner} equal");
    }

    /// <summary>
    /// The campaign a screen is drawn over: New Game, then the merchant session the oracle played first (its pad inputs into
    /// the one shop state, merchant 1), whose gold must come out as retail's.
    /// </summary>
    private static XenoWorld Played(XenoDisc disc, JsonElement screen)
    {
        // A route save the oracle wrote into the save block (--save-record): the same campaign.
        if (screen.TryGetProperty("save", out var save) && save.ValueKind == JsonValueKind.String) return SaveWorld(disc, save.GetString()!);
        var world = XenoNewGame.Create(disc);
        if (!screen.TryGetProperty("shop_inputs", out var inputs) || inputs.GetArrayLength() == 0) return world;
        var shop = new ShopState(DiscMenuCatalogs.For(disc).Merchants); var receipt = new PresentationReceipt(-1, 0, 1);
        if (!shop.Request(world, receipt, 1)) throw new Exception("Merchant 1 did not open.");
        foreach (var input in inputs.EnumerateArray()) shop.Press(input.GetInt32(), world.PartyFrameMask);
        if (world.Gold != screen.GetProperty("gold").GetUInt32()) throw new Exception($"The played merchant session left {world.Gold} gold, retail {screen.GetProperty("gold").GetUInt32()}.");
        return world;
    }

    /// <summary>The merchant oracle's session (tests/validate_shop_draw_retail.py, merchant 1): its pad codes (8 is no press)
    /// through the one merchant state.</summary>
    private static ShopState Merchant(XenoDisc disc, XenoWorld world, JsonElement screen)
    {
        var shop = new ShopState(DiscMenuCatalogs.For(disc).Merchants);
        int number = screen.TryGetProperty("merchant", out var m) ? m.GetInt32() : 1;
        if (!shop.Request(world, new PresentationReceipt(-1, 0, 1), number)) throw new Exception($"Merchant {number} did not open.");
        foreach (var code in screen.GetProperty("script").EnumerateArray().Select(static c => c.GetInt32())) if (code != 8) shop.Press(code, world.PartyFrameMask);
        return shop;
    }

    /// <summary>The Gear merchant oracle's session (tests/validate_gear_shop_draw_retail.py): its pad codes through the one
    /// Gear merchant state's first-screen moves.</summary>
    private static GearShopState GearMerchant(XenoDisc disc, XenoWorld world, JsonElement screen)
    {
        var catalogs = DiscMenuCatalogs.For(disc); var shop = new GearShopState(catalogs.GearEquipment, catalogs.GearMerchants);
        int number = screen.TryGetProperty("merchant", out var m) ? m.GetInt32() : 1;
        if (!shop.Request(world, new PresentationReceipt(-1, 0, 1), number)) throw new Exception($"Gear merchant {number} did not open.");
        foreach (var code in screen.GetProperty("script").EnumerateArray().Select(static c => c.GetInt32()))
        {
            if (code == 8) continue;
            if (code == 4 && !shop.Options) { if (!shop.OpenOptions(MenuGearShopScreen.OptionCount(MenuProgram.Load(disc, 8), shop.Selection))) throw new Exception("The Gear merchant's options did not open."); continue; }
            if (!shop.Move(code)) throw new Exception($"The Gear merchant does not model pad code {code} here.");
        }
        return shop;
    }

    private static int Step(PartyOrganizationState state, int rows) { state.Move(rows); return 0; }

    /// <summary>A route save (earned by play) as a campaign whose save record is New Game's image under its typed fields.</summary>
    internal static XenoWorld SaveWorld(XenoDisc disc, string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var world = XenoWorld.ReadSave(document.RootElement); world.RecordCarried ??= XenoNewGame.Create(disc).RecordCarried;
        return world;
    }

    /// <summary>--save-record=SAVE.json:OUT: the save block of <see cref="SaveWorld"/> (<see cref="XenoSaveRecord.Write"/>).</summary>
    public static void SaveRecord(string argument, string image)
    {
        int split = argument.LastIndexOf(':'); var disc = XenoDisc.OpenImage(image);
        var record = XenoSaveRecord.Write(SaveWorld(disc, argument[..split]));
        File.WriteAllBytes(argument[(split + 1)..], record);
        Console.WriteLine($"MENU_SAVE_RECORD bytes={record.Length} out={argument[(split + 1)..]}");
        // An export, not a contract run: nothing else runs.
        Environment.Exit(0);
    }

    /// <summary>The menu parameter byte 80059171 the oracle set (nonzero: a save point).</summary>
    private static int RequestMode(JsonElement screen) => screen.TryGetProperty("request_mode", out var mode) ? mode.GetInt32() : 0;

    /// <summary>
    /// The File entry over the oracle's cards (port 1 formatted, port 2 empty), the oracle's pad codes replayed through the
    /// port's states: the main menu (at a save point its cursor starts on File), File's options (<see cref="FileScreenState"/>)
    /// and, once Save is chosen, the block choice and its question (<see cref="FileSaveChoice"/>). A Yes writes the campaign
    /// through the one card codec (<see cref="XenoMemoryCard.Save"/>) into the first free name (801cb9e8); the file must equal
    /// the one retail wrote, byte for byte. "Finished" closes on a press and ends the entry; a later Confirm opens File again
    /// over the written card. The highlight and icon steps are retail's calls of 801d01d0 up to the drawn frame.
    /// </summary>
    private static MenuFileView FileView(XenoDisc disc, XenoWorld world, JsonElement screen, bool print = false)
    {
        var codes = screen.GetProperty("script").EnumerateArray().Select(static c => c.GetInt32()).Where(static c => c != 8).ToArray();
        var cards = screen.TryGetProperty("card", out var card) ? card.EnumerateObject().ToDictionary(static f => f.Name, static f => Convert.FromHexString(f.Value.GetString()!)) : [];
        int ticks = screen.TryGetProperty("card_calls", out var calls) ? calls.GetInt32() : 1;
        var menu = new MainMenuState(); menu.Open(world, 0, RequestMode(screen));
        if (codes.Length == 0) throw new Exception("The File script has no input.");
        var files = new List<byte[]>(); FileScreenState? options = null; FileSaveChoice? save = null; (int, byte[])? written = null;
        foreach (int code in codes)
        {
            if (options == null)
            {
                if (code is 1 or 3) { menu.Press(code == 1 ? MainMenuInput.Down : MainMenuInput.Up); continue; }
                if (code != 4 || menu.Cursor != (int)MainMenuEntry.File) throw new Exception($"Pad code {code} at the top level (cursor {menu.Cursor}) does not open File.");
                options = new FileScreenState(); if (!options.Open(menu)) throw new Exception("File did not open.");
                continue;
            }
            if (save == null)
            {
                if (options.IsOpen)
                {
                    if (options.Press(code) == FileScreenResult.Chosen)
                    {
                        if (options.Option != FileOption.Save) throw new Exception($"File / {options.Option} is not replayed.");
                        save = MenuFileView.SaveChoice(files.Count); if (!save.Open()) throw new Exception("The block choice found no card.");
                    }
                    continue;
                }
                throw new Exception("File closed before the script ended.");
            }
            var result = save.Press(code);
            if (result == FileSaveResult.Write)
            {
                int slot = save.ChosenFile == FileSaveChoice.Free ? files.Count : save.ChosenFile;
                int[] party = [.. menu.Party.ToArray().Select(static p => p < 0 ? 0xff : p)];
                var file = XenoMemoryCard.Save(disc, world, party, slot, 1, out _);
                string name = XenoMemoryCard.FileName(slot)[5..];
                if (!cards.TryGetValue(name, out var retail)) throw new Exception($"Retail wrote no {name}.");
                int differs = Enumerable.Range(0, XenoMemoryCard.FileSize).FirstOrDefault(i => file[i] != retail[i], -1);
                if (differs >= 0) throw new Exception($"The port's card file differs from retail's at +{differs:x}: {file[differs]:x2}, retail {retail[differs]:x2}.");
                written = (slot, file);
                if (Environment.GetEnvironmentVariable("MENU_DRAW_DUMP") is { Length: > 0 } dumpTo) { File.WriteAllBytes(Path.Combine(dumpTo, "port-" + name), file); File.WriteAllBytes(Path.Combine(dumpTo, "retail-" + name), retail); }
                if (print) Console.WriteLine($"MENU_DRAW_FILE_SAVE screen={screen.GetProperty("name").GetString()} file={name} bytes={file.Length} equal_to_retail");
                save.Written();
            }
            // "Finished" closed or the choice cancelled: the entry ends (back at the top level). The cards' map is the scan's
            // at File's start (801d9c84): the written file shows from the next File.
            if (save.Stage == FileSaveStage.Done)
            {
                if (written is var (at, bytes)) { if (at == files.Count) files.Add(bytes); else files[at] = bytes; written = null; }
                save = null; options = null;
            }
        }
        if (options == null) throw new Exception("The File script ends outside File.");
        if (save == null && options.IsOpen == false) throw new Exception("File's options are not shown at the script's end.");
        return MenuFileView.Of(menu, options, [.. files], ticks, save);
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
        var state = new MainMenuState(); state.Open(world, 0, RequestMode(screen));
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
            // The Gear merchant (tests/validate_gear_shop_draw_retail.py, merchant 1): its first screen, the oracle's moves.
            case "gear-main" or "gear-main-up" or "gear-main-down" or "gear-buy" or "gear-sell" or "gear-tune" or "gear-tune-moved" or "gear-buy-back":
                MenuGearShopScreen.Main(MenuProgram.Load(disc, 8), XenoFont.Load(disc), MenuGearShopScreen.View(GearMerchant(disc, world, screen)), table); break;
            case "shop-main": MenuShopScreen.Main(MenuProgram.Load(disc, 7), XenoFont.Load(disc), 2, table); break;
            case "shop-sell-categories" or "shop-sell-categories-moved":
            {
                var shop = Merchant(disc, world, screen);
                if (shop.Page != ShopPage.Categories) throw new Exception($"The merchant is on page {shop.Page}, not Sell's categories.");
                MenuShopScreen.SellCategories(MenuProgram.Load(disc, 7), XenoFont.Load(disc), shop.Category, table); break;
            }
            case "shop-sell-equipped" or "shop-sell-equipped-moved":
            {
                var shop = Merchant(disc, world, screen);
                if (shop.Page != ShopPage.Equipped) throw new Exception($"The merchant is on page {shop.Page}, not the equipped selector.");
                int[] shown = [.. Enumerable.Range(0, shop.EquippedCount).Select(i => shop.EquippedChoices[i]!.Id)];
                MenuShopQuestionScreen.Equipped(MenuProgram.Load(disc, 7), XenoFont.Load(disc), shown, shop.EquippedCursor, table); break;
            }
            case "shop-sell-items" or "shop-sell-chosen" or "shop-sell-worn" or "shop-sell-worn-chosen": { var merchant = MenuProgram.Load(disc, 7); MenuShopSellScreen.Draw(merchant, MenuShopSellScreen.View(disc, Merchant(disc, world, screen), screen.GetProperty("list_cursor_calls").GetInt32()), table); break; }
            case "shop-buy-confirm" or "shop-buy-confirm-yes" or "shop-buy-cancel" or "shop-sell-confirm" or "shop-sell-cancel":
            {
                var merchant = MenuProgram.Load(disc, 7); var shop = Merchant(disc, world, screen);
                int message = MenuShopQuestionScreen.Message(shop.Page) ?? throw new Exception($"The merchant is on page {shop.Page}, not a question.");
                uint? total = shop.Page == ShopPage.BuyConfirm ? shop.PurchaseTotal : shop.Page == ShopPage.SellConfirm ? shop.SaleTotal : null;
                MenuShopQuestionScreen.Draw(merchant, XenoFont.Load(disc), message, shop.Confirmation, total, shop.Selection, table); break;
            }
            case "shop-buy" or "shop-buy-chosen" or "shop-buy-weapon" or "shop-buy-scrolled": { var merchant = MenuProgram.Load(disc, 7); MenuShopBuyScreen.Draw(merchant, MenuShopBuyScreen.View(disc, merchant, Merchant(disc, world, screen), screen.GetProperty("list_cursor_calls").GetInt32()), table); break; }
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
            case "file" or "file-save" or "file-saved" or "file-block" or "file-block-moved" or "file-ask" or "file-ask-yes" or "file-finished":
                MenuFileScreen.Draw(program, FileView(disc, world, screen, print: true), table, XenoFont.Load(disc)); break;
            case "abilities" or "abilities-next":
                MenuAbilitiesScreen.Draw(program, AbilitiesView(disc, program, world, state, screen), table); break;
            // Mode 1 (the party order program, 16/4): New Game's party and reserve (the one organisation state), cursor 0.
            case "party":
            {
                var party = MenuProgram.Load(disc, 4); var installed = XenoNames.Load(disc); var organisation = new PartyOrganizationState([.. Enumerable.Range(0, 11).Select(id => installed[id])]);
                if (!organisation.Request(world, new PresentationReceipt(-1, 0, 1))) throw new Exception("The party order did not open.");
                MenuPartyScreen.Draw(party, MenuPartyScreen.View(world, organisation.Party, organisation.Reserve, 0, 0), table); break;
            }
            // Mode 1 over a route save (the oracle's --save-record of gangway-work 45sigurd): its pad codes through the one
            // organisation state (0 right, 1 down, 2 left, 3 up, 4 confirm, 5 cancel).
            case "party-reserve" or "party-picked" or "party-picked-moved":
            {
                var party = MenuProgram.Load(disc, 4); var installed = XenoNames.Load(disc); var organisation = new PartyOrganizationState([.. Enumerable.Range(0, 11).Select(id => installed[id])]);
                if (!organisation.Request(world, new PresentationReceipt(-1, 0, 1))) throw new Exception("The party order did not open.");
                foreach (int code in screen.GetProperty("script").EnumerateArray().Select(static c => c.GetInt32()))
                    _ = code switch { 0 => organisation.Select(PartySide.Reserve) ? 0 : 0, 2 => organisation.Select(PartySide.Party) ? 0 : 0, 1 => Step(organisation, 1), 3 => Step(organisation, -1), 4 => (int)organisation.Confirm(), 5 => (int)organisation.Back(), _ => 0 };
                MenuPartyScreen.Draw(party, MenuPartyScreen.View(world, organisation, 0), table); break;
            }
            // Mode 2 (the title's load screen): 801c6aa0 starts the cursor at 1 (Continue) outside mode 0.
            case "title": MenuTitleScreen.Draw(program, 1, table); break;
            default: return null;
        }
        return table.Drawn().SelectMany(static packet => packet.Lines()).ToArray();
    }

    /// <summary>
    /// The title's added Settings entry (<see cref="MenuTitleScreen"/>): with it drawn, the retail packets are unchanged and in
    /// retail order (the screen with the Settings packets removed equals the retail recording, cursor on Continue), and the
    /// fourth row has the third's packet forms and spacing: the title arc's places are the top level's (so its entry 3 is
    /// the arc's next place), the orb is the third orb's packet (same size, texels, CLUT, page; selected: the selected
    /// form) moved by the arc's step, the label is opaque raw POLY_FT4s (the label glyphs' form) starting at the third
    /// label's offset from its orb, one 8 x 8 letter per 8 pixels, and the cursor on it is the cursor's packets at table
    /// index 3.
    /// </summary>
    private static void TitleSettings(MenuProgram program, string[] retail, List<string> failures, JsonElement screen, MenuVram vram)
    {
        static string[] Lines(System.Collections.Generic.IEnumerable<MenuPacket> packets) => packets.SelectMany(static p => p.Lines()).ToArray();
        static (int X, int Y) Corner(MenuPacket p) => ((short)(p.Words[1] & 0xffff), (short)(p.Words[1] >> 16));
        void Fail(string what) => failures.Add("title Settings: " + what);
        for (int entry = 0; entry < MenuTitleScreen.Entries; entry++)
            if (program.Word(MenuTitleScreen.ArcTable + (uint)entry * 8) != program.Word(MenuMainScreen.ArcTable + (uint)entry * 8)) Fail($"title arc entry {entry} is not the top level's place");
        var table = new MenuOrderTable(); MenuTitleScreen.Draw(program, MenuTitleScreen.Continue, table, vram);
        var label = new List<MenuPacket>(); MenuTitleScreen.SettingsLabel(program, vram, label.Add);
        var orb = new List<MenuPacket>(); MenuTitleScreen.SettingsOrb(program, orb.Add, false);
        var row = Lines(label.Concat(orb)).ToHashSet();
        var drawn = Lines(table.Drawn());
        var without = drawn.Where(line => !row.Contains(line)).ToArray();
        if (!without.SequenceEqual(retail)) Fail("the retail rows changed when the fourth row is drawn");
        if (drawn.Length != retail.Length + label.Count + orb.Count) Fail($"{drawn.Length - retail.Length} packets added, expected {label.Count + orb.Count}");
        // The third row's packets.
        var third = new List<MenuPacket>(); program.Glyphs.Emit(third.Add, program.Word(MenuTitleScreen.ArcTable + MenuTitleScreen.NewGame * 8), 0xa0, 0x96);
        var thirdLabel = new List<MenuPacket>(); program.Glyphs.Emit(thirdLabel.Add, program.Word(MenuTitleScreen.ArcTable + MenuTitleScreen.NewGame * 8 + 4), 0xa0, 0x96);
        var step = (X: Corner(orb[0]).X - Corner(third[0]).X, Y: Corner(orb[0]).Y - Corner(third[0]).Y);
        var nextPlace = new List<MenuPacket>(); program.Glyphs.Emit(nextPlace.Add, program.Word(MenuMainScreen.ArcTable + 3 * 8), 0xa0, 0x96);
        if (orb.Count != 1 || third.Count != 1) Fail("an orb is not one packet");
        else
        {
            for (int i = 0; i < 9; i++)
            {
                uint mine = orb[0].Words[i], theirs = third[0].Words[i];
                // Corner words (1, 3, 5, 7) move by the step; the rest (code, texels, CLUT, page) are the same.
                if (i % 2 == 1) theirs = (uint)(ushort)((short)(theirs & 0xffff) + step.X) | (uint)(ushort)((short)(theirs >> 16) + step.Y) << 16;
                if (mine != theirs) Fail($"orb word {i} is {mine:x8}, the third orb's form {theirs:x8}");
            }
            if (!orb[0].Words.SequenceEqual(nextPlace[0].Words)) Fail("the fourth orb is not the arc's next place");
            var selected = new List<MenuPacket>(); MenuTitleScreen.SettingsOrb(program, selected.Add, true);
            var thirdSelected = new List<MenuPacket>(); program.Glyphs.Emit(thirdSelected.Add, program.Word(MenuTitleScreen.ArcTable + MenuTitleScreen.NewGame * 8) + 0xd, 0xa0, 0x96);
            for (int i = 0; i < 9; i += 2) if (i > 0 && selected[0].Words[i] != thirdSelected[0].Words[i]) Fail($"selected orb word {i} differs from the third's selected form");
        }
        var places = MenuTitleScreen.LetterPlaces(program, vram, out _);
        var labelOffset = (X: Corner(label[0]).X - places[0] - Corner(orb[0]).X, Y: Corner(label[0]).Y - Corner(orb[0]).Y);
        var thirdOffset = (X: Corner(thirdLabel[0]).X - Corner(third[0]).X, Y: Corner(thirdLabel[0]).Y - Corner(third[0]).Y);
        if (labelOffset != thirdOffset) Fail($"label offset {labelOffset} from its orb, the third's {thirdOffset}");
        for (int i = 0; i < label.Count; i++)
        {
            if (label[i].Code != thirdLabel[0].Code || label[i].Words.Length != thirdLabel[0].Words.Length) Fail($"letter {i} is GPU command {label[i].Code:x2}, the third label's {thirdLabel[0].Code:x2}");
            if (i > 0)
            {
                // Ink one column after the previous letter's ink (the ink read from the VRAM checked against retail below).
                var (first, _) = vram.Ink(program.Glyphs[MenuTitleScreen.Letter(MenuTitleScreen.SettingsWord[i])][0]);
                var (_, previousLast) = vram.Ink(program.Glyphs[MenuTitleScreen.Letter(MenuTitleScreen.SettingsWord[i - 1])][0]);
                if (Corner(label[i]).X + first != Corner(label[i - 1]).X + previousLast + 2 || Corner(label[i]).Y != Corner(label[0]).Y) Fail($"letter {i}'s ink does not start one column after letter {i - 1}'s");
            }
        }
        var cursorTable = new MenuOrderTable(); MenuTitleScreen.Draw(program, MenuTitleScreen.Settings, cursorTable, vram);
        var cursor = new List<MenuPacket>(); MenuMainScreen.Cursor(program, MenuTitleScreen.Settings, cursor.Add);
        var cursorThird = new List<MenuPacket>(); MenuMainScreen.Cursor(program, MenuTitleScreen.NewGame, cursorThird.Add);
        if (!Lines(cursorTable.Drawn()).Contains(Lines(cursor)[^1]) || cursor.Count != cursorThird.Count || cursor[^1].Words[2] != cursorThird[^1].Words[2] || cursor[^1].Words[4] != cursorThird[^1].Words[4]) Fail("the cursor on the fourth row is not the cursor's form at table index 3");
        if (failures.Any(static f => f.StartsWith("title Settings", StringComparison.Ordinal))) return;
        // The letters' texels against the VRAM the retail load screen has filled (the oracle records the alphabet with it).
        int before = failures.Count; var (texels, _) = CompareTexels(screen, Lines(label), vram.Vram, "title Settings label", failures);
        if (failures.Count != before) return;
        // Each 8 x 8 quad samples its 9 x 9 texel rectangle (the compare takes the corner texels inclusive).
        if (texels != label.Count * 9 * 9) { Fail($"{texels} label texels found in the retail VRAM, {label.Count * 9 * 9} sampled"); return; }
        Console.WriteLine($"MENU_DRAW_TITLE_SETTINGS rows=4 retail_rows=equal added={label.Count + orb.Count} orb=third_form step=({step.X},{step.Y}) arc_place=next label=2d x{label.Count} offset=({labelOffset.X},{labelOffset.Y})=third letters=ink+1 width={MenuTitleScreen.SettingsWidth(program, vram)} letter_texels={texels} equal cursor=index3");
    }

    /// <summary>The VRAM the menu program has filled when the screen is drawn (same New Game state).</summary>
    private static MenuVram Vram(string name, XenoDisc disc, MenuProgram program, JsonElement screen)
    {
        var world = Played(disc, screen); var state = new MainMenuState(); state.Open(world, 0, RequestMode(screen));
        var vram = new MenuVram(program, XenoFont.Load(disc), disc); var installed = XenoNames.Load(disc);
        if (name.StartsWith("party", StringComparison.Ordinal))
        {
            var party = MenuProgram.Load(disc, 4); var partyVram = new MenuVram(party, XenoFont.Load(disc), disc);
            for (int slot = 0; slot < 3; slot++) if (state.Party[slot] >= 0) partyVram.Portrait(slot, state.Party[slot]);
            partyVram.PartyOrderNames(id => world.Names.Resolve(id, installed[id]));
            return partyVram;
        }
        // The Gear merchant's start: its text items (801cce90, row base 2) and the pilot's Gear name (801cf38c).
        if (name.StartsWith("gear-", StringComparison.Ordinal))
        {
            var gearProgram = MenuProgram.Load(disc, 8); var gearVram = new MenuVram(gearProgram, XenoFont.Load(disc), disc);
            gearVram.MenuTexts(MenuGearShopScreen.ItemTextIds(gearProgram), MenuGearShopScreen.ItemRowBase);
            var shop = GearMerchant(disc, world, screen); int slot = shop.Pilot!.Gear.Id + 0xb;
            // 801d5828: the open entry's option texts over the same strips (801cce90, row base 2).
            if (shop.Options) gearVram.MenuTexts(MenuGearShopScreen.OptionTextIds(gearProgram, shop.Selection), MenuGearShopScreen.ItemRowBase);
            gearVram.GearShopName(world.Names.Resolve(slot, installed[slot]));
            return gearVram;
        }
        // The merchant's first screen: its text items (801cbc88 -> 801c5cbc, row base 2).
        if (name.StartsWith("shop", StringComparison.Ordinal))
        {
            var merchant = MenuProgram.Load(disc, 7); var shopVram = new MenuVram(merchant, XenoFont.Load(disc), disc);
            shopVram.MenuTexts(MenuShopScreen.ItemTextIds(merchant), MenuShopScreen.ItemRowBase);
            // Sell's categories (801d1ca4): 801cbc88(1, 4, ..., 801d1fd0) over the same strips.
            if (name.StartsWith("shop-sell-categories", StringComparison.Ordinal)) shopVram.MenuTexts(MenuShopScreen.CategoryTextIds(merchant), MenuShopScreen.ItemRowBase);
            if (name is "shop-buy-confirm" or "shop-buy-confirm-yes" or "shop-buy-cancel" or "shop-sell-confirm" or "shop-sell-cancel")
            {
                var shop = Merchant(disc, world, screen);
                shopVram.MessageLines(MenuShopQuestionScreen.Message(shop.Page)!.Value);
            }
            else if (name.StartsWith("shop-buy", StringComparison.Ordinal))
            {
                for (int slot = 0; slot < 3; slot++) if (state.Party[slot] >= 0) shopVram.Portrait(slot, state.Party[slot]);
                var shop = Merchant(disc, world, screen);
                shopVram.ShopBuyPage(MenuShopBuyScreen.View(disc, merchant, shop, 0), MenuText.For(disc));
            }
            else if (name.StartsWith("shop-sell-equipped", StringComparison.Ordinal))
            {
                for (int slot = 0; slot < 3; slot++) if (state.Party[slot] >= 0) shopVram.Portrait(slot, state.Party[slot]);
                shopVram.MessageLines(MenuShopQuestionScreen.ChooseMember);
            }
            else if (name.StartsWith("shop-sell-", StringComparison.Ordinal) && !name.StartsWith("shop-sell-categories", StringComparison.Ordinal))
            {
                for (int slot = 0; slot < 3; slot++) if (state.Party[slot] >= 0) shopVram.Portrait(slot, state.Party[slot]);
                shopVram.ShopSellPage(MenuShopSellScreen.View(disc, Merchant(disc, world, screen), 0), MenuText.For(disc));
            }
            return shopVram;
        }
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
        if (name.StartsWith("file", StringComparison.Ordinal))
        {
            var file = FileView(disc, world, screen); vram.CardIcons(file);
            if (file.Save?.Message is >= 0 and var message) vram.MessageLines(message);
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
