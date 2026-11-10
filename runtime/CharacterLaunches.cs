using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

public static class CharacterLaunches
{
    /// <summary>Launches imported with each compiled sprite bank, keyed by that bank's own animation table so a bank
    /// exchange (pilot and Gear drawings) selects the drawn bank's launches.</summary>
    private static readonly ConditionalWeakTable<Dictionary<string, CharacterSample[]>, Dictionary<string, CharacterLaunch>> Banks = new();

    public static void Import(CharacterAsset asset, GDictionary definition)
    {
        using var locomotion = definition.GetValueOrDefault("locomotion", new GDictionary()).AsGodotDictionary();
        if (!locomotion.TryGetValue("launches", out var authored)) return;
        var launches = new Dictionary<string, CharacterLaunch>();
        foreach (var entry in authored.AsGodotDictionary())
        {
            using var launch = entry.Value.AsGodotDictionary(); using var speeds = launch["speed_scale"].AsGodotArray();
            var scale = new float[speeds.Count]; for (int index = 0; index < scale.Length; index++) scale[index] = speeds[index].AsSingle();
            var parsed = new CharacterLaunch(launch["animation"].AsString(), launch["hz"].AsDouble(), launch["takeoff_ticks"].AsInt32(), launch["velocity_per_tick"].AsDouble(), launch["gravity_per_tick"].AsDouble(), scale);
            if (parsed.Animation != entry.Key.AsString() || scale.Length == 0 || parsed.TakeoffTicks < 0 || parsed.VelocityPerTick <= 0 || parsed.GravityPerTick <= 0 || !double.IsFinite(parsed.Hz) || parsed.Hz <= 0 || Array.Exists(scale, value => !float.IsFinite(value) || value <= 0))
                throw new ArgumentException("Invalid installed launch animation: " + entry.Key.AsString());
            launches.Add(parsed.Animation, parsed);
        }
        Banks.AddOrUpdate(asset.Definition.Animations, launches);
    }

    public static CharacterLaunch? Find(CharacterDefinition drawn, string animation) =>
        Banks.TryGetValue(drawn.Animations, out var launches) ? launches.GetValueOrDefault(animation) : null;
}
