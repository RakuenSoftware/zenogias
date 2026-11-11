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
        ReadOnlyInteger("world_map_departure/finished", _ => encounters.DepartureFinished); ReadDependency("world_map_departure/finished", "_event_clock");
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
            // Arrival modes 2..5 hand the map to a scripted Yggdrasil (8008e474); the party rides it.
            if (encounters.Departure == null && encounters.DepartureFinished == 0 && field.WorldMapArrival is { } arrival && (arrival.Mode & 0x7fff) is >= 2 and <= 5)
            {
                var start = player.Position; encounters.BeginDeparture(world, arrival.Mode & 0x7fff, (int)Math.Floor(start.X * 64), (int)Math.Floor(-start.Z * 64));
            }
            // Arrival mode 1 aboard (290 actor 12 script 2 pc 0d1f..0d37 writes travel flags 0x4001 at progress 60): the map hands the
            // party the Yggdrasil under player control (task 7, 8008e76c state 3 for type 1; disembarking in Gears through
            // state 0x14 and tasks 4..6). Neither the ship's control nor the map Gears are converted: refuse rather than
            // walk the party on foot from the entry point.
            if (encounters.Departure == null && encounters.DepartureFinished == 0 && field.WorldMapArrival is { } normal && (normal.Mode & 0x7fff) == 1 && world.WorldMap.TravelMode(false) >= 4)
                throw new InvalidOperationException($"World-map travel mode {world.WorldMap.TravelMode(false)} (Yggdrasil type {world.WorldMap.YggdrasilType} under player control, travel flags {world.WorldMap.Flags:x4}) is not converted.");
            if (encounters.Departure is { } ship)
            {
                encounters.AdvanceDeparture(world);
                var at = new Vector3((ship.X >> 12) / 64f, 0, -(ship.Z >> 12) / 64f); var ground = scene.SurfacePosition(at);
                if (ground.Ok) at.Y = ground.Position.Y;
                player.Position = at; if (player.GetNodeOrNull<Node3D>("Sprite") is { } sprite) sprite.Visible = false;
                // Placements 0 and 1 are the Yggdrasil's two models (8008e534..8008e554 place instance 0; 80090620 both).
                foreach (string part in new[] { "100", "101" })
                    if (scene.Actors.TryGetValue(part, out var model)) { model.Position = at; model.Rotation = new(0, ship.Heading * Mathf.Tau / 4096, 0); model.Visible = true; }
                return Error.Ok;
            }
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
