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
        // The controlled mover's exit test (80094238) and confirm (8008c9b4 / 8008faac), and the party's Gears (8008f918).
        ReadOnlyInteger("world_map_control/group", _ => encounters.ExitGroup); ReadDependency("world_map_control/group", "_event_clock");
        ReadOnlyInteger("world_map_control/record", _ => encounters.ShownRecord); ReadDependency("world_map_control/record", "_event_clock");
        ReadOnlyInteger("world_map_control/confirmed", _ => encounters.Confirmed); ReadDependency("world_map_control/confirmed", "_event_clock");
        ReadOnlyInteger("world_map_control/mounted", _ => encounters.Mounted); ReadDependency("world_map_control/mounted", "_event_clock");
    }

    /// <summary>One map frame of the party's movers and the encounter owner, after the party's own update (task list
    /// 80099e8c: player 4..7 movers, then the map loop's encounter check 80071774). The scene's z axis is the negated map
    /// z; 64 map units are one scene unit.</summary>
    private Error WorldMapStep(XenoWorld world, WorldMapEncounters encounters)
    {
        var scene = _scene; var field = Field;
        if (!scene.Actors.TryGetValue(scene.PlayerId, out var player)) return Error.DoesNotExist;
        // Arrival modes 2..5 hand the map to a scripted Yggdrasil (8008e474); the party rides it.
        if (encounters.Departure == null && encounters.DepartureFinished == 0 && field.WorldMapArrival is { } arrival && (arrival.Mode & 0x7fff) is >= 2 and <= 5)
        {
            encounters.BeginDeparture(world, arrival.Mode & 0x7fff, encounters.Arrival ?? throw new InvalidOperationException("The map departs before its arrival."));
        }
        // Arrival mode 1 aboard (290 actor 12 script 2 pc 0d1f..0d37 writes travel flags 0x4001 at progress 60): the map hands
        // the party the Yggdrasil under player control (8008e2b0: task 7 state 3 at the entry, heading +0x231c).
        if (encounters.Departure == null && encounters.Ship == null && encounters.DepartureFinished == 0 && field.WorldMapArrival is { } normal && (normal.Mode & 0x7fff) == 1 && world.WorldMap.TravelMode(false) >= 4)
        {
            encounters.BeginShip(world, encounters.Arrival ?? throw new InvalidOperationException("The map hands over the ship before its arrival."));
        }
        // Arrival mode 1 in travel mode 2 (the party in its Gears, not aboard): tasks 4..6 start in state 1 at the arrival place
        // and the Yggdrasil parks at its saved place (8008c530, 8008d3f0, 8008e190).
        if (encounters.Departure == null && encounters.Ship == null && encounters.Gear == null && encounters.DepartureFinished == 0 && field.WorldMapArrival is { } geared && (geared.Mode & 0x7fff) == 1 && !world.WorldMap.Aboard && world.PartyRecord(0) is { Mounted: true })
            encounters.BeginGears(world, encounters.Arrival ?? throw new InvalidOperationException("The map hands over the Gears before its arrival."));
        // Arrival mode 1 on foot (travel mode 1): the trail, the parked Yggdrasil and the Gear tasks parked where the variable
        // words left them (8008a494, 8008e280, 8008c364).
        if (encounters.Trail == null && encounters.Departure == null && encounters.DepartureFinished == 0 && field.WorldMapArrival is { } onFoot && (onFoot.Mode & 0x7fff) == 1 && !world.WorldMap.Aboard && world.PartyRecord(0) is not { Mounted: true })
            encounters.BeginFoot(world, encounters.Arrival ?? throw new InvalidOperationException("The map parks the Gears before its arrival."));
        ParkedGears(world, encounters);
        // A ship parked while the party walks (state 1, after leaving the Gears) is not the party's mover.
        // A type without a boarding branch leaves the party aboard a hull parked in phase 1 (8008e864 -> 8008ea9c): the tasks keep
        // running with nobody under the pad, as the ship's frames do.
        if (encounters.Gear != null || encounters.Ship is { State: not 1 } || encounters.Stranded)
        {
            var controlled = encounters.Ship;
            // 8009bd3a: the camera heading; up on the pad moves along the camera's view (80090e14).
            int camera = (encounters.Camera ?? throw new InvalidOperationException("The movers run before the camera tasks start.")).Yaw & 0xfff;
            if (scene.ControlEnabled) scene.SetControlEnabled(false);
            var happened = encounters.AdvanceControl(world, field.Input.Buttons, field.Input.Pressed, camera, field.Transition.Phase != FieldTransitionPhase.Idle || field.BattleHandoff.Active.HasValue);
            // L2+R2 left the Gears this frame (80075d4c): the party walks from the Gear's place (WorldMapTasks places the leader).
            if (happened == WorldMapShipEvent.Dismounted) { player.Visible = true; ParkedGears(world, encounters); return Error.Ok; }
            var hull = Vector3.Zero; var hullGround = default(Wol.Engine.World.SurfaceHit);
            if (controlled != null)
            {
                hull = new Vector3((controlled.X >> 12) / 64f, 0, -(controlled.Z >> 12) / 64f); hullGround = scene.SurfacePosition(hull);
                if (hullGround.Ok) hull.Y = hullGround.Position.Y;
                // y grows downward on the map: a positive lift sinks the hull (8008f0bc), a negative one raises it.
                hull.Y -= controlled.Lift / 4096f / 64f;
                // Instances 0 and 1 take RotMatrixYXZ(-(+0x70 >> 12), +0x48, 8009bd3c) (8008ed48..8008ed8c, 8008f174..8008f1c0);
                // the scene's axes are the draw's with y negated (S.R.S, S = diag(1, -1, 1)).
                var turned = default(Xeno.Battling.BattlingMatrix);
                Xeno.Battling.BattlingMath.RotMatrixYXZ((short)-(controlled.Pitch >> 12), (short)controlled.Heading, (short)controlled.Roll, ref turned);
                var flip = new Basis(new Vector3(1, 0, 0), new Vector3(0, -1, 0), new Vector3(0, 0, 1));
                var basis = flip * new Basis(new Vector3(turned.M00, turned.M10, turned.M20) / 4096f, new Vector3(turned.M01, turned.M11, turned.M21) / 4096f, new Vector3(turned.M02, turned.M12, turned.M22) / 4096f) * flip;
                foreach (string part in new[] { "100", "101" })
                    if (scene.Actors.TryGetValue(part, out var model)) { model.Position = hull; model.Basis = basis; model.Visible = part == "100" || !controlled.PartsHidden; }
            }
            if (controlled != null) Parts(controlled);
            if (encounters.Gear is { } gear)
            {
                var at = new Vector3(gear.X / 4096f / 64f, 0, -gear.Z / 4096f / 64f); var ground = scene.SurfacePosition(at);
                if (ground.Ok) at.Y = ground.Position.Y;
                bool walking = player.Position.DistanceSquaredTo(at) > 1e-8f;
                // +0x24: the leader's Gear is not drawn once it has gone aboard (8008cf1c).
                player.Position = at; player.Visible = !gear.Hidden;
                scene.UpdateCharacterDirection(scene.PlayerId, walking, gear.Heading * Mathf.Tau / 4096);
                // Tasks 5 and 6: the party Gears of slots 1 and 2 (actors 2 and 3).
                for (int slot = 1; slot < 3; slot++)
                {
                    string key = (slot + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!scene.Actors.TryGetValue(key, out var body)) continue;
                    PlaceSlot(world, encounters, slot);
                }
            }
            else
            {
                // The party rides inside the hull (task 1 draws nothing while aboard); the camera keeps following actor 1.
                player.Position = hull with { Y = hullGround.Ok ? hullGround.Position.Y : 0 }; player.Visible = false;
                foreach (string idle in new[] { "2", "3" }) if (scene.Actors.TryGetValue(idle, out var hidden)) hidden.Visible = false;
            }
            return Error.Ok;
        }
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
        // On foot the player task (task 1, WorldMapLeader) walks the leader with the pad: the scene's own walker is not used.
        var leader = encounters.Leader ?? throw new InvalidOperationException("The party walks on the map with no player task.");
        if (scene.ControlEnabled) scene.SetControlEnabled(false);
        // 800714c8..80071680 / 80075d4c: L2+R2 on foot seats the party in its parked Gears at the leader's place.
        if (encounters.FootToggle(world, field.Input.Buttons, scene.InputPrompt.Visible, leader.X, leader.Z)) { ParkedGears(world, encounters); return Error.Ok; }
        int footCamera = (encounters.Camera ?? throw new InvalidOperationException("The party walks before the camera tasks start.")).Yaw & 0xfff;
        encounters.AdvanceFoot(world, field.Input.Buttons, field.Input.Pressed, footCamera, field.Transition.Phase != FieldTransitionPhase.Idle || field.BattleHandoff.Active.HasValue);
        if (encounters.Leader == leader && !encounters.Aboard)
        {
            var at = new Vector3(leader.X / 4096f / 64f, 0, -leader.Z / 4096f / 64f); var floor = scene.SurfacePosition(at);
            if (floor.Ok) at.Y = floor.Position.Y;
            player.Position = at; player.Visible = !leader.Hidden;
            scene.UpdateCharacterDirection(scene.PlayerId, leader.Pose == 1, leader.Heading * Mathf.Tau / 4096);
        }
        // Tasks 2..6 and the parked ship ran after the leader (WorldMapEncounters.FootTasks): actors 2 and 3, the parked Gears and
        // the hull's parts follow them.
        for (int slot = 1; slot < 3; slot++) PlaceSlot(world, encounters, slot);
        ParkedGears(world, encounters);
        if (encounters.Ship is { } parkedShip) Parts(parkedShip);
        return Error.Ok;
    }

    /// <summary>Party slot 1 or 2 (actor 2 / 3): a slot whose in-Gear byte is set is drawn as its riding Gear task (5 / 6), else
    /// as its member on foot (task 2 / 3: place, heading, hidden +0x24, walking while its animation is 1); an empty slot hides.</summary>
    private void PlaceSlot(XenoWorld world, WorldMapEncounters encounters, int slot)
    {
        var scene = _scene; string key = (slot + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!scene.Actors.TryGetValue(key, out var body)) return;
        // The member tasks register no cylinder (only 8008bfd4's owners: the hull, the objects): the leader walks through them, so
        // the drawn members never block it (the engine would collide with a visible character actor).
        if (scene.ActorPhysics.GetValueOrDefault(key)?.Collision != false) scene.SetActorPhysics(key, collision: false);
        (int X, int Z, int Heading, bool Hidden, bool Walking)? task = WorldMapEncounters.InGear(world, slot)
            ? encounters.Followers[slot - 1] is { } follower ? (follower.X, follower.Z, follower.Heading, follower.Hidden, follower.Pose == 1) : null
            : encounters.Members[slot - 1] is { } member ? (member.X, member.Z, member.Heading, member.Hidden, member.Pose == 1) : null;
        if (task is not { } t) { body.Visible = false; return; }
        var place = new Vector3(t.X / 4096f / 64f, 0, -t.Z / 4096f / 64f); var floor = scene.SurfacePosition(place);
        if (floor.Ok) place.Y = floor.Position.Y;
        body.Position = place; body.Visible = !t.Hidden;
        scene.UpdateCharacterDirection(key, t.Walking, t.Heading * Mathf.Tau / 4096);
    }

    /// <summary>Landmark instances 1..3 (actors 101..103): hidden while <see cref="WorldMapShip.PartsHidden"/>.</summary>
    private void Parts(WorldMapShip ship)
    {
        foreach (string part in new[] { "101", "102", "103" }) if (_scene.Actors.TryGetValue(part, out var model)) model.Visible = !ship.PartsHidden;
    }

    /// <summary>Stands actors 2 and 3 where their tasks are.</summary>
    internal void PlaceParty(XenoWorld world) { if (_worldMap is { } encounters) for (int slot = 1; slot < 3; slot++) PlaceSlot(world, encounters, slot); }

    /// <summary>The parked Gear tasks (4..6, the map document's actors 4..6 with the party Gears' sprite banks): while a slot
    /// walks its Gear stands where its task keeps it (place, heading) in pose 3 (8008cca4 / 8008d88c: sprite animation 3),
    /// unless the task hides it (+0x24, a Gear left in a field); a riding slot's Gear is drawn by its party actor instead.</summary>
    private void ParkedGears(XenoWorld world, WorldMapEncounters encounters)
    {
        var scene = _scene;
        for (int slot = 0; slot < 3; slot++)
        {
            string key = (4 + slot).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!scene.Actors.TryGetValue(key, out var body)) continue;
            (int X, int Z, int Heading, bool Hidden)? task = slot == 0
                ? encounters.ParkedGear is { } gear ? (gear.X, gear.Z, gear.Heading, gear.Hidden) : null
                : encounters.ParkedFollower(slot) is { } follower ? (follower.X, follower.Z, follower.Heading, follower.Hidden) : null;
            if (task is not { Hidden: false } parked) { body.Visible = false; continue; }
            var at = new Vector3(parked.X / 4096f / 64f, 0, -parked.Z / 4096f / 64f); var ground = scene.SurfacePosition(at);
            if (ground.Ok) at.Y = ground.Position.Y;
            if (!body.Visible || body.Position.DistanceSquaredTo(at) > 1e-8f)
            {
                body.Position = at;
                scene.UpdateCharacterDirection(key, false, parked.Heading * Mathf.Tau / 4096);
                var posed = scene.SetActorAnimation(key, "animation.3");
                // A slot whose character has no Gear bank was given no sprite (WorldMapTasks.Start); its task is never parked visibly.
                if (posed == Error.DoesNotExist) { body.Visible = false; continue; }
                if (posed != Error.Ok) throw new InvalidOperationException($"The parked Gear of party slot {slot} has no pose 3: {posed}.");
                body.Visible = true;
            }
        }
    }

    /// <summary>The map scene's task owner (<see cref="WorldMapTasks"/>), with the engine calls it makes bound through
    /// the one binder of each call path before the bindings seal.</summary>
    public WorldMapTasks BindWorldMapTasks(WorldMapEncounters encounters, int[] characterBanks, WorldMapTasks.Music music, WorldMapArrival? arrival = null, int arrivalPosition = 0)
    {
        if (_worldMap != encounters) throw new InvalidOperationException("Bind the world-map owner before its tasks.");
        var documents = new System.Collections.Generic.List<JsonDocument>();
        Func<XenoWorld, XenoPresentation> Command(string json) { var document = JsonDocument.Parse(json); documents.Add(document); return BindPresentation(document.RootElement); }
        return new WorldMapTasks(this, Field, _scene, encounters, characterBanks, Command, world => WorldMapStep(world, encounters), documents, music, arrival, arrivalPosition) { PartyPlacement = PlaceParty };
    }
}
