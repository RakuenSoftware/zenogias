using Godot;
using System;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// New Game on the disc path (TitleLoop.DiscFields): the title as installed, then the first field loaded from the
/// copied disc and run by the field interpreter at 30 Hz with real (simulated) input. Prints where it stands each
/// second and the first stop (an opcode not yet implemented names itself). Args: --disc-root=PATH --ticks=N.
/// --play plays like a player: confirm advances open dialogue, otherwise a d-pad direction is held (turning every
/// three seconds); a random encounter that leaves the field for the disc battle is reported and ends the run.
/// </summary>
public partial class ValidateDiscOpening : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            TitleLoop.DiscFields = true;
            int ticks = 1800;
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.ReturnToTitle(); bool selected = false;
            for (int tick = 0; tick < 400 && !selected; tick++)
            {
                if (GetTree().Paused) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue; }
                if (loop.Title?.Movie != null && GetTree().CurrentScene is MovieView movie && !movie.Leaving) movie.OnFinished();
                else if (loop.MenuVisible && GetTree().CurrentScene is TitleScreen title) { title.Menu.GetNode<Button>("NewGame").EmitSignal(BaseButton.SignalName.Pressed); selected = true; break; }
                if (tick % 16 < 2) Input.ActionPress("ui_accept"); else Input.ActionRelease("ui_accept");
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");
            if (!selected) throw new InvalidOperationException("New Game was not reached on the title.");
            GD.Print("DISC_OPENING new_game selected");
            int lastField = -1; int dialogues = 0, opened = -1, still = 0; string lastShown = "";
            string capture = ""; bool play = Array.Exists(OS.GetCmdlineUserArgs(), a => a == "--play");
            string[] directions = ["ui_up", "ui_right", "ui_down", "ui_left"]; string held = "";
            void Press(string action, bool pressed) { var input = new InputEventAction { Action = action, Pressed = pressed }; Input.ParseInputEvent(input); }
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
            for (int tick = 0; tick < ticks; tick++)
            {
                if (loop.Failure != "") { GD.Print("DISC_OPENING stop field=" + loop.FieldId + " executed=" + (IsInstanceValid(loop.DiscField) ? loop.DiscField!.Interpreter.Executed : 0) + " reason=" + loop.Failure.Split('\n')[0]); break; }
                if (loop.DiscBattle != null || loop.DiscBattleFormation >= 0 && !IsInstanceValid(loop.DiscField))
                {
                    GD.Print($"DISC_OPENING battle field={loop.FieldId} formation={loop.DiscBattleFormation} tick={tick} seed={loop.Campaign?.RandomSeed:x8}");
                    if (held != "") Press(held, false);
                    break;
                }
                if (play && IsInstanceValid(loop.DiscField))
                {
                    var playing = loop.DiscField!;
                    if (playing.Field.Dialogues.Count > 0) { if (held != "") { Press(held, false); held = ""; } Press("ui_accept", tick % 12 < 2); }
                    else
                    {
                        string direction = directions[tick / 90 % 4];
                        if (held != direction) { if (held != "") Press(held, false); Press(direction, true); held = direction; }
                    }
                    if (tick % 60 == 0 && playing.Host.Encounters.Period != 0) GD.Print($"DISC_OPENING encounters field={playing.FieldId} period={playing.Host.Encounters.Period} count={playing.Host.Encounters.Count} countdown={playing.Host.Encounters.Countdown} timers={string.Join(',', playing.Host.Encounters.Timers[..Math.Max(0, Math.Min(32, playing.Host.Encounters.Count))])} controlled={playing.State.ControlledEntity}");
                }
                if (IsInstanceValid(loop.DiscField))
                {
                    var view = loop.DiscField!;
                    if (view.FieldId != lastField) { lastField = view.FieldId; GD.Print($"DISC_OPENING field={view.FieldId} actors={view.Interpreter.Entities.Length} startup_executed={view.Interpreter.Executed} tick={tick}"); }
                    if (tick % 60 == 0) GD.Print($"DISC_OPENING tick={tick} field={view.FieldId} executed={view.Interpreter.Executed}");
                    // A dialogue window the scripts opened (8009c5a8 -> the window model -> the presenter): report it, and once its
                    // text has stood still for 30 ticks (typed out, waiting for the player), print what is shown and capture.
                    if (view.Field.Dialogues.Count > dialogues)
                    {
                        dialogues = view.Field.Dialogues.Count; opened = tick;
                        foreach (var (actor, dialogue) in view.Field.Dialogues) GD.Print($"DISC_OPENING dialogue tick={tick} field={view.FieldId} window={actor} box={dialogue.Panel.Position}/{dialogue.Panel.Size}");
                    }
                    if (opened >= 0)
                    {
                        string shown = string.Join(" | ", System.Linq.Enumerable.Select(view.Field.Dialogues, entry => entry.Value.Label.Text.Replace("\n", " / ")));
                        if (shown != lastShown) { lastShown = shown; still = 0; } else still++;
                        if (still == 30 && shown.Trim().Length > 0)
                        {
                            GD.Print($"DISC_OPENING dialogue_text tick={tick} text=\"{shown}\"");
                            if (capture != "") { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); using var image = GetViewport().GetTexture().GetImage(); image.SavePng(capture); GD.Print("DISC_OPENING capture " + capture); capture = ""; }
                        }
                    }
                }
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("DISC_OPENING error " + error); }
        GetTree().Quit(code);
    }
}
