using Godot;
using System;
using Wol.Engine;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno.Tests;

/// <summary>Isolates the authored eastern exit, original terrain and town return.</summary>
public partial class ValidateWorldmap : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); loop.BackgroundEvents = false;
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--installation=")) assets.RootPath = arg[15..]; assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.State = new() { ["world"] = Json.ParseString("""{"vars":{"0":7},"party":[0],"inventory":{"61":1},"gold":123}""") };
            var sourceProgram = Json.ParseString(FileAccess.GetFileAsString(assets.ResolvedAssets["field.1.events.7"].AsString())).AsGodotDictionary();
            var stats = sourceProgram["world"].AsGodotDictionary()["character_stats"].AsGodotDictionary().Duplicate(true); stats["0"].AsGodotDictionary()["hp"] = 7; stats["0"].AsGodotDictionary()["ep"] = 3;
            loop.State["world"].AsGodotDictionary()["character_stats"] = stats; loop.ChangeField(1, 8);
            for (int tick = 0; tick < 100; tick++) { if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.SetPhysicsProcess(false); loop._PhysicsProcess(1.0 / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (tick % 10 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            if (!IsInstanceValid(loop.FieldView) || loop.FieldId != 1) throw new InvalidOperationException("Village setup failed.");
            // Stage outside the eastern boundary. The source actor-50 flow owns the transition.
            var village = loop.FieldView!.Field; village.Actors["1"].Position = new(31, -.375f, 0);
            village.PresentCommand(Json.ParseString("""{"type":"camera.script","args":{"enabled":true}}""").AsGodotDictionary());
            village.PresentCommand(Json.ParseString("""{"type":"camera.snap","args":{"component":"eye","destination":{"x":0,"y":15,"z":14}}}""").AsGodotDictionary());
            village.PresentCommand(Json.ParseString("""{"type":"camera.snap","args":{"component":"target","destination":{"x":0,"y":0,"z":0}}}""").AsGodotDictionary()); village.AdvancePresentation();
            for (int tick = 0; tick < 500; tick++) { if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.SetPhysicsProcess(false); loop._PhysicsProcess(1.0 / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (loop.FieldId == 1024 && IsInstanceValid(loop.FieldView) && !loop.Paused) break; if (tick % 10 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            if (!IsInstanceValid(loop.FieldView) || loop.FieldId != 1024) throw new InvalidOperationException("Authored exit failed to enter world map."); var field = loop.FieldView!.Field; var world = loop.State["world"].AsGodotDictionary();
            if (!field.ControlEnabled || field.PlayerId != "1" || world["inventory"].AsGodotDictionary()["61"].AsInt32() != 1 || world["gold"].AsInt32() != 123) throw new InvalidOperationException("World map lost control or campaign state.");
            var start = field.Actors["1"].Position; for (int tick = 0; tick < 10; tick++) field.MoveActor(Vector3.Right, 1.0 / 30); if (field.Actors["1"].Position.X <= start.X + .5f) throw new InvalidOperationException("World map spawn cannot walk."); for (int tick = 0; tick < 10; tick++) field.MoveActor(Vector3.Left, 1.0 / 30);
            for (int tick = 0; tick < 55; tick++) { field.MoveActor(Vector3.Back, 1.0 / 30); loop._PhysicsProcess(1.0 / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (tick % 10 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            if (field.InputPrompt == null || !field.InputPrompt.Visible || field.InputPrompt.Text != "Lahan") throw new InvalidOperationException("Original town region has no entry prompt."); Input.ActionPress("ui_accept");
            for (int tick = 0; tick < 200; tick++) { loop._PhysicsProcess(1.0 / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (loop.FieldId == 1 && IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); if (!loop.Paused) break; } if (tick % 10 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            Input.ActionRelease("ui_accept"); world = loop.State["world"].AsGodotDictionary();
            if (loop.FieldId != 1 || loop.FieldEntry != 9 || !IsInstanceValid(loop.FieldView) || world["inventory"].AsGodotDictionary()["61"].AsInt32() != 1 || world["gold"].AsInt32() != 123) throw new InvalidOperationException("Town return lost its entry or state.");
            var returnedStats = WorldRules.At(world, new() { "character_stats", "0" }).AsGodotDictionary();
            if (returnedStats["hp"].AsInt32() != 7 || returnedStats["ep"].AsInt32() != 3) throw new InvalidOperationException("World map travel reset character HP/EP.");
            if (System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--mountain"))
            {
                loop.ChangeField(1024, 1);
                for (int tick = 0; tick < 180; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field._PhysicsProcess(1d / 30); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                field = loop.FieldView!.Field;
                // Walk around Lahan's authored terrain obstruction to the eastern approach.
                foreach (var waypoint in new[] { new Vector3(467, 0, -171), new Vector3(472, 0, -171), new Vector3(472, 0, -163) })
                for (int tick = 0; tick < 360; tick++)
                {
                    var direction = waypoint - field.Actors[field.PlayerId].Position; direction.Y = 0;
                    if (direction.Length() < .2f) break;
                    field.MoveActor(direction.Normalized(), 1d / 30); field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (field.InputPrompt == null || !field.InputPrompt.Visible || field.InputPrompt.Text != "Mountain Path") throw new InvalidOperationException("Walking did not reach the original Mountain Path exit region.");
                Input.ActionPress("ui_accept");
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); loop.FieldView.Field._PhysicsProcess(1d / 30); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.FieldId == 15 && IsInstanceValid(loop.FieldView) && !loop.Paused && loop.FieldView!.Field.ControlEnabled) break;
                }
                Input.ActionRelease("ui_accept");
                if (loop.FieldId != 15 || loop.FieldEntry != 2 || !IsInstanceValid(loop.FieldView)) throw new InvalidOperationException("The map did not use Mountain Path's original entrance.");
                field = loop.FieldView!.Field;
                for (int tick = 0; tick < 150; tick++)
                {
                    field.AdvanceDialogue(); if (field.ControlEnabled) field.MoveActor(Vector3.Forward, 1d / 30); field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.FieldId != 15) break;
                }
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); loop.FieldView.Field._PhysicsProcess(1d / 30); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.FieldId == 1 && IsInstanceValid(loop.FieldView) && !loop.Paused && loop.FieldView!.Field.ControlEnabled) break;
                }
                if (loop.FieldId != 1 || loop.FieldEntry != 8 || !IsInstanceValid(loop.FieldView)) throw new InvalidOperationException("Early Mountain Path descent did not take its original direct Lahan return.");
                var campaign = loop.State["world"].AsGodotDictionary();
                if (campaign["gold"].AsInt32() != 123 || campaign["inventory"].AsGodotDictionary()["61"].AsInt32() != 1) throw new InvalidOperationException("Mountain approach lost the campaign inventory.");
                GD.Print("XENO_WORLDMAP_MOUNTAIN_APPROACH_PASS walking=1 terrain_detour=1 original_mountain_entry=2 original_lahan_return=8");
            }
            GD.Print("XENO_CSHARP_WORLDMAP_PASS authored_exit=1 source_terrain=1 movement=1 town_return=9 campaign_state=1 health_persisted=1"); loop.Paused = true; await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
