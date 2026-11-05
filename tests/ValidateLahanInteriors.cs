using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Original Lahan side-room events, stair transitions and allowance persistence.</summary>
public partial class ValidateLahanInteriors : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.BackgroundEvents = false;
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--assets-root=")) { assets.RootPath = arg[14..]; assets.ReloadAssets(); }
            if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            using var program = Json.ParseString(FileAccess.GetFileAsString(assets.ResolvedAssets["field.7.events"].AsString())).AsGodotDictionary();
            loop.State = new() { ["world"] = program["world"].AsGodotDictionary().Duplicate(true) };
            loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"] = 7;
            loop.State["world"].AsGodotDictionary()["gold"] = 0;
            loop.ChangeField(7);
            var scenes = GetNode<SceneManager>("/root/SceneManager");
            for (int tick = 0; tick < 900; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field._PhysicsProcess(1d / 30); }
                loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (tick > 120 && IsInstanceValid(loop.FieldView) && !loop.Paused && !scenes.IsTransitioning && loop.FieldView!.Field.ControlEnabled) break;
            }
            for (int conversation = 0; conversation < 3; conversation++)
            {
                if (conversation != 1 && DisplayServer.GetName() != "headless") foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--capture="))
                {
                    for (int frame = 0; frame < 30; frame++) { loop.FieldView!.Field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                    var field = loop.FieldView!.Field;
                    var player = field.Actors[field.PlayerId].GlobalPosition;
                    if (field.CameraScriptMode || field.CameraTarget.DistanceTo(player + new Vector3(0, .5f, 0)) > .001f || Math.Abs(field.Camera.UnprojectPosition(player).X - GetViewport().GetVisibleRect().Size.X / 2) > 1) throw new InvalidOperationException("Room camera is not following the playable Fei.");
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(arg[10..] + $"-{loop.FieldId}.png");
                }
                string actor = conversation == 0 ? "3" : "2", request = actor + ".2";
                int expectedRequest = loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()[request].AsGodotDictionary()["requested"].AsInt32() + 1;
                loop.FieldInteractionRequested(actor, false); bool completed = false;
                for (int tick = 0; tick < 2400; tick++)
                {
                    var field = loop.FieldView!.Field; field.AdvanceDialogue(); field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()[request].AsGodotDictionary()["completed"].AsInt32() == expectedRequest && field.ControlEnabled && field.Dialogues.Count == 0) { completed = true; break; }
                }
                if (!completed) throw new InvalidOperationException($"Original room conversation did not finish: {conversation}.");
                int gold = loop.State["world"].AsGodotDictionary()["gold"].AsInt32();
                if (gold != (conversation == 0 ? 0 : 120)) throw new InvalidOperationException($"Original room reward changed: conversation={conversation}, gold={gold}.");
                if (conversation != 0 && (loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["706"].AsInt32() & 128) == 0) throw new InvalidOperationException("Allowance did not set its original one-time flag.");
                var down = new[] { new Vector3(2.1f, 0, -2.3f), new Vector3(2.46875f, 0, -1.890625f) };
                var up = (Source: 8, Target: 7, Points: new[] { new Vector3(2.8f, 0, -.7f), new Vector3(2.1f, 0, -1.5f), new Vector3(1.46875f, 0, -2.09375f) });
                var routes = conversation == 0
                    ? new[] { (Source: 7, Target: 8, Points: new[] { new Vector3(-1.55f, 0, .15f), new Vector3(-.65f, 0, -1.2f), new Vector3(-.1f, 0, -2.2f), new Vector3(1.15f, 0, -2.65f), new Vector3(1.8f, 0, -2.6f), down[0], down[1] }) }
                    : conversation == 1 ? new[] { up, (Source: 7, Target: 8, Points: down) } : new[] { up };
                foreach (var route in routes)
                {
                    bool arrived = false; int waypoint = 0;
                    for (int tick = 0; tick < 1200; tick++)
                    {
                        if (IsInstanceValid(loop.FieldView))
                        {
                            var field = loop.FieldView!.Field; field.SetPhysicsProcess(false);
                            if (loop.FieldId == route.Source && field.ControlEnabled)
                            {
                                var direction = route.Points[waypoint] - field.Actors[field.PlayerId].Position; direction.Y = 0;
                                if (direction.Length() < .12f && waypoint + 1 < route.Points.Length) waypoint++;
                                field.MoveActor(direction.Normalized(), 1d / 30);
                            }
                            if (!loop.Paused) field._PhysicsProcess(1d / 30);
                        }
                        loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                        if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        if (loop.FieldId == route.Target && IsInstanceValid(loop.FieldView) && !loop.Paused && !scenes.IsTransitioning && loop.FieldView!.Field.ControlEnabled) { arrived = true; break; }
                    }
                    if (!arrived) throw new InvalidOperationException($"Walking through the original stairs failed: {route.Source}->{route.Target}, field={loop.FieldId}, position={loop.FieldView!.Field.Actors[loop.FieldView.Field.PlayerId].Position}.");
                }
            }
            foreach (var point in new[] { new Vector3(.5f, 0, -2.6f), new Vector3(.2f, 0, -1.6f), new Vector3(1.9f, 0, -.2f), new Vector3(2.75f, 0, .171875f) })
            {
                bool reached = false;
                for (int tick = 0; tick < 600; tick++)
                {
                    var field = loop.FieldView!.Field; var direction = point - field.Actors[field.PlayerId].Position; direction.Y = 0;
                    if (direction.Length() < .12f) { reached = true; break; }
                    field.MoveActor(direction.Normalized(), 1d / 30); field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (!reached) throw new InvalidOperationException($"Could not walk from the stairs to the RPS opponent: {point}, actual={loop.FieldView!.Field.Actors[loop.FieldView.Field.PlayerId].Position}.");
            }
            int originalBadges = loop.State["world"].AsGodotDictionary()["inventory"].AsGodotDictionary().GetValueOrDefault("76", 0).AsInt32();
            for (int round = 0; round < 10; round++)
            {
                int before = loop.State["world"].AsGodotDictionary()["gold"].AsInt32();
                int requested = loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()["3.2"].AsGodotDictionary()["requested"].AsInt32() + 1;
                bool windowSeen = false, completed = false, started = false, captured = false; var windows = new HashSet<ulong>();
                for (int tick = 0; tick < 600; tick++)
                {
                    var field = loop.FieldView!.Field; var direction = field.Actors["3"].Position - field.Actors[field.PlayerId].Position; direction.Y = 0;
                    field.MoveActor(direction.Normalized(), 1d / 30); field.RequestInteraction(); field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()["3.2"].AsGodotDictionary()["requested"].AsInt32() == requested) { started = true; break; }
                }
                if (!started) throw new InvalidOperationException($"Could not approach and select the RPS opponent: round={round}.");
                for (int tick = 0; tick < 6000; tick++)
                {
                    var field = loop.FieldView!.Field; bool timed = false;
                    if (field.Dialogues.TryGetValue("3", out var dialogue))
                    {
                        var page = dialogue["pages"].AsGodotArray()[dialogue["page"].AsInt32()].AsGodotDictionary(); timed = page.ContainsKey("confirm_window");
                        if (timed)
                        {
                            windowSeen = true; windows.Add(dialogue["panel"].AsGodotObject().GetInstanceId());
                            if (round == 0 && !captured && DisplayServer.GetName() != "headless" && ((Label)dialogue["label"].AsGodotObject()).VisibleCharacters >= ((Label)dialogue["label"].AsGodotObject()).Text.Length)
                                foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--capture="))
                                {
                                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                                    using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(arg[10..] + "-rps-choice.png"); captured = true;
                                }
                            if (round != 0)
                            {
                                int opponent = loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["1032"].AsInt32();
                                int answer = round == 3 && windows.Count == 1 ? opponent + 1 : (opponent + (round == 2 ? 1 : 2)) % 3 + 1;
                                // The original opponent counters a fourth repeat
                                // of one hand. Tie instead to reset that history.
                                if (round != 2 && loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()[(1036 + (answer - 1) * 2).ToString()].AsInt32() >= 3) answer = opponent + 1;
                                field.SelectDialogue(answer - field.DialogueChoices["3"]["selected"].AsInt32()); field.AdvanceDialogue();
                            }
                        }
                        else if (windowSeen && field.DialogueChoices.TryGetValue("3", out var choices) && choices["first"].AsInt32() == 3) field.SelectDialogue(4 - choices["selected"].AsInt32());
                    }
                    if (!timed) field.AdvanceDialogue();
                    field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.FieldId != 7) throw new InvalidOperationException($"RPS left its room: {loop.FieldId}.");
                    if (loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()["3.2"].AsGodotDictionary()["completed"].AsInt32() == requested && field.ControlEnabled && field.Dialogues.Count == 0) { completed = true; break; }
                }
                int expected = before + (round == 0 ? -15 : round == 1 ? 50 : round == 2 ? -50 : round < 8 ? 50 : 0), actual = loop.State["world"].AsGodotDictionary()["gold"].AsInt32();
                if (windowSeen != (round < 8) || !completed || actual != expected || (round == 3 && windows.Count < 2)) throw new InvalidOperationException($"Original RPS round failed: round={round}, timed_window={windowSeen}, completed={completed}, gold={actual}, expected={expected}.");
                if (round >= 8)
                {
                    var world = loop.State["world"].AsGodotDictionary(); int slots = 0;
                    foreach (var item in world["inventory_slots"].AsGodotDictionary()["0"].AsGodotArray()) if (item.AsInt32() == 76) slots++;
                    if (world["inventory"].AsGodotDictionary()["76"].AsInt32() != originalBadges + 1 || (world["vars"].AsGodotDictionary()["718"].AsInt32() & 32768) == 0 || slots != 1) throw new InvalidOperationException("RPS badge or its one-time flag/ordered slot was not preserved.");
                }
                GD.Print($"XENO_LAHAN_RPS_ROUND_PASS round={round} windows={windows.Count} gold_delta={actual-before} normal_interaction=1");
            }
            GD.Print("XENO_LAHAN_RPS_PASS timeout_penalty=15 win=50 loss=50 draw=1 five_win_streak=1 badge=76 badge_once=1 source_choices=1 original_animation_bank=1");
            GD.Print("XENO_LAHAN_INTERIORS_PASS poor_rps_refused=1 original_stairs=1 allowance=120 repeat_reward_prevented=1 reentry=1 source_flag=1");
            loop.Paused = true; await scenes.RetireRenderedNode(loop.FieldView!); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
