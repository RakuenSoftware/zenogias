using Godot;
using System;
using Wol.Engine;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Owned-disc mountain field initialization and the original bird-seed event.</summary>
public partial class ValidateMountain : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); loop.BackgroundEvents = false;
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--assets-root=")) { assets.RootPath = arg[14..].TrimEnd('/') + "/"; assets.ReloadAssets(); }
            if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            var program = Json.ParseString(FileAccess.GetFileAsString(assets.ResolvedAssets["field.17.events.7"].AsString())).AsGodotDictionary();
            var stats = program["world"].AsGodotDictionary()["character_stats"].AsGodotDictionary().Duplicate(true); stats["0"].AsGodotDictionary()["hp"] = 10;
            bool path = System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--path");
            loop.State = new() { ["world"] = new GDictionary { ["vars"] = new GDictionary { ["0"] = System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--story") ? 9 : 7 }, ["party"] = new Godot.Collections.Array { 0 }, ["character_stats"] = stats } }; loop.ChangeField(path ? 15 : 17, 0);
            for (int tick = 0; tick < 900; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (tick > 180 && IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused && loop.FieldView!.Field.ControlEnabled) break;
            }
            if (!IsInstanceValid(loop.FieldView) || !loop.FieldView!.Field.ControlEnabled) throw new InvalidOperationException("Mountain did not grant player control.");
            var field = loop.FieldView!.Field; var world = loop.State["world"].AsGodotDictionary();
            if (world["initialized_count"].AsInt32() != world["entities"].AsGodotDictionary().Count) throw new InvalidOperationException("Mountain initialization left an actor unfinished.");
            if (path)
            {
                int modelEffects = 0; foreach (var actor in field.Actors) if (actor.Key.Contains(".fx.")) modelEffects++;
                if (modelEffects < 5) throw new InvalidOperationException("Mountain Path omitted its original modeled effects.");
                for (int tick = 0; tick < 240; tick++) { field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                if (!field.Actors[field.PlayerId].GetNode<AnimatedSprite3D>("Sprite").Visible) throw new InvalidOperationException("Mountain Path camera hides the controllable player.");
                GD.Print($"XENO_MOUNTAIN_PATH_PASS initialization=1 modeled_effects={modelEffects} player_visible=1");
            }
            else
            {
            if (!field.ActorInteractions.GetValueOrDefault("32", true)) throw new InvalidOperationException("The bird-seed basket cannot be selected.");
            var start = field.Actors[field.PlayerId].Position; foreach (var direction in new[] { Vector3.Left, Vector3.Forward, Vector3.Right, Vector3.Back }) { for (int tick = 0; tick < 6; tick++) field.MoveActor(direction, 1d / 30); if (field.Actors[field.PlayerId].Position.DistanceTo(start) > .1f) break; }
            if (field.Actors[field.PlayerId].Position.DistanceTo(start) <= .1f) throw new InvalidOperationException("Mountain player spawn cannot move.");
            loop.FieldInteractionRequested("32", false);
            for (int tick = 0; tick < 400; tick++)
            {
                field.AdvanceDialogue(); loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var request = loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()["32.2"].AsGodotDictionary();
                if (request["requested"].AsInt32() > 0 && request["completed"].AsInt32() == request["requested"].AsInt32()) break;
            }
            world = loop.State["world"].AsGodotDictionary(); int hp = world["character_stats"].AsGodotDictionary()["0"].AsGodotDictionary()["hp"].AsInt32();
            if (hp != 3) throw new InvalidOperationException($"Bird seed did not apply the original seven HP cost: {hp}.");
            if (System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--interiors")) foreach (var route in new[] { (Door:47, Room:18, Exit:13, Entry:1), (Door:48, Room:19, Exit:18, Entry:2), (Door:49, Room:19, Exit:19, Entry:3), (Door:51, Room:21, Exit:13, Entry:5) })
            {
                loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"] = 7; loop.ChangeField(17, 0);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                loop.FieldInteractionRequested(route.Door.ToString(), false);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (loop.FieldId != route.Room || !IsInstanceValid(loop.FieldView) || !loop.FieldView!.Field.ControlEnabled) throw new InvalidOperationException($"Citan interior door {route.Door} failed to enter {route.Room}: field {loop.FieldId}.");
                loop.FieldInteractionRequested(route.Exit.ToString(), false);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (loop.FieldId != 17 || loop.FieldEntry != route.Entry || !loop.FieldView!.Field.ControlEnabled) throw new InvalidOperationException($"Citan interior {route.Room} failed to return through entrance {route.Entry}.");
                GD.Print($"XENO_MOUNTAIN_INTERIOR_PASS field={route.Room} door={route.Door} return={route.Entry}");
            }
            if (System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--story")) foreach (var stage in new[] { (Exit:48, Field:19, Talk:13, Progress:10, ResultField:19), (Exit:18, Field:17, Talk:13, Progress:12, ResultField:17), (Exit:51, Field:21, Talk:15, Progress:15, ResultField:17) })
            {
                loop.FieldInteractionRequested(stage.Exit.ToString(), false);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (loop.FieldId != stage.Field) throw new InvalidOperationException($"Story approach expected field {stage.Field}, got {loop.FieldId}.");
                loop.FieldInteractionRequested(stage.Talk.ToString(), false);
                bool finished = false, sawMusicBoxProgress = false;
                for (int tick = 0; tick < 6000; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.State.Count > 0 && loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"].AsInt32() == 13) sawMusicBoxProgress = true;
                    if (loop.FieldId == stage.ResultField && IsInstanceValid(loop.FieldView) && !loop.Paused && loop.FieldView!.Field.ControlEnabled && loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"].AsInt32() == stage.Progress) { finished = true; break; }
                }
                if (!finished) throw new InvalidOperationException($"Story scene in {stage.Field} did not reach progress {stage.Progress}: field={loop.FieldId} progress={loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"]}.");
                if (stage.Field == 21 && !sawMusicBoxProgress) throw new InvalidOperationException("The music-box scene skipped its original story transition.");
                GD.Print($"XENO_MOUNTAIN_STORY_PASS field={stage.Field} progress={stage.Progress} result={stage.ResultField}");
            }
            }
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--capture=") && DisplayServer.GetName() != "headless")
            { for (int tick = 0; tick < 30; tick++) { loop.FieldView!.Field._PhysicsProcess(1d / 30); loop.FieldView.Field.AdvancePresentation(); } await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(arg[10..]); }
            if (!path) GD.Print("XENO_MOUNTAIN_FIELD17_PASS initialization=1 movement=1 source_bird_seed_event=1 hp=3"); loop.Paused = true;
            await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
