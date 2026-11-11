using Godot;
using System;
using System.Linq;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>
/// A battle on the disc path (TitleLoop.DiscFields): New Game's campaign from the kernel, then formation B of field F
/// started with StartDiscBattle and run at 60 Hz with real (simulated) input. Prints the arena, the combatants (party =
/// live roster records) and their drawings, captures the first frame where the party may act, presses the confirm button
/// and prints the first stop. A formation with an event program runs it at the battle loop's calls: every engine routine
/// it calls is printed (DISC_BATTLE_EVENT), its dialogue windows are read and confirmed like a player (a press every 16
/// ticks while one is open) and the first one is captured (PNG with -dialogue). Args: --disc-root=PATH --battle=F.B
/// --capture=PNG --ticks=N.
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
            string battle = "15.0", capture = ""; int ticks = 600;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--battle=", StringComparison.Ordinal)) battle = arg[9..];
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
                else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.Campaign = null;
            loop.StartDiscBattle(int.Parse(battle.Split('.')[0]), int.Parse(battle.Split('.')[1]));
            for (int frame = 0; frame < 120 && !IsInstanceValid(loop.DiscBattle) && loop.Failure == ""; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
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
            int tick = 0; bool captured = false, pressed = false, dialogueCaptured = false; int reported = 0, eventFrames = 0;
            var host = view.Host;
            GD.Print($"DISC_BATTLE_EVENT battle={battle} program={(view.Encounter.EventProgram != null ? $"actors={view.Encounter.EventProgram.ActorCount}" : "none")}");
            for (; tick < ticks && loop.Failure == "" && !view.Closed; tick++)
            {
                for (; reported < host.Calls.Count; reported++) GD.Print($"DISC_BATTLE_EVENT tick={tick} {host.Calls[reported]}");
                if (view.Encounter.Event is { Calling: true }) eventFrames++;
                if (view.Field.Dialogues.TryGetValue(DiscBattleEventHost.DialogueChannel, out var window))
                {
                    if (window.Label.VisibleCharacters < 0 || window.Label.VisibleCharacters >= window.Label.GetTotalCharacterCount())
                    {
                        if (!dialogueCaptured && capture != "")
                        {
                            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                            GetViewport().GetTexture().GetImage().SavePng(capture.Replace(".png", "-dialogue.png"));
                        }
                        if (!dialogueCaptured) GD.Print($"DISC_BATTLE_EVENT dialogue tick={tick} text=\"{window.Label.Text.Replace("\n", " ")}\" box={window.Panel.Position}/{window.Panel.Size} captured={dialogueCaptured == false && capture != ""}");
                        dialogueCaptured = true;
                    }
                    // A player reading the window: confirm every 16 ticks.
                    if (tick % 16 == 0) Input.ActionPress("ui_accept"); else if (tick % 16 == 2) Input.ActionRelease("ui_accept");
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }
                if (!captured) Input.ActionRelease("ui_accept"); // a reader's confirm ends with its window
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
                // The player confirms the ring's command (circle) once the party may act: the first press and release.
                if (captured && !pressed) { Input.ActionPress("ui_accept"); pressed = true; }
                else if (pressed) Input.ActionRelease("ui_accept");
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");
            for (; reported < host.Calls.Count; reported++) GD.Print($"DISC_BATTLE_EVENT tick={tick} {host.Calls[reported]}");
            if (view.Encounter.Event is { } ev) GD.Print($"DISC_BATTLE_EVENT summary executed={ev.Executed} event_frames={eventFrames} calling={ev.Calling} halted={view.Encounter.State.Script!.Halted} camera_mode={view.Encounter.State.Script.CameraMode} closed={view.Closed} phase={view.Encounter.State.Phase}");
            GD.Print($"DISC_BATTLE_VIEW stop tick={tick} reason=\"{(loop.Failure == "" ? "tick budget" : loop.Failure.Split('\n')[0])}\"");
            code = captured ? 0 : 1;
        }
        catch (Exception error) { GD.PrintErr("DISC_BATTLE_VIEW error " + error); }
        GetTree().Quit(code);
    }
}
