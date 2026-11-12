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

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            int saveField = -1, talk = -1, menuField = -1; bool saveWord = false; string[] skips = []; string saveRoot = ""; var requests = new System.Collections.Generic.List<(int Request, int Parameter)>();
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                string Value() => arg[(arg.IndexOf('=') + 1)..];
                if (arg.StartsWith("--save=", StringComparison.Ordinal)) saveField = int.Parse(Value());
                else if (arg.StartsWith("--save-root=", StringComparison.Ordinal)) saveRoot = Value();
                else if (arg.StartsWith("--talk=", StringComparison.Ordinal)) talk = int.Parse(Value());
                else if (arg == "--save-word") saveWord = true;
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
            TitleLoop.ChooseStartupPath();
            GD.Print($"DISC_TITLE startup disc_path={TitleLoop.DiscFields} disc_root={TitleLoop.DiscRoot}");
            if (!TitleLoop.DiscFields) throw new Exception("The normal startup did not choose the disc path for the installed discs.");
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            // --assets-root=DIR: the content root the game would find (the copy install has no converted manifest).
            if (Array.Find(OS.GetCmdlineUserArgs(), a => a.StartsWith("--assets-root=", StringComparison.Ordinal)) is { } root) { assets.RootPath = root[14..].TrimEnd('/') + "/"; assets.ReloadAssets(); }
            if (assets.Failure != "") throw new Exception(assets.Failure);
            GD.Print($"DISC_TITLE content root={assets.RootPath} converted_manifest={FileAccess.FileExists(assets.RootPath + "manifest.json")} menu_pictures={string.Join(",", assets.MenuTextures.Keys)}");

            if (menuField >= 0)
            {
                await MenuScreens(loop, menuField, requests);
            }
            else if (saveField < 0)
            {
                await Title(loop);
                await Tap("ui_up"); await Seconds(0.2); await Capture("new-game-cursor"); await Tap("ui_accept");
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
                await Tap("ui_accept"); await Seconds(0.2);
                for (int i = 0; i < 6 && loop.MainMenu.FileScreen is { } file && file.Cursor != (int)FileOption.Save; i++) await Tap("ui_up");
                await Tap("ui_accept"); await Seconds(0.2); await Capture("file-save");
                await Tap("ui_accept"); await Seconds(0.3);
                GD.Print($"DISC_TITLE save status=\"{loop.MainMenu.Status}\" occupied={loop.Occupied(0)}");
                if (!loop.Occupied(0)) throw new Exception("The save was not written: " + loop.MainMenu.Status);
                await Capture("saved");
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
            switch (request)
            {
                case FieldMenus.PartyOrganization:
                {
                    var state = loop.PartyOrganization.State!;
                    GD.Print($"DISC_TITLE party status=\"{loop.PartyOrganization.Status}\" party={string.Join(",", state.Party.ToArray())}");
                    await Tap("ui_cancel");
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
        await Seconds(0.5); await Capture("load-screen");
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
