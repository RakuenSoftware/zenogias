using Godot;
using System;
using System.IO;
using Wol.Engine;
using Wol.Engine.Events;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Retain an owned Lahan scene across a synthetic native battle handoff.</summary>
public partial class ValidateBattleResume : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.BackgroundEvents = false; loop.Paused = true;
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string fixturePath = "", capture = "";
            foreach (string arg in OS.GetCmdlineUserArgs()) { if (arg.StartsWith("--assets-root=")) { assets.RootPath = arg[14..].TrimEnd('/') + "/"; assets.ReloadAssets(); } if (arg.StartsWith("--program=")) fixturePath = arg[10..]; if (arg.StartsWith("--capture=")) capture = arg[10..]; }
            if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            var fixture = Json.ParseString(Godot.FileAccess.GetFileAsString(fixturePath)).AsGodotDictionary();
            var initial = Json.ParseString(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets["field.1.events.8"].AsString())).AsGodotDictionary();
            var testFlow = fixture["flow"].AsGodotDictionary().Duplicate(true); testFlow["when"] = new GDictionary { ["path"] = new GArray { "test_battle_requested" }, ["value"] = true }; testFlow["on_end"] = Json.ParseString("""[{"op":"set","path":["test_battle_completed"],"value":true}]""");
            initial["catalog"].AsGodotArray().Add(testFlow); initial["world"].AsGodotDictionary()["test_battle_requested"] = false; initial["world"].AsGodotDictionary()["test_battle_completed"] = false; initial["world"].AsGodotDictionary()["battle_transition"] = new GDictionary { ["pending"] = false };
            initial["world"].AsGodotDictionary()["test_audio_completed"] = false;
            initial["world"].AsGodotDictionary()["test_reference_observed"] = false;
            initial["catalog"].AsGodotArray().Add(Json.ParseString("""{"id":"test.field.entity_watch","auto_start":true,"when":{"path":["character_stats","0","hp"],"value":31},"entry":"seen","nodes":{"seen":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["test_reference_observed"],"value":true}],"end":"complete"}]}}}"""));
            initial["catalog"].AsGodotArray().Add(Json.ParseString("""{"id":"test.field.audio","auto_start":true,"when":{"path":["test_battle_requested"],"value":true},"entry":"wait","on_end":[{"op":"set","path":["test_audio_completed"],"value":true}],"nodes":{"wait":{"transitions":[{"automatic":true,"commands":[{"type":"sound.wait","args":{"channels":[]},"await":true}],"to":"done"}]},"done":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","test.field.audio"]},"end":"complete"}]}}}"""));
            initial["actions"].AsGodotDictionary()["test.battle"] = Json.ParseString("""{"effects":[{"op":"set","path":["test_battle_requested"],"value":true}]}""");
            string folder = Path.GetDirectoryName(fixturePath)!, sourcePath = Path.Combine(folder, "resume-source.json"); System.IO.File.WriteAllText(sourcePath, Json.Stringify(initial)); assets.ResolvedAssets["field.1.events.8"] = sourcePath;
            loop.State = new() { ["world"] = initial["world"].AsGodotDictionary().Duplicate(true) }; loop.ChangeField(1, 0);
            for (int tick = 0; tick < 900; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                loop._PhysicsProcess(1d / 30); if (IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused) loop.FieldView!.Field._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (tick > 180 && IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused && loop.FieldView!.Field.ControlEnabled) break;
            }
            var original = loop.FieldView ?? throw new InvalidOperationException("Original Lahan scene did not load.");
            var runtime = loop.Runtime!;
            string arenaPath = Path.Combine(folder, "resume-arena.json"), battlePath = Path.Combine(folder, "resume-battle.json");
            System.IO.File.WriteAllText(arenaPath, """{"schema":1,"presentation_hz":60,"textures":{},"models":[],"objects":[],"walkmeshes":[],"camera":{"eye":[0,1,8],"target":[0,1,0]},"combatants":[]}""");
            System.IO.File.WriteAllText(battlePath, """{"presentation_hz":60,"world":{"vars":{},"gear_positions":{},"test_finish":false,"battle_slots":{"0":{"$ref":["character_stats","0"]}}},"actions":{"battle.enter":{"effects":[{"op":"set","path":["battle_slots","0","hp"],"value":31},{"op":"set","path":["gold"],"value":17},{"op":"set","path":["random_seed"],"value":123456},{"op":"set","path":["vars","20"],"value":11}]},"battle.tick":{},"test.finish":{"effects":[{"op":"set","path":["test_finish"],"value":true}]}},"catalog":[{"id":"test.battle.exit","auto_start":true,"when":{"path":["test_finish"],"value":true},"entry":"exit","nodes":{"exit":{"transitions":[{"automatic":true,"commands":[{"type":"battle.script_return","args":{},"await":true}],"end":"complete"}]}}}]}""");
            assets.ResolvedAssets["battle.1.2"] = arenaPath; assets.ResolvedAssets["battle.1.2.cinematic"] = battlePath;
            var position = original.Field.Actors[original.Field.PlayerId].Position; var eye = original.Field.CameraEye; int actorTick = original.Field.ActorPresentationTick;
            var result = runtime.Dispatch(loop.State, "test.battle"); if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString()); loop.State = result["state"].AsGodotDictionary(); loop.PresentCommands();
            var scenes = GetNode<SceneManager>("/root/SceneManager");
            for (int frame = 0; frame < 300 && (loop.FieldView == null || loop.FieldView == original || loop.Paused || scenes.IsTransitioning); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
            var battle = loop.FieldView; if (battle == null || battle == original || original.IsInsideTree()) throw new InvalidOperationException("Battle did not suspend the original field.");
            if (runtime.CurrentState!["world"].AsGodotDictionary().ContainsKey("actors") || runtime.CurrentState["world"].AsGodotDictionary().ContainsKey("party")) throw new InvalidOperationException("Suspended field retained a second entity registry or party roster.");
            loop.Audio.AdvancePresentation();
            if (loop.FieldCompletions.Count != 0) throw new InvalidOperationException("Suspended-field audio receipt leaked into the active battle runtime.");
            result = loop.Runtime!.Dispatch(loop.State, "test.finish"); if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString()); loop.State = result["state"].AsGodotDictionary(); loop.PresentCommands();
            for (int frame = 0; frame < 300 && (loop.FieldView != original || loop.Paused || scenes.IsTransitioning); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
            if (loop.FieldView != original || loop.Runtime != runtime || !original.IsInsideTree() || IsInstanceValid(battle) || loop.BattleRequest.Count != 0 || loop.SceneTickHz != 30) throw new InvalidOperationException("Returning battle lost field, native runtime or clock ownership.");
            if (!original.Field.Actors[original.Field.PlayerId].Position.IsEqualApprox(position) || !original.Field.CameraEye.IsEqualApprox(eye) || original.Field.ActorPresentationTick != actorTick) throw new InvalidOperationException("Suspended field advanced or changed its camera/actor state.");
            int queued = loop.FieldCompletions.Count; loop.FieldCommandCompleted("retired-battle-command", new()); if (loop.FieldCompletions.Count != queued) throw new InvalidOperationException("A retired scene receipt was routed to the resumed runtime.");
            for (int tick = 0; tick < 8; tick++) { loop._PhysicsProcess(1d / 30); original.Field._PhysicsProcess(1d / 30); }
            if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); var world = loop.State["world"].AsGodotDictionary();
            if (!world["test_reference_observed"].AsBool() || !world["test_audio_completed"].AsBool() || !world["test_battle_completed"].AsBool() || world["vars"].AsGodotDictionary()["20"].AsInt32() != 11 || WorldRules.At(world, new() { "character_stats", "0", "hp" }).AsInt32() != 31 || world["gold"].AsInt32() != 17 || world["battle_transition"].AsGodotDictionary()["pending"].AsBool()) throw new InvalidOperationException($"Battle results or native field continuation were lost: hp={WorldRules.At(world, new() { "character_stats", "0", "hp" })} gold={world["gold"]} seed={world["random_seed"]} vars20={world["vars"].AsGodotDictionary()["20"]}.");
            if (!original.Field.Camera.Current) throw new InvalidOperationException("Resuming the field did not restore its active camera.");
            if (capture != "" && DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); var pixels = image.GetData(); int visible = 0;
                for (int index = 0; index < pixels.Length; index += 4) if (pixels[index] > 10 || pixels[index + 1] > 10 || pixels[index + 2] > 10) visible++;
                if (visible < 1000) throw new InvalidOperationException("Resumed field produced an empty render."); image.SavePng(capture); GD.Print("XENO_BATTLE_RESUME_RENDER_PASS original_camera=1 retained_resources=1 visible_pixels=" + visible);
            }
            GD.Print("XENO_BATTLE_RESUME_PASS original_field_identity=1 native_invocation=1 clocks_frozen=1 camera_retained=1 campaign_results=1 audio_receipt_ownership=1 continuation=1 entity_ownership=1 live_entity_predicate=1");
            GetTree().CurrentScene = null; await scenes.RetireRenderedNode(original); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
