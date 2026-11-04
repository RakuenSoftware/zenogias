using Godot;
using System;
using System.IO;
using Wol.Engine.World;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno.Tests;

/// <summary>Check first-frame combatant grounding independently of battle turns.</summary>
public partial class ValidateBattleEntrance : Node
{
    public override void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true;
            string path = ""; foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--fixture=")) path = arg[10..];
            using var fixture = Json.ParseString(Godot.FileAccess.GetFileAsString(path)).AsGodotDictionary();
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string folder = Path.GetDirectoryName(path)!;
            foreach (var entry in fixture["assets"].AsGodotDictionary()) assets.ResolvedAssets[entry.Key] = Path.Combine(folder, entry.Value.AsGodotDictionary()["file"].AsString());
            using var content = assets.FieldContent("battle.15." + fixture["battle"].AsInt32()); using var document = content["document"].AsGodotDictionary();
            var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
            if (field.LoadField(document, content["textures"].AsGodotDictionary()) != Error.Ok) throw new InvalidOperationException("Arena failed to load.");
            field.PresentCommand(new() { ["type"] = "camera.script", ["args"] = new GDictionary { ["enabled"] = true } });
            foreach (string component in new[] { "eye", "target" })
            {
                using var point = document["camera"].AsGodotDictionary()[component].AsGodotArray();
                field.PresentCommand(new() { ["type"] = "camera.snap", ["args"] = new GDictionary { ["component"] = component, ["destination"] = new GDictionary { ["x"] = point[0], ["y"] = point[1], ["z"] = point[2] } } });
            }
            var expected = new System.Collections.Generic.Dictionary<string, Vector3>();
            foreach (var value in document["characters"].AsGodotArray())
            {
                using var entry = value.AsGodotDictionary(); string actor = entry["id"].AsInt32().ToString(); string asset;
                if (entry.ContainsKey("roster_slot"))
                {
                    int slot = entry["roster_slot"].AsInt32(); if (slot >= fixture["party"].AsGodotArray().Count) continue;
                    asset = entry["assets"].AsGodotDictionary()[fixture["party"].AsGodotArray()[slot].AsInt32().ToString()].AsString();
                }
                else asset = entry["asset"].AsString();
                using var sprite = assets.CharacterContent(asset);
                if (field.SetCharacter(actor, sprite["definition"].AsGodotDictionary(), sprite["images"].AsGodotDictionary()) != Error.Ok) throw new InvalidOperationException("Combatant failed to bind.");
                field.PresentCommand(new() { ["type"] = "actor.animation", ["args"] = new GDictionary { ["actor"] = actor, ["animation"] = 1 } });
                using var surface = field.SurfacePosition(field.Actors[actor].Position, -1, field.WalkmeshLayers[0].AsGodotDictionary());
                if (!surface["ok"].AsBool()) throw new InvalidOperationException("Formation has no terrain support: " + actor);
                expected[actor] = surface["position"].AsVector3();
            }
            using var program = Json.ParseString(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets["battle.15." + fixture["battle"].AsInt32() + ".cinematic"].AsString())).AsGodotDictionary();
            using var source = program["source"].AsGodotDictionary(); string entryId = source["entry_flow"].AsString();
            foreach (var symbol in source.GetValueOrDefault("symbols", new GDictionary()).AsGodotDictionary()) if (symbol.Value.AsString() == entryId) { entryId = symbol.Key.AsString(); break; }
            var catalog = new GArray();
            foreach (var value in program["catalog"].AsGodotArray()) if (value.AsGodotDictionary()["id"].AsString() == entryId) catalog.Add(value);
            if (catalog.Count != 1) throw new InvalidOperationException("Installed entry flow is missing.");
            var runtime = new WorldEventRuntime(catalog, new() { ["battle.enter"] = program["actions"].AsGodotDictionary()["battle.enter"] }, configuration: program["configuration"].AsGodotDictionary());
            if (runtime.Errors.Count != 0) throw new InvalidOperationException(string.Join("; ", runtime.Errors));
            using var world = program["world"].AsGodotDictionary().Duplicate(true); world["party"] = fixture["party"].AsGodotArray();
            using var initial = runtime.InitialState(world); using var result = runtime.Dispatch(initial, "battle.enter"); if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString());
            int commands = 0;
            foreach (var value in runtime.CurrentState!["outbox"].AsGodotArray()) { using var command = value.AsGodotDictionary(); if (field.PresentCommand(command) != Error.Ok) throw new InvalidOperationException("Entry command failed: " + command["type"]); commands++; }
            if (commands == 0) throw new InvalidOperationException("Entry action emitted no presentation commands.");
            foreach (var pair in expected) if (!field.Actors[pair.Key].Position.IsEqualApprox(pair.Value)) throw new InvalidOperationException("Native entry did not ground combatant " + pair.Key);
            field.AdvancePresentation();
            foreach (var pair in expected) if (!field.Actors[pair.Key].Position.IsEqualApprox(pair.Value)) throw new InvalidOperationException("First animation tick undid combatant grounding: " + pair.Key);
            GD.Print("XENO_BATTLE_ENTRANCE_GROUND_PASS source_terrain=1 first_frame=1 first_animation_tick=1"); field.Free(); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
