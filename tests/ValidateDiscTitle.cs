// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// The disc path's title, played with real input (Godot input actions). The normal startup's path choice
/// (<see cref="TitleLoop.ChooseStartupPath"/>, no switch) must pick the disc path for the installed discs; then the startup
/// scene starts field 490, whose script waits for confirm and raises the load screen (menu request 2).
/// Modes: --new-game (default): New Game, the field mode leaves through fe 83 and field 4 starts.
/// --save=FIELD: (analysis start: FIELD from New Game's campaign, as validate_disc_menus) the menu button's main menu,
/// File / Save into slot 1; then the title again, Continue, slot 1: the loaded save record's field and entry start and the
/// campaign (gold, play time, variables) is the saved one.
/// Args: --disc-root=PATH --save-root=DIR --capture-prefix=PREFIX [--skip=all (analysis: other lanes' opcodes stepped over)].
/// </summary>
public partial class ValidateDiscTitle : Node
{
    private string _prefix = "user://disc-title"; private int _captures;
    private bool _routeMenuPlayer;

    /// <summary>Milliseconds from the process's start to the game's first C# code (<see cref="LaunchClock"/>). Godot draws
    /// the boot splash before it starts .NET, so the splash - the first frame the player sees - was on screen by then:
    /// an upper bound for the first Wol frame.</summary>
    private double _firstScriptMs;
    private static double SinceLaunchMs() => LaunchClock.SinceProcessStart(DateTime.Now);
    /// <summary>--boot fails when the first Wol frame takes longer than this (the owner's limit: under one second).</summary>
    public const double FirstWolFrameLimitMs = 1000;

    public override async void _Ready()
    {
        _firstScriptMs = LaunchClock.SinceProcessStart(LaunchClock.FirstCode);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            int saveField = -1, talk = -1, menuField = -1; bool saveWord = false, boot = false; string mapSave = ""; string[] skips = []; string saveRoot = ""; var requests = new System.Collections.Generic.List<(int Request, int Parameter)>();
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                string Value() => arg[(arg.IndexOf('=') + 1)..];
                if (arg.StartsWith("--save=", StringComparison.Ordinal)) saveField = int.Parse(Value());
                else if (arg.StartsWith("--map-save=", StringComparison.Ordinal)) mapSave = Value();
                else if (arg.StartsWith("--save-root=", StringComparison.Ordinal)) saveRoot = Value();
                else if (arg.StartsWith("--talk=", StringComparison.Ordinal)) talk = int.Parse(Value());
                else if (arg == "--save-word") saveWord = true;
                else if (arg == "--boot") boot = true;
                else if (arg == "--route-menu-player") _routeMenuPlayer = true;
                else if (arg.StartsWith("--attract=", StringComparison.Ordinal)) _attract = int.Parse(Value());
                else if (arg.StartsWith("--movie-seconds=", StringComparison.Ordinal)) _movieSeconds = double.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--menus=", StringComparison.Ordinal))
                {
                    var parts = Value().Split(':'); menuField = int.Parse(parts[0]);
                    foreach (string item in parts[1].Split(',')) { var rp = item.Split('/'); requests.Add((int.Parse(rp[0]), int.Parse(rp[1]))); }
                }
                else if (arg.StartsWith("--capture-prefix=", StringComparison.Ordinal)) _prefix = Value();
                else if (arg.StartsWith("--skip=", StringComparison.Ordinal)) skips = Value().Split(',');
            }
            var skipped = new System.Collections.Generic.SortedDictionary<string, int>();
            DiscFieldView.InterpreterCreated = vm =>
            {
                foreach (var info in FieldOpcodes.All)
                    if ((skips.Contains(info.Name) || skips.Contains("all")) && !vm.IsImplemented(info.Code) && info.Flow == OpcodeFlow.Next)
                    {
                        string name = info.Name;
                        vm.Register(info.Code, machine => { skipped[name] = skipped.GetValueOrDefault(name) + 1; machine.Advance(FieldOpcodes.Decode(machine.Code, machine.Entity.Pc).Length); });
                    }
            };
            var loop = GetNode<TitleLoop>("/root/TitleLoop");
            if (saveRoot == "") throw new ArgumentException("--save-root=DIR is required (the validator does not touch the player's saves).");
            loop.SaveRoot = saveRoot;
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            if (!XenogearsAssets.CopiedDiscsInstalled) throw new Exception("The copied discs are not installed at " + TitleLoop.DiscRoot + ".");
            if (assets.Failure != "") throw new Exception(assets.Failure);
            GD.Print($"DISC_TITLE startup disc_root={TitleLoop.DiscRoot} packs={assets.EnabledPacks.Count}");

            if (boot)
            {
                string before = PreferencesHash();
                await Boot(loop);
                string after = PreferencesHash();
                GD.Print($"DISC_TITLE preferences {ProjectSettings.GlobalizePath(Wol.Engine.Display.DisplaySettings.Preferences)} before={before[..Math.Min(16, before.Length)]} after={after[..Math.Min(16, after.Length)]} unchanged={before == after}");
                if (before != after) throw new Exception("The player's preferences file changed.");
            }
            else if (mapSave != "")
            {
                await MapSave(loop, mapSave, saveRoot);
            }
            else if (menuField >= 0)
            {
                await MenuScreens(loop, menuField, requests);
            }
            else if (saveField < 0)
            {
                await Title(loop);
                // The port's Settings entry: the fourth row underneath Sound (Down twice from Continue), then Up to New Game.
                await Tap("ui_down"); await Seconds(0.2); LoadScreenFrame(loop, "sound");
                await Tap("ui_down"); await Seconds(0.2); await Capture("settings-cursor"); LoadScreenFrame(loop, "settings");
                await Tap("ui_up"); await Seconds(0.2); LoadScreenFrame(loop, "sound");
                await Tap("ui_up"); await Seconds(0.2); LoadScreenFrame(loop, "continue");
                await Tap("ui_up"); await Seconds(0.2); await Capture("new-game-cursor"); LoadScreenFrame(loop, "new_game"); await Tap("ui_accept");
                await FieldStarts(loop, 4, 240);
                GD.Print($"DISC_TITLE new_game field={loop.FieldId} entry={loop.FieldEntry} resume={loop.Campaign!.Resume.Field}/{loop.Campaign.Resume.Entry} var46={loop.Campaign.Variables.Read(0x46, false)} play_time={loop.Campaign.PlayTime}");
                await Seconds(3); await Capture("field4");
            }
            else
            {
                // Analysis start in a field whose script allows saving (fe 99), with New Game's campaign.
                loop.ChangeField(saveField);
                while (!IsInstanceValid(loop.DiscField) || loop.DiscField!.Interpreter == null) { await Frame(); Fail(loop); }
                var view = loop.DiscField!;
                ulong waitEnd = Time.GetTicksMsec() + 90000;
                while (Time.GetTicksMsec() < waitEnd && !(view.Host.PlayerControlTicked && view.Host.Control.PlayerHold == 0 && !view.State.MenuDisabled))
                {
                    if (view.Host.DialogueWindows.Windows.Any(w => w.Closing == 0)) await Tap("ui_accept"); else await Seconds(0.2);
                    Fail(loop);
                }
                await Seconds(2);
                if (talk >= 0)
                {
                    // The save point's talk (entry 2: fe 99 00, fe 55, fe 87), started as a talk request starts it (analysis:
                    // the player is not walked to the save point).
                    var target = view.Interpreter.Entities[talk]; var slot = target.Slots.First(s => s.IsFree && !s.Reserved);
                    slot.Pc = (ushort)view.Interpreter.Script.Entry(talk, 2); slot.Priority = 3; slot.Script = 2;
                    GD.Print($"DISC_TITLE talk (analysis only) actor={talk} entry=2 pc={slot.Pc:x4}");
                }
                else
                {
                    // --save-word (analysis only): the save point's fe 99 00 (800b236c = 1), so the menu button's main menu
                    // allows File / Save; the fields that hold a save point do not load on the disc path yet.
                    if (saveWord) { view.State.Menus.Mode = 1; GD.Print("DISC_TITLE save word (analysis only) 800b236c=1"); }
                    await Tap("battle_medium");
                }
                for (int frame = 0; frame < 120 && !loop.MainMenu.IsOpen; frame++) { await Frame(); Fail(loop); }
                if (!loop.MainMenu.IsOpen) throw new Exception("The main menu did not open.");
                GD.Print($"DISC_TITLE main_menu open parameter={view.State.Menus.Parameter:x2} time=\"{loop.MainMenu.TimeText}\" play_time={loop.Campaign!.PlayTime}");
                while (loop.MainMenu.State.Cursor != (int)MainMenuEntry.File) await Tap("ui_up");
                await Tap("ui_accept"); await Seconds(0.2); await Capture("file"); FileFrame(loop, "before_save");
                for (int i = 0; i < 6 && loop.MainMenu.FileScreen is { } file && file.Cursor != (int)FileOption.Save; i++) await Tap("ui_up");
                await Tap("ui_accept"); await Seconds(0.2); await Capture("file-save");
                await SaveOnFirstBlock(loop, "");
                GD.Print($"DISC_TITLE save status=\"{loop.MainMenu.Status}\" occupied={loop.Occupied(0)}");
                if (!loop.Occupied(0)) throw new Exception("The save was not written: " + loop.MainMenu.Status);
                await Capture("saved");
                // The File entry again: the saved block's icon on the card.
                if (loop.MainMenu.State.Cursor == (int)MainMenuEntry.File) { await Tap("ui_accept"); await Seconds(0.2); await Capture("file-used"); FileFrame(loop, "after_save"); await Tap("ui_cancel"); await Seconds(0.2); }
                var world = loop.Campaign!;
                // The play time the save holds (the counter runs on while the menu is open, as in retail).
                // The slot's memory-card file: data word 0 is the play time (801cbca0).
                var saveFile = System.IO.File.ReadAllBytes(System.IO.Path.Combine(ProjectSettings.GlobalizePath(saveRoot), XenoMemoryCard.FileName(0)[5..]));
                if (saveFile.Length != XenoMemoryCard.FileSize || saveFile[0] != 'S' || saveFile[1] != 'C') throw new Exception("The save is not a memory-card block.");
                uint gold = world.Gold, time = System.BitConverter.ToUInt32(saveFile, XenoMemoryCard.HeaderSize);
                GD.Print($"DISC_TITLE card file={XenoMemoryCard.FileName(0)} bytes={saveFile.Length} sum_ok={XenoMemoryCard.Checksum(saveFile.AsSpan(XenoMemoryCard.HeaderSize, XenoMemoryCard.DataSize)) == saveFile[XenoMemoryCard.HeaderSize + 0x1eff]}"); int field = world.Resume.Field, entry = world.Resume.Entry, saved54 = world.Variables.Read(0x54, false);
                string words = string.Join(",", world.Variables.Words.ToArray().Take(0x200).Select(w => w.ToString("x")));
                GD.Print($"DISC_TITLE saved field={field} entry={entry} var54={saved54} gold={gold} play_time={time}");
                while (loop.MainMenu.IsOpen) { await Tap("ui_cancel"); Fail(loop); }
                // Back to the title: the normal startup again.
                await Title(loop);
                await Tap("ui_accept"); await Seconds(0.4); await Capture("continue-slots");
                await Tap("ui_accept");
                await FieldStarts(loop, field & 0x3fff, 240);
                var loaded = loop.Campaign!;
                string after = string.Join(",", loaded.Variables.Words.ToArray().Take(0x200).Select(w => w.ToString("x")));
                GD.Print($"DISC_TITLE continue field={loop.FieldId} entry={loop.FieldEntry} expected_entry={((field & 0x3fff) < 0x400 ? saved54 : entry)} gold={loaded.Gold}/{gold} play_time={loaded.PlayTime}>={time} variables_equal_except_46_4={Equal(words, after)}");
                if (loaded.Gold != gold || loaded.PlayTime < time) throw new Exception("The loaded campaign is not the saved one.");
                await Seconds(3); await Capture("continued");
            }
            if (skipped.Count > 0) GD.Print("DISC_TITLE skipped (analysis only): " + string.Join(" ", skipped.Select(kv => $"{kv.Key}x{kv.Value}")));
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("DISC_TITLE error " + error); }
        GetTree().Quit(code);
    }

    /// <summary>
    /// --menus=FIELD:R/P,... (analysis only): in FIELD the validator raises menu request R with parameter P as its opcode
    /// does (80059171 = P, 800adb64 = R, 8004f350 + 1: fe 56 / fe 58 / fe 5a / fe da), because the fields whose scripts
    /// raise them do not load on the disc path yet; the field loop serves it (800789b8), the typed screen opens over the one
    /// campaign, the player leaves it with real input and the service's tail runs.
    /// </summary>
    private async Task MenuScreens(TitleLoop loop, int field, System.Collections.Generic.List<(int Request, int Parameter)> requests)
    {
        loop.ChangeField(field);
        while (!IsInstanceValid(loop.DiscField) || loop.DiscField!.Interpreter == null) { await Frame(); Fail(loop); }
        var view = loop.DiscField!; var menus = view.State.Menus;
        ulong waitEnd = Time.GetTicksMsec() + 90000;
        while (Time.GetTicksMsec() < waitEnd && !(view.Host.PlayerControlTicked && view.Host.Control.PlayerHold == 0 && !view.State.MenuDisabled))
        {
            if (view.Host.DialogueWindows.Windows.Any(w => w.Closing == 0)) await Tap("ui_accept"); else await Seconds(0.2);
            Fail(loop);
        }
        await Seconds(1);
        foreach (var (request, parameter) in requests)
        {
            menus.Parameter = parameter; menus.Raise(request);
            GD.Print($"DISC_TITLE raise (analysis only) request={request:x2} parameter={parameter} module={FieldMenus.Module(request)}");
            for (int frame = 0; frame < 120 && !loop.DiscMenuOpen; frame++) { await Frame(); Fail(loop); }
            if (!loop.DiscMenuOpen) throw new Exception($"Request {request:x2} was not served.");
            await Seconds(0.4); await Capture($"request-{request:x2}");
            var world = loop.Campaign!;
            if (_routeMenuPlayer && request is FieldMenus.NameEntry or FieldMenus.PartyOrganization)
            {
                var player = new RouteBattlePlayer.DiscMenuPlayer();
                for (int frame = 0; loop.DiscMenuOpen; frame++)
                {
                    if (frame >= 2400) throw new Exception("Route menu player exceeded 2400 frames.");
                    string? action = player.Step(loop);
                    if (player.Decision != "") throw new Exception(player.Decision);
                    if (action != null) Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
                    await Frame();
                    if (action != null) Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
                    Fail(loop);
                }
                player.Finish(loop);
                if (player.Decision != "") throw new Exception(player.Decision);
                for (int frame = 0; loop.Paused && !loop.DiscMenuOpen && frame < 900; frame++) { await Frame(); Fail(loop); }
                if (loop.Paused || loop.DiscMenuOpen) throw new Exception("The route menu did not restore the field.");
                GD.Print("DISC_TITLE route_menu_player closed " + player.Description);
            }
            else switch (request)
            {
                case FieldMenus.PartyOrganization:
                {
                    var state = loop.PartyOrganization.State!;
                    GD.Print($"DISC_TITLE party status=\"{loop.PartyOrganization.Status}\" party={string.Join(",", state.Party.ToArray())} lines={loop.PartyOrganization.DrawnFrame?.Drawn().Sum(static p => p.Lines().Count()) ?? -1}");
                    // Pick the leader (the cursor goes to the reserve, the mark stays on him), then release and leave.
                    await Tap("ui_accept"); await Seconds(0.3); await Capture("party-picked");
                    GD.Print($"DISC_TITLE party picked={state.Picked} side={state.Side} row={state.Row} lines={loop.PartyOrganization.DrawnFrame?.Drawn().Sum(static p => p.Lines().Count()) ?? -1}");
                    await Tap("ui_cancel"); await Tap("ui_cancel");
                    break;
                }
                case FieldMenus.NameEntry:
                {
                    var state = loop.NameEntry.State!;
                    GD.Print($"DISC_TITLE name_entry slot={state.Target.Index} name=\"{new string(state.Text)}\"");
                    for (int i = 0; i < 20 && loop.NameEntry.IsOpen; i++) { await Tap("ui_accept"); Fail(loop); }
                    GD.Print($"DISC_TITLE name_entry entered name=\"{world.Names.Resolve(parameter, "?")}\"");
                    break;
                }
                case FieldMenus.GearShop:
                {
                    var state = loop.GearShop.State!;
                    GD.Print($"DISC_TITLE gear_shop merchant={state.Merchant.Merchant} stock={state.Merchant.Stock.Length} pilot={state.Pilot!.Id} gold={world.Gold}");
                    for (int i = 0; i < 6 && loop.GearShop.IsOpen; i++) { await Tap("ui_cancel"); Fail(loop); }
                    break;
                }
                case FieldMenus.SavePrompt:
                {
                    GD.Print($"DISC_TITLE save_prompt text=\"{loop.SavePromptText.Replace('\n', ' ')}\"");
                    await Tap("ui_accept"); await Seconds(0.4); await Capture("save-slots");
                    await Tap("ui_accept"); await Seconds(0.4);
                    GD.Print($"DISC_TITLE save_prompt saved occupied={loop.Occupied(0)}");
                    break;
                }
            }
            for (int frame = 0; frame < 120 && loop.DiscMenuOpen; frame++) { await Frame(); Fail(loop); }
            await Seconds(0.3); Fail(loop);
            if (_routeMenuPlayer)
            {
                // Party completion schedules its native party reload on the next field tick.
                for (int frame = 0; loop.Paused && frame < 900; frame++) { await Frame(); Fail(loop); }
                if (loop.Paused) throw new Exception("The field remained paused after its menu reload.");
            }
            GD.Print($"DISC_TITLE request {request:x2} closed open={loop.DiscMenuOpen} request_word={menus.Request:x2} pending={menus.Pending} paused={loop.Paused} field={loop.FieldId}");
            await Capture($"after-{request:x2}");
            if (loop.DiscMenuOpen) throw new Exception($"Request {request:x2} did not close.");
        }
    }

    /// <summary>The save's words and the loaded campaign's, apart from the words the title's load writes (0x46, 4).</summary>
    private static bool Equal(string saved, string loaded)
    {
        var a = saved.Split(','); var b = loaded.Split(',');
        for (int i = 0; i < a.Length; i++) if (i != 0x46 / 2 && i != 2 && a[i] != b[i]) { GD.Print($"DISC_TITLE word {i * 2:x} saved {a[i]} loaded {b[i]}"); return false; }
        return true;
    }

    /// <summary>The startup scene starts field 490; confirm is tapped until its script raises the load screen.</summary>
    /// <summary>
    /// --map-save=SAVE:POSITION:MODE: a campaign earned by real play (SAVE, a route validator's campaign) enters the world map as
    /// a field's 56 does (its resume words: +0x231a the map, +0x231e POSITION, +0x231c the camera heading (-1: 0) + 0x800,
    /// +0x2320 MODE; then the map with that arrival). A JSON campaign carries no record image, so New Game's supplies the bytes
    /// no typed owner holds, as for every campaign New Game started. The player walks a little (down), presses the menu button
    /// (triangle): the map's menu path 800758c0 marks +0x1836 and the camera word, File / Save writes slot 1. Then the title
    /// again, Continue, slot 1: the record's resume words start the world map, and its arrival resumes at the saved place
    /// (800733d8: +0x1820/22/24), where the party stood when it saved.
    /// </summary>
    private async Task MapSave(TitleLoop loop, string argument, string saveRoot)
    {
        var parts = argument.Split(':'); string file = parts[0]; int position = int.Parse(parts[1]), mode = int.Parse(parts[2]);
        using (var saved = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file)))
            loop.Campaign = XenoWorld.ReadSave(saved.RootElement.TryGetProperty("world", out var inner) ? inner : saved.RootElement);
        var world = loop.Campaign;
        world.RecordCarried ??= XenoNewGame.StateImage(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1)).AsSpan(0, XenoMemoryCard.RecordSize).ToArray();
        var resume = world.Resume; resume.Field = TitleLoop.WorldMapField; resume.Position = position; resume.Camera = 0x800; resume.Entry = mode;
        GD.Print($"DISC_TITLE map_save campaign={file} progress={world.Variables.Read(0, false)} resume={resume.Field:x}/{resume.Position}/{resume.Camera:x}/{resume.Entry}");
        loop.ChangeField(resume.Field, resume.Position, new WorldMapArrival(resume.Camera, resume.Entry));
        ulong end = Time.GetTicksMsec() + 60000;
        while (Time.GetTicksMsec() < end && !(IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.Tasks != null && loop.WorldMapView.State?.WorldMap is { FadeFrames: 0, Enabled: true })) { await Frame(); Fail(loop); }
        var owner = loop.WorldMapView!.State!.WorldMap!;
        GD.Print($"DISC_TITLE map arrived at=({owner.X >> 12},{owner.Z >> 12}) source={owner.Arrival?.Source} gear={owner.Gear != null}");
        // A party in its Gears leaves them first (L2+R2, served by 800714c8 once the arrival fade is over), as a player does
        // to walk.
        for (int i = 0; i < 6 && owner.Gear != null; i++)
        {
            await Seconds(0.5);
            Input.ParseInputEvent(new InputEventAction { Action = "field_l2", Pressed = true }); Input.ParseInputEvent(new InputEventAction { Action = "field_r2", Pressed = true }); await Seconds(0.2);
            Input.ParseInputEvent(new InputEventAction { Action = "field_l2", Pressed = false }); Input.ParseInputEvent(new InputEventAction { Action = "field_r2", Pressed = false }); await Seconds(0.5);
        }
        if (owner.Gear != null) throw new Exception("L2+R2 did not leave the Gears.");
        Input.ParseInputEvent(new InputEventAction { Action = "ui_down", Pressed = true }); await Seconds(1.2);
        Input.ParseInputEvent(new InputEventAction { Action = "ui_down", Pressed = false }); await Seconds(0.5);
        int x = owner.X >> 12, z = owner.Z >> 12; var saved0 = (world.WorldMap.Saved[0], world.WorldMap.Saved[1], world.WorldMap.Saved[2]);
        GD.Print($"DISC_TITLE map walked at=({x},{z}) saved_place={saved0}");
        await Capture("map-before-save");
        for (int i = 0; i < 6 && !loop.MainMenu.IsOpen; i++) { await Tap("battle_medium"); for (int frame = 0; frame < 30 && !loop.MainMenu.IsOpen; frame++) await Frame(); Fail(loop); }
        if (!loop.MainMenu.IsOpen) throw new Exception("The menu button did not open the main menu on the map.");
        GD.Print($"DISC_TITLE map menu open resume_mark={world.WorldMap.Resume} camera_word={world.Resume.Camera:x}");
        if (world.WorldMap.Resume != 1) throw new Exception("The map's menu path did not mark +0x1836.");
        while (loop.MainMenu.State.Cursor != (int)MainMenuEntry.File) await Tap("ui_up");
        await Tap("ui_accept"); await Seconds(0.2);
        for (int i = 0; i < 6 && loop.MainMenu.FileScreen is { } screen && screen.Cursor != (int)FileOption.Save; i++) await Tap("ui_up");
        await Tap("ui_accept"); await Seconds(0.2); await Capture("map-file-save");
        await SaveOnFirstBlock(loop, "map-");
        GD.Print($"DISC_TITLE map save status=\"{loop.MainMenu.Status}\" occupied={loop.Occupied(0)}");
        if (!loop.Occupied(0)) throw new Exception("The save was not written: " + loop.MainMenu.Status);
        var card = System.IO.File.ReadAllBytes(System.IO.Path.Combine(ProjectSettings.GlobalizePath(saveRoot), XenoMemoryCard.FileName(0)[5..]));
        var record = card.AsSpan(XenoMemoryCard.HeaderSize);
        GD.Print($"DISC_TITLE map card file={XenoMemoryCard.FileName(0)} bytes={card.Length} sum_ok={XenoMemoryCard.Checksum(card.AsSpan(XenoMemoryCard.HeaderSize, XenoMemoryCard.DataSize)) == card[XenoMemoryCard.HeaderSize + 0x1eff]}");
        uint gold = world.Gold;
        while (loop.MainMenu.IsOpen) { await Tap("ui_cancel"); Fail(loop); }
        await Seconds(0.3);
        GD.Print($"DISC_TITLE map menu closed resume_mark={world.WorldMap.Resume}");
        if (world.WorldMap.Resume != 0) throw new Exception("The menu's return did not clear +0x1836.");
        await Title(loop);
        await Tap("ui_accept"); await Seconds(0.4); await Capture("map-continue-slots");
        await Tap("ui_accept");
        end = Time.GetTicksMsec() + 120000;
        while (Time.GetTicksMsec() < end && !(IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.Tasks != null && loop.WorldMapView.State?.WorldMap?.Arrival != null)) { if (loop.DiscLoadScreenOpen || IsInstanceValid(loop.DiscField)) await Tap("ui_accept"); else await Frame(); Fail(loop); }
        var after = loop.WorldMapView?.State?.WorldMap ?? throw new Exception($"Continue did not start the world map (field {loop.FieldId}).");
        var place = after.Arrival!.Value;
        GD.Print($"DISC_TITLE map continue field={loop.FieldId} source={place.Source} at=({place.X >> 12},{place.Z >> 12}) heading={place.Heading} saved=({saved0.Item1},{saved0.Item2},{saved0.Item3}) gold={loop.Campaign!.Gold}/{gold} resume_mark={loop.Campaign.WorldMap.Resume}");
        if (place.Source != WorldMapArrivalSource.SavedPlace || place.X >> 12 != saved0.Item1 || place.Z >> 12 != saved0.Item2) throw new Exception("Continue did not resume at the saved place.");
        if (loop.Campaign.Gold != gold) throw new Exception("The loaded campaign is not the saved one.");
        await Seconds(2); await Capture("map-continued");
    }

    /// <summary>
    /// File / Save after its option, as a player plays it: the block choice on the first block (Confirm), "This block is
    /// free. Save?" (Left to Yes, Confirm), "Finished" (Confirm). Each screen is the menu program's drawing (captured, its
    /// lines counted).
    /// </summary>
    private async Task SaveOnFirstBlock(TitleLoop loop, string prefix)
    {
        var menu = loop.MainMenu;
        if (menu.SaveChoice is not { } save) { await Tap("ui_accept"); await Seconds(0.3); return; }
        FileFrame(loop, "block_choice"); await Capture(prefix + "file-block");
        await Tap("ui_accept"); await Seconds(0.2);
        if (save.Stage != FileSaveStage.Question) throw new Exception("Confirm on a block did not ask.");
        FileFrame(loop, "question"); await Capture(prefix + "file-question");
        await Tap("ui_left"); await Seconds(0.1); if (!save.Yes) throw new Exception("Left did not move to Yes.");
        await Tap("ui_accept"); await Seconds(0.3);
        if (save.Stage != FileSaveStage.Finished) throw new Exception($"Yes did not write the card ({save.Stage}, \"{menu.Status}\").");
        FileFrame(loop, "finished"); await Capture(prefix + "file-finished");
        await Tap("ui_accept"); await Seconds(0.3);
        if (menu.SaveChoice != null) throw new Exception("Finished did not close.");
    }

    /// <summary>The File entry's drawn frame: its packets and the icons (POLY_FT4 at texture page 5) it shows.</summary>
    private static void FileFrame(TitleLoop loop, string when)
    {
        var frame = loop.MainMenu.DrawnFrame ?? throw new Exception("The File entry drew no frame.");
        var lines = frame.Drawn().SelectMany(static p => p.Lines()).ToArray();
        int icons = lines.Count(static l => l.StartsWith("2c 808080", StringComparison.Ordinal) && l.EndsWith("page=0005", StringComparison.Ordinal));
        int outlines = lines.Count(static l => l.StartsWith("48 00ff00", StringComparison.Ordinal) || l.StartsWith("48 0000ff", StringComparison.Ordinal)) / 2;
        int chosen = lines.Count(static l => l.StartsWith("48 0000ff", StringComparison.Ordinal)) / 2;
        int message = lines.Count(static l => l.StartsWith("2c 808080 (132,", StringComparison.Ordinal));
        GD.Print($"DISC_TITLE file_frame {when} lines={lines.Length} blocks={outlines} chosen={chosen} icons={icons} message_lines={message} drawn_by=menu_program");
    }

    /// <summary>The load screen's drawn frame (the menu program's packets) and its focused entry.</summary>
    private static void LoadScreenFrame(TitleLoop loop, string expected)
    {
        if (loop.FindChildren("*", "", true, false).OfType<TitleScreen>().FirstOrDefault() is not { } screen) throw new Exception("The load screen is not open.");
        string[] names = ["new_game", "continue", "sound", "settings"];
        var frame = screen.Menu.DrawnFrame ?? throw new Exception("The load screen drew no frame.");
        int lines = 0; foreach (var packet in frame.Drawn()) foreach (var _ in packet.Lines()) lines++;
        GD.Print($"DISC_TITLE load_screen_frame selected={names[screen.Menu.Selected]} lines={lines} drawn_by=menu_program");
        if (names[screen.Menu.Selected] != expected) throw new Exception($"The load screen's cursor is on {names[screen.Menu.Selected]}, expected {expected}.");
    }

    private double _movieSeconds = 20;
    private int _attract;

    private static string PreferencesHash()
    {
        string path = ProjectSettings.GlobalizePath(Wol.Engine.Display.DisplaySettings.Preferences);
        return System.IO.File.Exists(path) ? Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(path))) : "absent";
    }

    /// <summary>
    /// --attract=N: the title sits with no input until N attract showings have played to their end (the title script's
    /// count-down raises its fe 60; the port alternates Eldridge and Star of Tears, Eldridge first). Each showing's movie,
    /// last frame and length are printed and captured; the sequence must alternate.
    /// </summary>
    private async Task Attract(TitleLoop loop)
    {
        ulong end = Time.GetTicksMsec() + 60000;
        while (Time.GetTicksMsec() < end && !(loop.FieldId == TitleLoop.TitleField && IsInstanceValid(loop.DiscField) && loop.DiscField!.Interpreter != null)) { await Frame(); Fail(loop); }
        if (loop.FieldId != TitleLoop.TitleField) throw new Exception($"The title field did not start (field {loop.FieldId}).");
        await Seconds(2); await Capture("title-idle");
        ulong idleFrom = Time.GetTicksMsec();
        for (int showing = 1; showing <= _attract; showing++)
        {
            end = Time.GetTicksMsec() + 180000;
            while (Time.GetTicksMsec() < end && !(IsInstanceValid(loop.DiscField) && loop.DiscField!.Movies.Running)) { await Frame(); Fail(loop); }
            if (!(IsInstanceValid(loop.DiscField) && loop.DiscField!.Movies.Running)) throw new Exception($"No attract movie {showing} after {(Time.GetTicksMsec() - idleFrom) / 1000.0:0.0} s idle.");
            var field = loop.DiscField!; var movie = field.State.ScriptMovie;
            if (loop.AttractMovies.Count != showing) throw new Exception($"The movie that started is not attract showing {showing} (showings {loop.AttractMovies.Count}).");
            string name = loop.AttractMovies[showing - 1];
            ulong started = Time.GetTicksMsec();
            GD.Print($"DISC_TITLE attract showing={showing} movie={name} idle_seconds={(started - idleFrom) / 1000.0:0.0} request_file={movie.File + 2} last={movie.LastFrame} mode_flags={movie.Flags:x2}");
            bool early = false, late = false;
            end = started + 420000;
            while (Time.GetTicksMsec() < end && field.Movies.Running)
            {
                double seconds = (Time.GetTicksMsec() - started) / 1000.0;
                if (!early && seconds >= 8) { early = true; await Capture($"attract{showing}-{name}-8s"); GD.Print($"DISC_TITLE attract showing={showing} seconds=8 frame={movie.Frame}"); }
                if (!late && seconds >= 60) { late = true; await Capture($"attract{showing}-{name}-60s"); GD.Print($"DISC_TITLE attract showing={showing} seconds=60 frame={movie.Frame}"); }
                await Frame(); Fail(loop);
            }
            if (field.Movies.Running) throw new Exception($"Attract showing {showing} did not end.");
            if (field.Movies.Skipped) throw new Exception($"Attract showing {showing} was skipped without input.");
            idleFrom = Time.GetTicksMsec();
            GD.Print($"DISC_TITLE attract_end showing={showing} movie={name} last_frame={movie.Frame} seconds={(idleFrom - started) / 1000.0:0.0}");
            await Seconds(2); await Capture($"attract{showing}-back-to-title");
            if (loop.FieldId != TitleLoop.TitleField || !IsInstanceValid(loop.DiscField)) throw new Exception($"The title did not return after attract showing {showing} (field {loop.FieldId}).");
        }
        for (int i = 0; i < loop.AttractMovies.Count; i++)
            if (loop.AttractMovies[i] != (i % 2 == 0 ? "eldridge" : "star_of_tears")) throw new Exception("The attract showings do not alternate Eldridge and Star of Tears: " + string.Join(",", loop.AttractMovies));
        GD.Print("DISC_TITLE attract_sequence " + string.Join(",", loop.AttractMovies));
    }

    /// <summary>
    /// --boot: the launch as a player sees it, from process start: the startup scene (the game's main scene, which picks the
    /// disc path and starts the title loop) runs as the launch runs it; the boot movie plays to its end with no input
    /// (game mode 6); the title field starts and waits for confirm; the load screen opens on Continue; Up to New Game and
    /// confirm; the opening movie (the title script's fe 60) plays for --movie-seconds, then circle skips it as the
    /// player may (mode bit 0x80); field 4 starts. Each stage is captured. The launch must be Wol-branded (boot splash and
    /// window icon) and the first Wol frame must be on screen within <see cref="FirstWolFrameLimitMs"/> of the process's
    /// start; the time to the boot movie's first frame is reported with it.
    /// </summary>
    private async Task Boot(TitleLoop loop)
    {
        // The first frame is the Wol splash: Godot's boot splash is the WoL emblem over "Wol engine" (no Godot logo), and
        // the window icon is the emblem.
        string splash = ProjectSettings.GetSetting("application/boot_splash/image").AsString(), icon = ProjectSettings.GetSetting("application/config/icon").AsString();
        if (!ProjectSettings.GetSetting("application/boot_splash/show_image").AsBool() || splash != "res://assets/branding/wol_splash.png" || icon != "res://assets/branding/wol_icon.png")
            throw new Exception($"The launch is not Wol-branded: boot splash '{splash}', icon '{icon}'.");
        foreach (string path in new[] { splash, icon })
            using (var image = Image.LoadFromFile(path)) if (image == null || image.IsEmpty()) throw new Exception("Cannot load the launch image " + path + ".");
        // The window title: Godot sets "<name> (DEBUG)" on a debug build (the editor binary) and "<name>" on a release
        // build (main/main.cpp, Main::start); the release check (packaging/check_export_linux.sh) expects debug_build=False.
        GD.Print($"DISC_TITLE window name=\"{ProjectSettings.GetSetting("application/config/name").AsString()}\" debug_build={OS.IsDebugBuild()} template={OS.HasFeature("template")}");
        var scenes = GetNode<Wol.Engine.SceneManager>("/root/SceneManager");
        // --launch-scene=PATH: the game's main scene when this validator was started as the main scene (an exported release
        // takes no scene argument, so its validation run names this scene in override.cfg; packaging/check_export_linux.sh).
        string launch = Array.Find(OS.GetCmdlineUserArgs(), a => a.StartsWith("--launch-scene=", StringComparison.Ordinal))?[15..] ?? ProjectSettings.GetSetting("application/run/main_scene").AsString();
        await scenes.ChangeScene(launch, 0);
        ulong end = Time.GetTicksMsec() + 30000;
        while (Time.GetTicksMsec() < end && loop.Boot == null && loop.FieldId < 0) { await Frame(); Fail(loop); }
        var program = loop.Boot ?? throw new Exception("The launch did not start the boot movie (game mode 6).");
        MovieView? View() => GetTree().Root.FindChildren("*", "", true, false).OfType<MovieView>().FirstOrDefault();
        int[] wanted = [30, 120, 200]; int next = 0, lastFrame = -1;
        end = Time.GetTicksMsec() + 60000;
        while (Time.GetTicksMsec() < end && loop.Boot == program)
        {
            Fail(loop);
            if (View() is { } view && view.ShownFrame >= 0)
            {
                if (lastFrame < 0)
                {
                    double movieMs = SinceLaunchMs();
                    GD.Print($"DISC_TITLE startup_timing first_wol_frame_by_ms={_firstScriptMs:0} boot_movie_first_frame_ms={movieMs:0} limit_ms={FirstWolFrameLimitMs:0}");
                    if (_firstScriptMs > FirstWolFrameLimitMs) throw new Exception($"The first Wol frame took {_firstScriptMs:0} ms from the process's start (limit {FirstWolFrameLimitMs:0} ms).");
                }
                lastFrame = view.ShownFrame;
                if (next < wanted.Length && lastFrame >= wanted[next]) { await Capture($"logo-frame{wanted[next]}"); GD.Print($"DISC_TITLE boot_movie file={program.MovieFile} frame={lastFrame}"); next++; }
            }
            await Frame();
        }
        if (loop.Boot == program) throw new Exception($"The boot movie did not end (frame {lastFrame}).");
        GD.Print($"DISC_TITLE boot_movie_end file={program.MovieFile} last_frame={lastFrame} skipped={program.Skipped} ended={program.Ended}");
        if (program.Skipped || lastFrame < XenoBootProgram.LastFrame - 1) throw new Exception($"The boot movie ended at frame {lastFrame}, before its last frame {XenoBootProgram.LastFrame}.");
        if (_attract > 0) await Attract(loop);
        // The title field and its load screen (the title script waits for confirm, then raises it).
        end = Time.GetTicksMsec() + 60000; bool captured = false;
        while (Time.GetTicksMsec() < end && !loop.DiscLoadScreenOpen)
        {
            Fail(loop);
            if (loop.FieldId == TitleLoop.TitleField && IsInstanceValid(loop.DiscField) && !captured) { await Seconds(2); await Capture("title"); captured = true; GD.Print($"DISC_TITLE title field={loop.FieldId}"); }
            if (captured) await Tap("ui_accept"); else await Frame();
        }
        if (!loop.DiscLoadScreenOpen) throw new Exception($"The title field did not raise the load screen (field {loop.FieldId}).");
        await Seconds(0.5); await Capture("load-screen"); LoadScreenFrame(loop, "continue");
        await Tap("ui_down"); await Tap("ui_down"); await Seconds(0.2); await Capture("settings-cursor"); LoadScreenFrame(loop, "settings");
        // Open and close Settings, then Sound, as a player would: closing a dialog must leave the load screen running.
        // Closing Settings saves the preferences; the player's own file is put back afterwards (a test changes nothing of theirs).
        string preferences = ProjectSettings.GlobalizePath(Wol.Engine.Display.DisplaySettings.Preferences);
        byte[]? kept = System.IO.File.Exists(preferences) ? System.IO.File.ReadAllBytes(preferences) : null;
        try
        {
        foreach (string row in new[] { "settings", "sound" })
        {
            if (row == "sound") await Tap("ui_up");
            await Tap("ui_accept"); await Seconds(0.5); await Capture(row + "-dialog");
            var title = FindTitleScreen(GetTree().Root) ?? throw new Exception("No title screen.");
            AcceptDialog dialog = row == "settings" ? title.Settings : title.Sound;
            if (!dialog.Visible) throw new Exception($"The {row} dialog did not open.");
            // Closed with its OK button, as a mouse click does (the same Confirmed path the player takes).
            dialog.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed); await Seconds(1.0); Fail(loop);
            if (dialog.Visible) throw new Exception($"The {row} dialog did not close.");
            if (!loop.DiscLoadScreenOpen) throw new Exception($"Closing {row} left the load screen (field {loop.FieldId}).");
            GD.Print($"DISC_TITLE dialog_closed row={row} load_screen=open paused={loop.Paused}");
        }
        }
        finally { if (kept != null) System.IO.File.WriteAllBytes(preferences, kept); else if (System.IO.File.Exists(preferences)) System.IO.File.Delete(preferences); }
        await Tap("ui_up"); await Tap("ui_up"); await Seconds(0.2); await Capture("new-game-cursor"); LoadScreenFrame(loop, "new_game");
        int attractBefore = loop.AttractShowings;
        await Tap("ui_accept");
        // The opening movie: the title script's fe 60 after New Game.
        end = Time.GetTicksMsec() + 30000;
        while (Time.GetTicksMsec() < end && !(IsInstanceValid(loop.DiscField) && loop.DiscField!.Movies.Running)) { await Frame(); Fail(loop); }
        if (!(IsInstanceValid(loop.DiscField) && loop.DiscField!.Movies.Running)) throw new Exception($"No movie started after New Game (field {loop.FieldId}).");
        var field = loop.DiscField!; var movie = field.State.ScriptMovie;
        GD.Print($"DISC_TITLE opening_movie field={loop.FieldId} file={movie.File + 2} last={movie.LastFrame} mode_flags={movie.Flags:x2}");
        double[] marks = [3, _movieSeconds * 0.5, _movieSeconds]; int frameNow = -1;
        ulong started = Time.GetTicksMsec();
        foreach (double mark in marks)
        {
            while (Time.GetTicksMsec() < started + (ulong)(mark * 1000) && field.Movies.Running) { await Frame(); Fail(loop); }
            if (!field.Movies.Running) throw new Exception($"The opening movie ended after {(Time.GetTicksMsec() - started) / 1000.0:0.0} s, before the player skipped it.");
            frameNow = movie.Frame; await Capture($"opening-{mark:0}s"); GD.Print($"DISC_TITLE opening_movie seconds={mark:0.0} frame={frameNow}");
        }
        if (loop.AttractShowings != attractBefore) throw new Exception("New Game's Eldridge was taken as an attract showing.");
        GD.Print($"DISC_TITLE opening_movie movie=eldridge attract_showings={loop.AttractShowings} rotation_next={(loop.AttractShowings % 2 == 0 ? "eldridge" : "star_of_tears")}");
        if (frameNow < (int)(_movieSeconds * 15) - 30) throw new Exception($"The opening movie shows frame {frameNow} after {_movieSeconds} s (15 frames a second expected).");
        await Tap("ui_accept");
        await FieldStarts(loop, 4, 240);
        GD.Print($"DISC_TITLE new_game field={loop.FieldId} entry={loop.FieldEntry} after_opening_frame={frameNow}");
        await Seconds(3); await Capture("field4");
    }

    private async Task Title(TitleLoop loop)
    {
        loop.ReturnToTitle();
        ulong end = Time.GetTicksMsec() + 60000; bool captured = false;
        while (Time.GetTicksMsec() < end && !loop.DiscLoadScreenOpen)
        {
            Fail(loop);
            if (loop.FieldId == TitleLoop.TitleField && IsInstanceValid(loop.DiscField) && !captured) { await Seconds(2); await Capture("title"); captured = true; GD.Print($"DISC_TITLE title field={loop.FieldId}"); }
            if (captured) await Tap("ui_accept"); else await Seconds(0.2);
        }
        if (!loop.DiscLoadScreenOpen) throw new Exception($"The title field did not raise the load screen (field {loop.FieldId}).");
        var menus = loop.DiscField!.State.Menus;
        GD.Print($"DISC_TITLE load_screen request={menus.Request:x2} module={FieldMenus.Module(menus.Request)} pending={menus.Pending}");
        await Seconds(0.5); await Capture("load-screen"); LoadScreenFrame(loop, "continue");
    }

    private async Task FieldStarts(TitleLoop loop, int field, double seconds)
    {
        ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000); int last = -1;
        while (Time.GetTicksMsec() < end && !(loop.FieldId == field && IsInstanceValid(loop.DiscField) && loop.DiscField!.Interpreter != null))
        {
            Fail(loop);
            if (loop.FieldId != last) { last = loop.FieldId; GD.Print($"DISC_TITLE field_now={last}"); }
            await Tap("ui_accept");
        }
        if (loop.FieldId != field) throw new Exception($"Field {field} did not start (field {loop.FieldId}).");
    }

    private static TitleScreen? FindTitleScreen(Node node)
    {
        if (node is TitleScreen title) return title;
        foreach (var child in node.GetChildren()) if (FindTitleScreen(child) is { } found) return found;
        return null;
    }
    private static void Fail(TitleLoop loop) { if (loop.Failure != "") throw new Exception(loop.Failure.Split('\n')[0]); }
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Seconds(double seconds) { ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000); while (Time.GetTicksMsec() < end) await Frame(); }
    private async Task Tap(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await Seconds(0.1);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await Seconds(0.1);
    }
    private async Task Capture(string name)
    {
        await Frame(); await Frame();
        var image = GetViewport().GetTexture().GetImage();
        string path = $"{_prefix}-{_captures++}-{name}.png";
        if (image != null && !image.IsEmpty()) image.SavePng(path);
        GD.Print($"DISC_TITLE capture {path}");
    }
}
