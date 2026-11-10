using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private WorldMapEncounters? _worldMap;

    /// <summary>Gives the map scene its encounter owner before its flows are compiled.</summary>
    public void BindWorldMap(WorldMapEncounters encounters)
    {
        if (_worldMap != null) throw new InvalidOperationException("The scene already owns its world-map encounters.");
        _worldMap = encounters; Field.WorldMap = encounters;
        ReadOnlyInteger("world_map_encounter/formation", _ => encounters.Formation); ReadDependency("world_map_encounter/formation", "_event_clock");
        ReadOnlyInteger("world_map_encounter/source", _ => encounters.Source); ReadDependency("world_map_encounter/source", "_event_clock");
    }

    /// <summary>worldmap.step: one map frame of the encounter owner, after the party's own update.
    /// The scene's z axis is the negated map z; 64 map units are one scene unit.</summary>
    private Func<XenoWorld, XenoPresentation> BindWorldMapStep(JsonElement command)
    {
        foreach (var _ in command.GetProperty("args").EnumerateObject()) throw new ArgumentException("A world-map step takes no arguments.");
        if (command.TryGetProperty("args_from", out _) || command.TryGetProperty("await", out var awaited) && awaited.GetBoolean()) throw new ArgumentException("A world-map step is an immediate command.");
        var encounters = _worldMap ?? throw new ArgumentException("The scene has no installed world-map package."); var scene = _scene; var field = Field;
        var prepared = new XenoPresentation((XenoWorld world, in PresentationReceipt _) =>
        {
            if (!scene.Actors.TryGetValue(scene.PlayerId, out var player)) return Error.DoesNotExist;
            var position = player.Position;
            int x = (int)Math.Floor(position.X * 64.0 * 4096.0), z = (int)Math.Floor(-position.Z * 64.0 * 4096.0);
            encounters.Advance(world, x, z, field.Transition.Phase != FieldTransitionPhase.Idle || field.BattleHandoff.Active.HasValue);
            return Error.Ok;
        });
        return _ => prepared;
    }

    /// <summary>worldmap.returned: the map resumes after its battle (the 0x8000 arrival of 80070f64).</summary>
    private Func<XenoWorld, XenoPresentation> BindWorldMapReturned(JsonElement command)
    {
        foreach (var _ in command.GetProperty("args").EnumerateObject()) throw new ArgumentException("A world-map battle return takes no arguments.");
        var encounters = _worldMap ?? throw new ArgumentException("The scene has no installed world-map package.");
        var prepared = new XenoPresentation((XenoWorld _, in PresentationReceipt __) =>
        {
            if (encounters.Formation < 0) return Error.Unavailable;
            encounters.Enter(); return Error.Ok;
        });
        return _ => prepared;
    }
}
