using Godot;
using System;

namespace Xeno.Tests;

/// <summary>
/// A field random encounter on the disc path, as a field sandbox (not a route claim): New Game's campaign from the kernel,
/// field F loaded at entry 0 and run by its own scripts at 30 Hz; the player holds a d-pad direction (turning every three
/// seconds; confirm while a dialogue is open). The field's f7 arms its encounters and a7 steps them (80079288); the
/// chosen formation must reach the one disc battle entry (TitleLoop.StartDiscBattle) and the battle view must load with
/// the field retained beneath it. Args: --disc-root=PATH --field=F --ticks=N.
/// </summary>
public partial class ValidateDiscEncounter : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1; string held = "";
        void Press(string action, bool pressed) => Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = pressed });
        try
        {
            TitleLoop.DiscFields = true;
            int field = 67, ticks = 6000;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
                else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.Campaign = null; loop.ChangeField(field, 0);
            string[] directions = ["ui_up", "ui_right", "ui_down", "ui_left"]; int steps = 0;
            for (int tick = 0; tick < ticks; tick++)
            {
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                if (loop.DiscBattleRequest is { } request)
                {
                    if (held != "") { Press(held, false); held = ""; }
                    GD.Print($"DISC_ENCOUNTER request field={request.Field} formation={request.Formation} entry={request.Entry} resume={request.Resume} tick={tick} a7_steps={steps}");
                    for (int frame = 0; frame < 240 && !IsInstanceValid(loop.DiscBattle) && loop.Failure == ""; frame++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                    var view = loop.DiscBattle ?? throw new InvalidOperationException("The encounter's battle view did not load.");
                    GD.Print($"DISC_ENCOUNTER_PASS field={field} battle={view.FieldId}.{view.Formation} arena_actors={view.Field.Actors.Count} party={string.Join(',', loop.Campaign!.PartyIdentity(0), loop.Campaign.PartyIdentity(1))}");
                    code = 0; break;
                }
                if (IsInstanceValid(loop.DiscField))
                {
                    var playing = loop.DiscField!;
                    if (playing.Field.Dialogues.Count > 0) { if (held != "") { Press(held, false); held = ""; } Press("ui_accept", tick % 12 < 2); }
                    else
                    {
                        string direction = directions[tick / 90 % 4];
                        if (held != direction) { if (held != "") Press(held, false); Press(direction, true); held = direction; }
                    }
                    if (playing.State.PlayerControlTick) steps++;
                    var owner = playing.Host.Encounters;
                    if (tick % 120 == 0) GD.Print($"DISC_ENCOUNTER tick={tick} field={playing.FieldId} executed={playing.Interpreter.Executed} period={owner.Period} count={owner.Count} countdown={owner.Countdown} timers={string.Join(',', owner.Timers[..Math.Clamp(owner.Count, 0, 32)])} controlled={playing.State.ControlledEntity}");
                }
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (code != 0) GD.Print("DISC_ENCOUNTER no encounter within the ticks");
        }
        catch (Exception error) { GD.PrintErr("DISC_ENCOUNTER error " + error.Message); }
        if (held != "") Press(held, false);
        GetTree().Quit(code);
    }
}
