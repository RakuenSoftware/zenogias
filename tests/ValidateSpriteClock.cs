using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

public partial class ValidateSpriteClock : FieldView
{
    public override void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true;
            string path = ""; foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--program=")) path = arg[10..];
            var program = Json.ParseString(FileAccess.GetFileAsString(path)).AsGodotDictionary();
            var field = Field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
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
            if (program.ContainsKey("initial_mirror")) { var sprite = field.Actors["1000"].GetNode<AnimatedSprite3D>("Sprite"); field.ActorSpriteMirrors["1000"] = program["initial_mirror"].AsBool(); field.SpriteStates["1000"].DirectionMirror = program["initial_mirror"].AsBool(); field.CharacterFrameChanged("1000"); }
            if (program.ContainsKey("initial_transform_mirror")) field.SpriteStates["1000"].TransformMirror = program["initial_transform_mirror"].AsBool();
            using var metadata=JsonDocument.Parse(FileAccess.GetFileAsString(path));
            using var emptyDefinition=new GDictionary();Definition=new(emptyDefinition);
            var invocationNames=new System.Collections.Generic.List<string>();
            foreach(var entry in metadata.RootElement.GetProperty("world").GetProperty("battle_effects").EnumerateObject())
                if(entry.Value.TryGetProperty("requested",out _) || entry.Value.TryGetProperty("completed",out _) || entry.Value.TryGetProperty("running",out _))invocationNames.Add(entry.Name);
            LoadTypedEvents(metadata.RootElement,new XenoWorld { RandomSeed=metadata.RootElement.GetProperty("world").GetProperty("random_seed").GetUInt32() });
            var owner=ScriptEvents!;var registers=ScriptState!.Effects;
            int main=invocationNames.IndexOf("effect");if(main<0)throw new InvalidOperationException("Missing primary synthetic drawing invocation.");
            float orbit=field.OrbitHeading;field.SetCameraScalar(CameraPart.Orbit,orbit+.8f,8);
            int[] clocks = { 0, 1, 2, 3, 3, 3, 4, 5, 6 }, distance = { 0, 0, 1, 2, 2, 2, 3, 5, 7 };
            var samples = program.GetValueOrDefault("samples", new GArray()).AsGodotArray();
            for (int tick = 0; tick < (samples.Count > 0 ? samples.Count : clocks.Length); tick++)
            {
                // This fixture advances the drawing clock first, then samples its VM.
                // Campaign ordering is qualified separately through the actual host.
                if(tick==0)owner.Drain();else {field.AdvancePresentation();owner.AdvanceTick();}
                if (samples.Count > 0)
                {
                    var sample = samples[tick].AsGodotDictionary(); var expected = sample["color"].AsGodotArray();
                    var actual = (field.SpriteTints.GetValueOrDefault("1000")?.Value ?? Wol.Engine.World.SpriteColor.White).Drawing;
                    for (int component = 0; component < 4; component++) if (!Mathf.IsEqualApprox(actual[component], expected[component].AsSingle())) throw new InvalidOperationException($"Sprite color diverged at tick{tick}, component{component}: {actual} expected {expected}.");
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
                        var expectedValue=assertion.AsGodotDictionary();var assertionPath=expectedValue["path"].AsGodotArray();string root=assertionPath[0].AsString();
                        bool equal;
                        if(root=="presentation" && assertionPath[1].AsString()=="effects_active")equal=registers.Active==expectedValue["value"].AsInt64();
                        else if(root=="battle_effects" && assertionPath[1].AsString()=="_pool" && assertionPath[2].AsString()=="main" && assertionPath[3].AsString()=="owner")
                        {if(registers.Pools.Length!=1)throw new InvalidOperationException("Expected one original serial pool.");equal=registers.Pools[0].Owner==expectedValue["value"].AsString();}
                        else if(root=="battle_effects")
                        {
                            int slot=invocationNames.IndexOf(assertionPath[1].AsString());if(slot<0)throw new InvalidOperationException("Unknown native invocation assertion.");
                            long value=assertionPath[2].AsString() switch {"completed"=>registers.Invocations[slot].Completed,"color_bytes"=>registers.Invocations[slot].ColorBytes[int.Parse(assertionPath[3].AsString())],_=>throw new InvalidOperationException("Unbound native drawing assertion.")};
                            equal=value==expectedValue["value"].AsInt64();
                        }
                        else throw new InvalidOperationException("Unbound native drawing assertion root.");
                        if(!equal)throw new InvalidOperationException($"Particle lifecycle diverged at tick{tick}: {assertionPath}.");
                    }
                    if (field.ActorPresentationTick != sample.GetValueOrDefault("actor_tick", tick).AsInt32() || registers.Invocations[main].Completed != sample["completed"].AsInt32()) throw new InvalidOperationException("Runtime-valued sprite timing diverged at tick" + tick);
                }
                else if (field.ActorPresentationTick != clocks[tick] || !Mathf.IsEqualApprox(field.Actors["1000"].Position.X, distance[tick] / 512f)) throw new InvalidOperationException($"Sprite clock diverged at tick{tick}: clock={field.ActorPresentationTick}, position={field.Actors["1000"].Position}.");
            }
            if (program.ContainsKey("expected_random_seed") && owner.World.RandomSeed != program["expected_random_seed"].AsInt64()) throw new InvalidOperationException("Original particle consumed a different RNG sequence.");
            if (registers.Invocations[main].Completed != 1 || registers.Active != 0 || !Mathf.IsEqualApprox(field.OrbitHeading, orbit + .8f)) throw new InvalidOperationException($"Sprite pause lost completion or camera timing: completed={registers.Invocations[main].Completed} active={registers.Active} orbit={field.OrbitHeading} expected={orbit+.8f}.");
            RetireTypedEvents();field.Free(); GD.Print("XENO_SPRITE_CLOCK_PASS native_events=1 shared_actor_clock=1 concurrent_motion=1 camera_continues=1 exact_resume=1"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
