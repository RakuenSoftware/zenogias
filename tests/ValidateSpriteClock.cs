using Godot;
using System;
using Wol.Engine.Events;
using Wol.Engine.World;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

public partial class ValidateSpriteClock : Node
{
    public override void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true;
            string path = ""; foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--program=")) path = arg[10..];
            var program = Json.ParseString(FileAccess.GetFileAsString(path)).AsGodotDictionary();
            var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
            if (field.LoadField(new() { ["schema"] = 1, ["presentation_hz"] = 60, ["models"] = new GArray(), ["walkmeshes"] = program.GetValueOrDefault("walkmeshes", new GArray()), ["objects"] = program["actors"] }, new()) != Error.Ok) throw new InvalidOperationException("Synthetic sprite scene failed to load.");
            using var pixels = Image.CreateEmpty(2, 2, false, Image.Format.Rgba8); pixels.Fill(Colors.White); using var texture = ImageTexture.CreateFromImage(pixels);
            var definition = Json.ParseString("""{"schema":1,"pixel_size":0.015625,"frames":{"0":{"size":[2,2],"offset":[0,0]}},"animations":{}}""").AsGodotDictionary();
            for (int direction = 0; direction < 5; direction++) definition["animations"].AsGodotDictionary()["idle." + direction] = Json.ParseString("""[{"frame":0,"ticks":1}]""");
            definition["loops"] = new GDictionary(); definition["events"] = new GDictionary();
            if (program.TryGetValue("drawing_clips", out var drawingClips))
                foreach (var bank in drawingClips.AsGodotDictionary().Values) foreach (var clip in bank.AsGodotDictionary())
                {
                    if (!clip.Key.AsString().StartsWith("fade.") && !clip.Key.AsString().StartsWith("drawing.")) continue;
                    for (int direction = 0; direction < 5; direction++)
                    {
                        using var drawing = (clip.Value.VariantType == Variant.Type.Array ? clip.Value.AsGodotArray()[direction].AsGodotDictionary() : clip.Value.AsGodotDictionary()).Duplicate();
                        string name = clip.Key.AsString() + "." + direction;
                        definition["events"].AsGodotDictionary()[name] = drawing["events"]; drawing.Remove("events");
                        definition["animations"].AsGodotDictionary()[name] = drawing.ContainsKey("sequence") ? drawing["sequence"] : new GArray { drawing }; definition["loops"].AsGodotDictionary()[name] = false;
                    }
                }
            foreach (string actor in field.Actors.Keys) if (field.SetCharacter(actor, definition, new() { ["0"] = texture }) != Error.Ok) throw new InvalidOperationException("Synthetic sprite binding failed.");
            if (program.ContainsKey("initial_mirror")) { var sprite = field.Actors["1000"].GetNode<AnimatedSprite3D>("Sprite"); field.ActorSpriteMirrors["1000"] = program["initial_mirror"].AsBool(); sprite.SetMeta("direction_mirror", program["initial_mirror"]); field.CharacterFrameChanged("1000"); }
            if (program.ContainsKey("initial_transform_mirror")) field.Actors["1000"].GetNode<AnimatedSprite3D>("Sprite").SetMeta("transform_mirror", program["initial_transform_mirror"]);
            var actions = Json.ParseString("""{"test.tick":{"effects":[{"op":"copy","path":["presentation","actor_tick"],"scope":"facts","value_path":["actor_tick"]}]}}""").AsGodotDictionary();
            var runtime = new WorldEventRuntime(program["catalog"].AsGodotArray(), actions, configuration: new() { ["transition_budget"] = 1024 });
            if (runtime.Errors.Count > 0) throw new InvalidOperationException(string.Join("; ", runtime.Errors));
            var state = runtime.InitialState(program["world"].AsGodotDictionary());
            var presented = new System.Collections.Generic.HashSet<string>(); var completions = new System.Collections.Generic.List<(string Id, GDictionary Facts)>();
            field.CommandCompleted += (id, facts) => completions.Add((id, facts));
            float orbit = field.OrbitHeading;
            field.PresentCommand(new() { ["type"] = "camera.orbit_by", ["args"] = new GDictionary { ["radians"] = .8, ["ticks"] = 8 } });
            int[] clocks = { 0, 1, 2, 3, 3, 3, 4, 5, 6 }, distance = { 0, 0, 1, 2, 2, 2, 3, 5, 7 };
            var samples = program.GetValueOrDefault("samples", new GArray()).AsGodotArray();
            for (int tick = 0; tick < (samples.Count > 0 ? samples.Count : clocks.Length); tick++)
            {
                if (tick > 0) field.AdvancePresentation();
                foreach (var completion in completions)
                {
                    var completed = runtime.CompleteCommand(state, completion.Id, completion.Facts); if (!completed["ok"].AsBool()) throw new InvalidOperationException(completed["error"].AsString()); state = completed["state"].AsGodotDictionary();
                }
                completions.Clear();
                var result = runtime.Dispatch(state, "test.tick", new() { ["actor_tick"] = field.ActorPresentationTick });
                if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString()); state = result["state"].AsGodotDictionary();
                for (int commandIndex = 0; commandIndex < 1024 && state["outbox"].AsGodotArray().Count > 0; commandIndex++)
                {
                    GDictionary command = new(); foreach (var pending in state["outbox"].AsGodotArray()) if (!presented.Contains(pending.AsGodotDictionary()["id"].AsString())) { command = pending.AsGodotDictionary(); break; }
                    if (command.Count == 0) break; presented.Add(command["id"].AsString());
                    var error = field.PresentCommand(command); if (error != Error.Ok) throw new InvalidOperationException(command["type"] + ": " + error);
                    if (command.GetValueOrDefault("await", false).AsBool()) continue;
                    result = runtime.CompleteCommand(state, command["id"].AsString());
                    if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString()); state = result["state"].AsGodotDictionary();
                }
                if (samples.Count > 0)
                {
                    var sample = samples[tick].AsGodotDictionary(); var expected = sample["color"].AsGodotArray();
                    var actual = field.Actors["1000"].GetNode<AnimatedSprite3D>("Sprite").GetMeta("tint", new GArray { 1, 1, 1, 1 }).AsGodotArray();
                    for (int component = 0; component < 4; component++) if (!Mathf.IsEqualApprox(actual[component].AsSingle(), expected[component].AsSingle())) throw new InvalidOperationException($"Sprite color diverged at tick{tick}, component{component}: {actual} expected {expected}.");
                    if (sample.ContainsKey("position"))
                    {
                        var position = sample["position"].AsGodotArray(); if (!field.Actors["1000"].Position.IsEqualApprox(new Vector3(position[0].AsSingle(), position[1].AsSingle(), position[2].AsSingle()))) throw new InvalidOperationException("Sprite offset diverged at tick" + tick);
                    }
                    if (sample.ContainsKey("heading") && Math.Abs(Mathf.AngleDifference(field.ActorHeadings.GetValueOrDefault("1000"), sample["heading"].AsSingle())) > .00001f) throw new InvalidOperationException("Sprite heading diverged at tick" + tick);
                    if (sample.ContainsKey("angle"))
                    {
                        var material = (ShaderMaterial)field.Actors["1000"].GetNode<AnimatedSprite3D>("Sprite").MaterialOverride;
                        if (Math.Abs(Mathf.AngleDifference(material.GetShaderParameter("angle").AsSingle(), sample["angle"].AsSingle())) > .00001f) throw new InvalidOperationException("Sprite rotation diverged at tick" + tick);
                    }
                    if (sample.ContainsKey("tilt"))
                    {
                        var material = (ShaderMaterial)field.Actors["1000"].GetNode<AnimatedSprite3D>("Sprite").MaterialOverride; var tilt = material.GetShaderParameter("tilt").AsVector2(); var expectedTilt = sample["tilt"].AsGodotArray();
                        for (int axis = 0; axis < 2; axis++) if (Math.Abs(Mathf.AngleDifference(tilt[axis], expectedTilt[axis].AsSingle())) > .00001f) throw new InvalidOperationException($"Sprite tilt diverged at tick{tick}: {tilt} expected {expectedTilt}.");
                    }
                    if (sample.ContainsKey("scale"))
                    {
                        var spriteScale = field.Actors["1000"].GetNode<AnimatedSprite3D>("Sprite").Scale; var expectedScale = sample["scale"].AsGodotArray();
                        for (int axis = 0; axis < 3; axis++) if (!Mathf.IsEqualApprox(spriteScale[axis], expectedScale[axis].AsSingle())) throw new InvalidOperationException("Sprite scale diverged at tick" + tick);
                    }
                    foreach (var assertion in sample.GetValueOrDefault("world", new GArray()).AsGodotArray())
                    {
                        var expectedValue = assertion.AsGodotDictionary(); var actualValue = WorldRules.At(state["world"].AsGodotDictionary(), expectedValue["path"].AsGodotArray());
                        bool equal = expectedValue["value"].VariantType == Variant.Type.String ? actualValue.VariantType == Variant.Type.String && actualValue.AsString() == expectedValue["value"].AsString() : expectedValue["value"].VariantType == Variant.Type.Bool ? actualValue.VariantType == Variant.Type.Bool && actualValue.AsBool() == expectedValue["value"].AsBool() : actualValue.VariantType is Variant.Type.Int or Variant.Type.Float && Mathf.IsEqualApprox(actualValue.AsDouble(), expectedValue["value"].AsDouble());
                        if (!equal) throw new InvalidOperationException($"Particle lifecycle diverged at tick{tick}: {expectedValue["path"]} = {actualValue}.");
                    }
                    if (field.ActorPresentationTick != sample.GetValueOrDefault("actor_tick", tick).AsInt32() || state["world"].AsGodotDictionary()["battle_effects"].AsGodotDictionary()["effect"].AsGodotDictionary()["completed"].AsInt32() != sample["completed"].AsInt32()) throw new InvalidOperationException("Runtime-valued sprite timing diverged at tick" + tick);
                }
                else if (state["outbox"].AsGodotArray().Count > 0 || field.ActorPresentationTick != clocks[tick] || !Mathf.IsEqualApprox(field.Actors["1000"].Position.X, distance[tick] / 512f)) throw new InvalidOperationException($"Sprite clock diverged at tick{tick}: clock={field.ActorPresentationTick}, position={field.Actors["1000"].Position}.");
            }
            var world = state["world"].AsGodotDictionary();
            if (program.ContainsKey("expected_random_seed") && world["random_seed"].AsInt64() != program["expected_random_seed"].AsInt64()) throw new InvalidOperationException("Original particle consumed a different RNG sequence.");
            if (world["battle_effects"].AsGodotDictionary()["effect"].AsGodotDictionary()["completed"].AsInt32() != 1 || world["presentation"].AsGodotDictionary()["effects_active"].AsInt32() != 0 || !Mathf.IsEqualApprox(field.OrbitHeading, orbit + .8f)) throw new InvalidOperationException("Sprite pause lost completion or camera timing.");
            field.Free(); GD.Print("XENO_SPRITE_CLOCK_PASS native_events=1 shared_actor_clock=1 concurrent_motion=1 camera_continues=1 exact_resume=1"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
