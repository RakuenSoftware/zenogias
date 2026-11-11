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
            int saveField = -1, talk = -1; string[] skips = []; string saveRoot = "";
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                string Value() => arg[(arg.IndexOf('=') + 1)..];
                if (arg.StartsWith("--save=", StringComparison.Ordinal)) saveField = int.Parse(Value());
                else if (arg.StartsWith("--save-root=", StringComparison.Ordinal)) saveRoot = Value();
                else if (arg.StartsWith("--talk=", StringComparison.Ordinal)) talk = int.Parse(Value());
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
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); if (assets.Failure != "") throw new Exception(assets.Failure);

            if (saveField < 0)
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
                else await Tap("battle_medium");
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
                uint gold = world.Gold, time = world.PlayTime; int field = world.Resume.Field, entry = world.Resume.Entry, saved54 = world.Variables.Read(0x54, false);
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
