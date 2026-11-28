// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Disc;

/// <summary>Drawing layers of the engine's layered drawing: the pieces of some subgroups, tinted and depth-placed.</summary>
public sealed record SpriteDrawingLayer(int SubgroupMask, bool Secondary, double[] DepthAnchor, double DepthBias);

/// <summary>Animations drawn as layers: retail's field sprite pass (80076118) draws special animations 0x20/0x21 twice.</summary>
public sealed record SpriteLayering(IReadOnlyList<int> Animations, IReadOnlyList<SpriteDrawingLayer> Layers, bool Latent = false)
{
    /// <summary>
    /// Field sprite pass 80076118: while the current animation (+e8) is 0x20 or 0x21, part mask 0xef draws subgroup 4 alone in
    /// colour 1 sixteen ordering-table entries nearer; then 0xf7 draws subgroup 3 alone in colour 2 at the entry of the point
    /// (0, 0x12c, 0) of the model matrix (3/4 scale, 80075efc).
    /// </summary>
    public static readonly SpriteLayering FieldSpecial = new([0x20, 0x21], [new(1 << 4, false, [0, 0, 0], 4.0), new(1 << 3, true, [0, -300 * 3 / 4.0 / 64, 0], -0.5)]);
}

/// <summary>Presentation of a drawing bank in the engine's CharacterAsset: which axis the views turn about and the mirror basis.</summary>
public sealed record SpritePresentation(string ViewAxis = "camera", bool MirrorPositive = false, SpriteLayering? Layering = null);

/// <summary>
/// Builds the engine's character definition (the dictionary <c>Wol.Engine.World.CharacterAsset.Load</c> reads) from a decoded
/// bank: frames, view clips, loops, completion, motion, cues, physics and locomotion. Godot-free; the runtime converts the
/// tree to Godot containers and the frame pictures to textures.
/// </summary>
public static class SpriteCharacterDefinition
{
    public sealed record Result(Dictionary<string, object?> Definition, SortedDictionary<int, SpriteFrame> Frames, Dictionary<int, RgbaImage[]> Layers, List<SpriteModelChild> Children);

    public static Result Build(SpriteBank bank, SpriteHost host, IEnumerable<int>? animationIds = null, SpriteSheet? sheet = null, int variant = 0, SpritePresentation? presentation = null)
    {
        presentation ??= new();
        var decoder = new SpriteAnimations(bank, host);
        int steps = 60 / decoder.MotionHz;
        var animations = new Dictionary<string, object?>(); var loops = new Dictionary<string, object?>(); var loopStarts = new Dictionary<string, object?>();
        var motions = new Dictionary<string, object?>(); var events = new Dictionary<string, object?>(); var completion = new Dictionary<string, object?>();
        var physics = new Dictionary<string, object?>(); var locomotion = new Dictionary<string, object?>(); var instant = new List<object?>();
        var frames = new SortedDictionary<int, SpriteFrame>(); var children = new List<SpriteModelChild>();
        var launches = new Dictionary<string, object?>(); int? walkSpeed = null;
        var used = new SortedSet<int>();
        foreach (int id in animationIds ?? Enumerable.Range(0, bank.AnimationCount))
        {
            string name = id switch { 0 => "idle", 1 => "walk", _ => $"animation.{id}" };
            foreach (var clip in decoder.Decode(id, children))
            {
                int direction = clip.Direction;
                physics[$"animation.{id}"] = new Dictionary<string, object?> { ["hz"] = decoder.MotionHz, ["gravity_per_tick"] = clip.GravityPerTick };
                var samples = new List<object?>();
                foreach (var sample in clip.Samples)
                {
                    var item = clip.Instant ? new Dictionary<string, object?> { ["frame"] = 0, ["ticks"] = 1 } : new Dictionary<string, object?> { ["frame"] = sample.Frame, ["ticks"] = sample.Ticks, ["flip_x"] = sample.FlipX, ["flip_y"] = sample.FlipY };
                    if (sample.Scale != null) item["scale"] = sample.Scale.Value;
                    samples.Add(item);
                    used.Add(sample.Frame);
                }
                var markers = new List<object?>();
                foreach (var cue in clip.Cues) markers.AddRange(Markers(cue));
                foreach (string key in new[] { $"{name}.{direction}", $"animation.{id}.{direction}" })
                {
                    animations[key] = samples; loops[key] = clip.End == SpriteEnd.Loop;
                    completion[key] = clip.End == SpriteEnd.Hold ? "hold" : "release";
                    if (clip.LoopFrom >= 0) loopStarts[key] = clip.LoopFrom;
                    if (clip.Motion.Any(value => value != 0)) motions[key] = clip.Motion.Select(value => (object?)(double)value).ToList();
                    if (markers.Count > 0) events[key] = markers;
                    if (clip.Instant) instant.Add(key);
                }
                // The field jump (fe jump commands) plays animation 3; its first upward launch sets the jump profile.
                if (direction == 0 && clip.Launch is { } launch)
                {
                    if (id == 3) locomotion["jump"] = new Dictionary<string, object?> { ["animation"] = "animation.3", ["hz"] = decoder.MotionHz, ["takeoff_ticks"] = launch.Tick / (double)steps, ["velocity_per_tick"] = launch.VelocityPerTick, ["gravity_per_tick"] = launch.GravityPerTick };
                    else if (launch.Tick % steps == 0)
                    {
                        var speeds = new List<int>(); for (int tick = 0; tick < clip.Speeds.Length; tick += steps) speeds.Add(clip.Speeds[tick]);
                        launches[$"animation.{id}"] = (launch, speeds);
                    }
                }
                if (direction == 0 && id == 1) walkSpeed = clip.Speeds.Length > 0 ? clip.Speeds[0] : null;
            }
        }
        // The sampled frames compose independently (each reads the bank and the sheet's VRAM): on the worker pool.
        int[] numbers = used.ToArray(); var composed = new SpriteFrame[numbers.Length];
        Compose(numbers.Length, index => composed[index] = bank.Frame(numbers[index], sheet, variant));
        for (int index = 0; index < numbers.Length; index++) frames[numbers[index]] = composed[index];
        if (launches.Count > 0 && walkSpeed > 0)
        {
            // Launch speeds are relative to the walk animation's own speed; the last listed speed holds until landing (87).
            var result = new Dictionary<string, object?>();
            foreach (var (key, value) in launches)
            {
                var (launch, speeds) = ((SpriteLaunch, List<int>))value!;
                while (speeds.Count > 1 && speeds[^1] == speeds[^2]) speeds.RemoveAt(speeds.Count - 1);
                result[key] = new Dictionary<string, object?>
                {
                    ["animation"] = key, ["hz"] = decoder.MotionHz, ["takeoff_ticks"] = launch.Tick / steps, ["velocity_per_tick"] = launch.VelocityPerTick, ["gravity_per_tick"] = launch.GravityPerTick,
                    ["speed"] = speeds.Select(item => (object?)item).ToList(), ["speed_scale"] = speeds.Select(item => (object?)(item / (double)walkSpeed.Value)).ToList(),
                };
            }
            locomotion["launches"] = result;
        }
        var layers = new Dictionary<int, RgbaImage[]>(); var definition = new Dictionary<string, object?>();
        if (presentation.Layering is { } layering)
        {
            var layered = new SortedSet<string>(StringComparer.Ordinal);
            foreach (int id in layering.Animations)
            {
                if (!animations.ContainsKey($"animation.{id}.0")) continue;
                string stem = id switch { 0 => "idle", 1 => "walk", _ => $"animation.{id}" };
                foreach (string key in animations.Keys) if (key.StartsWith($"animation.{id}.", StringComparison.Ordinal) || key.StartsWith(stem + ".", StringComparison.Ordinal)) layered.Add(key);
            }
            foreach (int number in layered.SelectMany(key => ((List<object?>)animations[key]!).Select(item => (int)((Dictionary<string, object?>)item!)["frame"]!)).Distinct())
                layers[number] = layering.Layers.Select(layer => number == 0 ? new RgbaImage(1, 1) : frames[number].Layer(layer.SubgroupMask)).ToArray();
            if (layered.Count > 0)
            {
                definition["drawing_layers"] = layering.Layers.Select(layer => (object?)new Dictionary<string, object?> { ["tint"] = layer.Secondary ? "secondary" : "primary", ["depth_anchor"] = layer.DepthAnchor.Select(value => (object?)value).ToList(), ["depth_bias"] = layer.DepthBias }).ToList();
                if (!layering.Latent) definition["layered_animations"] = layered.Select(item => (object?)item).ToList();
            }
        }
        var frameTable = new Dictionary<string, object?>();
        foreach (var (number, frame) in frames)
        {
            var item = new Dictionary<string, object?> { ["size"] = new List<object?> { frame.Image.Width, frame.Image.Height } };
            if (frame.Empty) item["offset"] = new List<object?> { 0, 0 };
            else
            {
                item["offset"] = new List<object?> { frame.Left + frame.Image.Width / 2.0, -frame.Top - frame.Image.Height / 2.0 };
                item["source_extent"] = frame.SourceExtent; item["source_height"] = frame.SourceHeight;
                item["anchors"] = frame.Subgroups.Select(group => (object?)new List<object?> { group.X / 64.0, -group.Y / 64.0 }).ToList();
                item["anchor_quantum"] = 1 / 64.0;
            }
            if (layers.ContainsKey(number)) item["layers"] = Enumerable.Range(0, layers[number].Length).Select(index => (object?)$"{number}.layer.{index}").ToList();
            frameTable[number.ToString()] = item;
        }
        if (presentation.ViewAxis != "camera") definition["view_axis"] = presentation.ViewAxis;
        definition["schema"] = 1; definition["frames"] = frameTable; definition["animations"] = animations; definition["loops"] = loops; definition["loop_starts"] = loopStarts;
        definition["motions"] = motions; definition["events"] = events; definition["completion"] = completion; definition["instant_animations"] = instant;
        definition["locomotion"] = locomotion; definition["physics"] = physics; definition["animation_hz"] = 60; definition["pixel_size"] = 1 / 32.0; definition["mirror_positive"] = presentation.MirrorPositive;
        return new(definition, frames, layers, children);
    }

    /// <summary>
    /// Single-frame clips for a drawing whose frames a program chooses at run time (the battle effect interpreter): every
    /// frame of <paramref name="bank"/> as "{prefix}.N" (and mirrored "{prefix}.N.m"), held, numbered in the frame table
    /// from <paramref name="numberOffset"/> + N so a second set (an attack bundle) can share one drawing.
    /// </summary>
    public static void AddFrameClips(Result result, SpriteBank bank, string prefix, int numberOffset, SpriteSheet? sheet = null, int variant = 0)
    {
        var animations = (Dictionary<string, object?>)result.Definition["animations"]!; var frameTable = (Dictionary<string, object?>)result.Definition["frames"]!;
        var loops = (Dictionary<string, object?>)result.Definition["loops"]!; var completion = (Dictionary<string, object?>)result.Definition["completion"]!;
        // The frames compose independently (each reads the bank and the sheet's VRAM, writes nothing): composed on the
        // worker pool, entered in order.
        var composed = new SpriteFrame[bank.FrameCount + 1];
        Compose(bank.FrameCount, index => composed[index + 1] = bank.Frame(index + 1, sheet, variant));
        for (int number = 1; number <= bank.FrameCount; number++)
        {
            var frame = composed[number]; int key = numberOffset + number;
            result.Frames[key] = frame;
            var item = new Dictionary<string, object?> { ["size"] = new List<object?> { frame.Image.Width, frame.Image.Height } };
            if (frame.Empty) item["offset"] = new List<object?> { 0, 0 };
            else { item["offset"] = new List<object?> { frame.Left + frame.Image.Width / 2.0, -frame.Top - frame.Image.Height / 2.0 }; item["source_extent"] = frame.SourceExtent; item["source_height"] = frame.SourceHeight; }
            frameTable[key.ToString()] = item;
            foreach (bool mirrored in new[] { false, true })
            {
                string name = $"{prefix}.{number}{(mirrored ? ".m" : "")}";
                for (int direction = 0; direction < SpriteAnimations.Views; direction++)
                {
                    animations[$"{name}.{direction}"] = new List<object?> { new Dictionary<string, object?> { ["frame"] = key, ["ticks"] = 1, ["flip_x"] = mirrored, ["flip_y"] = false } };
                    loops[$"{name}.{direction}"] = false; completion[$"{name}.{direction}"] = "hold";
                }
            }
        }
    }

    /// <summary>Runs <paramref name="count"/> independent frame compositions on the worker pool; a failure surfaces as the
    /// composition's own exception (the first), as it would from the sequential loop.</summary>
    private static void Compose(int count, Action<int> compose)
    {
        try { System.Threading.Tasks.Parallel.For(0, count, compose); }
        catch (AggregateException error) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.Flatten().InnerExceptions[0]).Throw(); }
    }

    private static IEnumerable<object?> Markers(SpriteCue cue)
    {
        Dictionary<string, object?> Command(string type, Dictionary<string, object?> args) => new() { ["tick"] = cue.Tick, ["type"] = "command", ["command"] = new Dictionary<string, object?> { ["type"] = type, ["args"] = args } };
        switch (cue.Kind)
        {
            case SpriteCueKind.Marker: yield return new Dictionary<string, object?> { ["tick"] = cue.Tick, ["type"] = "marker", ["name"] = cue.Value.ToString() }; break;
            case SpriteCueKind.Offset:
            {
                var args = new Dictionary<string, object?> { ["offset"] = new Dictionary<string, object?> { ["x"] = cue.X, ["y"] = cue.Y, ["z"] = cue.Z } };
                if (cue.Value == 1) args["mirror_x"] = true;
                yield return Command("actor.offset", args); break;
            }
            case SpriteCueKind.Tint: yield return Command("sprite.style", new() { ["red"] = cue.X, ["green"] = cue.Y, ["blue"] = cue.Z }); break;
            case SpriteCueKind.ResetFacing:
                yield return Command("sprite.style", new() { ["transform_mirror"] = false });
                yield return Command("actor.face", new() { ["radians"] = 0 }); break;
            case SpriteCueKind.Control: yield return new Dictionary<string, object?> { ["tick"] = cue.Tick, ["type"] = "marker", ["name"] = $"sprite.control.{cue.Value}" }; break;
            case SpriteCueKind.SpawnChild:
            {
                string child = $"{cue.Value:x4}";
                yield return Command("actor.visible", new() { ["child"] = child, ["visible"] = true });
                yield return Command("actor.transform_track", new() { ["child"] = child, ["track_ref"] = child });
                yield return Command("actor.protect", new() { ["child"] = child, ["protection_ref"] = child }); break;
            }
            case SpriteCueKind.ClearOwned: yield return Command("actor.clear_owned", new()); break;
            case SpriteCueKind.Upload: break; // Applied by the host when it binds the modeled children's textures.
        }
    }
}
