using Godot;
using System;
using System.Linq;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>
/// A battle on the disc path (TitleLoop.DiscFields): New Game's campaign from the kernel, then formation B of field F
/// started with StartDiscBattle and run at 60 Hz with real (simulated) input. Prints the arena, the combatants (party =
/// live roster records) and their drawings, captures the first frame where the party may act, presses the confirm button
/// and prints the first stop. Args: --disc-root=PATH --battle=F.B --capture=PNG --ticks=N.
/// </summary>
public partial class ValidateDiscBattle : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            TitleLoop.DiscFields = true;
            string battle = "15.0", capture = ""; int ticks = 600; bool escape = false;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--battle=", StringComparison.Ordinal)) battle = arg[9..];
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
                else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
                else if (arg == "--escape") escape = true;
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.Campaign = null;
            int fieldId = int.Parse(battle.Split('.')[0]), formation = int.Parse(battle.Split('.')[1]);
            if (escape)
            {
                // --escape: the battle's own field runs first (New Game campaign) and hands the battle over through the one
                // entry point with a resuming request, as a field's 71 or a random encounter does; the player escapes and
                // the field must come back.
                loop.ChangeField(fieldId, 0);
                for (int frame = 0; frame < 240 && !IsInstanceValid(loop.DiscField) && loop.Failure == ""; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                for (int frame = 0; frame < 30; frame++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                if (loop.Failure != "") GD.Print("DISC_BATTLE_VIEW field_stop reason=\"" + loop.Failure.Split('\n')[0] + "\"");
                if (!IsInstanceValid(loop.DiscField)) throw new InvalidOperationException("The field did not keep running before the battle.");
                GD.Print($"DISC_BATTLE_VIEW field={loop.DiscField!.FieldId} running executed={loop.DiscField.Interpreter.Executed}");
                loop.StartDiscBattle(new BattleHandoff(fieldId, formation, true, null, BattleEntryMode.Encounter));
            }
            else loop.StartDiscBattle(new BattleHandoff(fieldId, formation, false, null, BattleEntryMode.Scripted));
            for (int frame = 0; frame < 120 && !IsInstanceValid(loop.DiscBattle) && loop.Failure == ""; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
            if (loop.DiscBattle == null) throw new InvalidOperationException("The disc battle did not start.");
            var view = loop.DiscBattle ?? throw new InvalidOperationException("The disc battle did not start.");
            var state = view.Encounter.State; var world = loop.Campaign!;
            GD.Print($"DISC_BATTLE_VIEW battle={battle} arena_actors={view.Field.Actors.Count} sprites={view.Field.SpriteStates.Count} hz={DiscBattleView.BattleHz}");
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var actor = state[slot]; if (!actor.Filled) continue;
                bool live = slot < 3 && ReferenceEquals(actor.Character, world.Roster.Get(actor.Character.Id));
                var body = view.Field.Actors[actor.ActorId];
                GD.Print($"  slot={slot} {(slot < 3 ? $"character={actor.Character.Id} live_record={live}" : $"enemy_type={actor.EnemyType}")} hp={actor.Hp}/{actor.MaxHp} drawing={view.Field.SpriteStates.ContainsKey(actor.ActorId)} stance={view.Stances[slot]} at=({body.Position.X:0.##},{body.Position.Y:0.##},{body.Position.Z:0.##})");
            }
            int tick = 0, stage = 0; bool captured = false, pressed = false, returned = false;
            for (; tick < ticks && loop.Failure == ""; tick++)
            {
                if (!captured && view.Encounter.PlayerCanAct)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    if (capture != "")
                    {
                        GetViewport().GetTexture().GetImage().SavePng(capture);
                        // A second, close frame around the party (a fixed inspection camera, not the battle camera program).
                        var focus = view.Field.Actors[state[0].ActorId].Position;
                        view.Field.SnapCamera(Wol.Engine.World.CameraPart.Target, focus); view.Field.SnapCamera(Wol.Engine.World.CameraPart.Eye, focus + new Vector3(-6, 4, 6)); view.Field.Camera.LookAtFromPosition(focus + new Vector3(-6, 4, 6), focus);
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        GetViewport().GetTexture().GetImage().SavePng(capture.Replace(".png", "-close.png"));
                    }
                    GD.Print($"DISC_BATTLE_VIEW player_turn tick={tick} slot={state.Cycle.Slot} menu={state.Controls.Menu} target={state.SelectedTarget} captured={capture}");
                    captured = true;
                }
                // The player confirms the ring's command (circle) once the party may act: the first press and release. With
                // --escape the player first turns the ring left to the Escape page (menu 1 -> 3), then confirms.
                if (captured && !pressed)
                {
                    if (escape && state.Controls.Menu != 3) { if (stage++ % 2 == 0) Input.ActionPress("ui_left"); else Input.ActionRelease("ui_left"); }
                    else { Input.ActionPress("ui_accept"); pressed = true; }
                }
                else if (pressed) Input.ActionRelease("ui_accept");
                if (escape && pressed && IsInstanceValid(loop.DiscField) && loop.DiscBattle == null && loop.Failure == "")
                {
                    for (int frame = 0; frame < 10; frame++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                    GD.Print($"DISC_BATTLE_VIEW returned field={loop.DiscField!.FieldId} result_variable={loop.Campaign!.Variables.Read(Xeno.Combat.BattleEncounter.FieldResultVariable, false)} handoff_active={loop.DiscField.State.BattleHandoff.Active.HasValue} battle_cleared={loop.Campaign.Battle == null} failure=\"{loop.Failure}\"");
                    returned = true; break;
                }
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");
            GD.Print($"DISC_BATTLE_VIEW stop tick={tick} reason=\"{(loop.Failure == "" ? "tick budget" : loop.Failure.Split('\n')[0])}\"");
            code = captured && (!escape || returned) ? 0 : 1;
        }
        catch (Exception error) { GD.PrintErr("DISC_BATTLE_VIEW error " + error); }
        GetTree().Quit(code);
    }
}
