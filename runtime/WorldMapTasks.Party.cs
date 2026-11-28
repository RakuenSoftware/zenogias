// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Wol.Engine.World;

namespace Xeno;

/// <summary>The sprite banks the map draws its party with: the map's own directory 0x24 files (character n = file n, Gear g =
/// file g + 0x11; 80071d6c..80071d80), named <see cref="XenogearsAssets.DiscBank"/>, and the view's loader that compiles a bank
/// once per actor. <paramref name="Spawn"/> is the map's entry point the arrival named (80073448: an id without a record is the
/// map origin), where the party character binding stands each member it binds (walk layer 0).</summary>
public sealed record WorldMapBanks(IReadOnlyDictionary<int, string> Characters, IReadOnlyDictionary<int, string> Gears, Func<string, string, CharacterAsset> Load, Vector3 Spawn);

/// <summary>
/// The map's party tasks as engine calls: the leader's pad update (task 1), the party members' and Gears' sprites (tasks 2..6,
/// 8008c364 -> 8008c28c), and one frame of the movers after the party's own update (task list 80099e8c: player 4..7 movers,
/// then the map loop's encounter check 80071774). The scene's z axis is the negated map z; 64 map units are one scene unit.
/// </summary>
public sealed partial class WorldMapTasks
{
    /// <summary>The leader's entity (actor 1): the controlled body (flags0 0x4000).</summary>
    public const int LeaderEntity = 1;
    private readonly Dictionary<(string Actor, int Identity), CharacterAsset> _characterBanks = new();
    private readonly Dictionary<(string Actor, int Gear), CharacterAsset> _gearBanks = new();
    private readonly List<int> _gearSlots = new();
    private readonly Dictionary<int, string> _partyActors = new();
    private Vector3 _spawn;

    private void PrepareBanks(WorldMapBanks banks)
    {
        _spawn = banks.Spawn;
        foreach (string actor in new[] { "1", "2", "3" })
        {
            if (!_scene.Actors.ContainsKey(actor)) continue;
            foreach (var (identity, bank) in banks.Characters) _characterBanks[(actor, identity)] = banks.Load(actor, bank);
            foreach (var (gear, bank) in banks.Gears) _gearBanks[(actor, gear)] = banks.Load(actor, bank);
        }
        for (int slot = 0; slot < 3; slot++)
        {
            string actor = (4 + slot).ToString(CultureInfo.InvariantCulture);
            if (!_scene.Actors.ContainsKey(actor)) continue;
            _gearSlots.Add(slot);
            foreach (var (gear, bank) in banks.Gears) _gearBanks[(actor, gear)] = banks.Load(actor, bank);
        }
    }

    private static void Check(Error error, string what)
    {
        if (error != Error.Ok) throw new InvalidOperationException($"World-map {what} failed: {error}.");
    }

    /// <summary>
    /// A party slot's actor takes its member's sprite (field OP16's binding): the member's Gear bank while the party graphics
    /// draw Gears and the record rides, else the member's own; the leader (slot 0) becomes the controlled body.
    /// </summary>
    private void Character(XenoWorld world, string actor, int slot)
    {
        int identity = world.PartyIdentity(slot);
        if (!_characterBanks.TryGetValue((actor, identity), out var own)) throw new InvalidOperationException($"The map has no sprite bank for party member {identity} (slot {slot}, actor {actor}).");
        bool controlled = world.PartyIdentity(0) == identity;
        var record = identity != XenoWorld.FieldGuest ? world.Roster.Get(identity) : null;
        // 80071d6c..80071d98: the slot's Gear bank is file (record +0xa0) + 0x13, the guest's too (+0xa18); 8008c28c draws a
        // slot whose in-Gear byte is set with it.
        bool mounted = WorldMapEncounters.InGear(world, slot); int gear = _owner.CharacterGearByte(world, identity);
        var bank = own;
        if (_field.GearGraphics && mounted && !_gearBanks.TryGetValue((actor, gear), out bank)) throw new InvalidOperationException($"The map has no Gear sprite bank {gear:x} for actor {actor} (party member {identity}, 80071d6c: 0xff loads none).");
        Check(_scene.SetCharacter(actor, bank!), $"party member {identity}");
        _partyActors[identity] = actor;
        if (_scene.ActorPhysics.TryGetValue(actor, out var body) && body is ScriptEntityState entity)
        {
            entity.Character = record; entity.PartyIdentity = identity;
            // OP16 keeps the authored flags, assigns the on-foot movement class and enables collision for the party leader.
            entity.Flags0 = (entity.Flags0 & ~0x300u) | 0x20400u;
            if (_field.GearGraphics && mounted) entity.Flags0 = (entity.Flags0 & ~0x500u) | 0x200u;
            if (controlled) entity.Flags0 = (entity.Flags0 & ~0x80u) | 0x4000u;
            entity.Flags4 = (entity.Flags4 & ~0x800u) | 0x400u;
        }
        Check(_scene.SetActorPosition(actor, _spawn), "party member place"); _scene.ActorWalkmeshes[actor] = 0;
        if (!controlled) return;
        if (_scene.WalkmeshLayers.Length == 0) throw new InvalidOperationException("The map leader stands on no walk layer.");
        Check(_scene.AttachPlayer(actor, _scene.WalkmeshLayers[0], 0, requireSurface: false), "party leader");
    }

    /// <summary>The Gear task of a party slot (tasks 4..6, 8008c364 -> 8008c28c): actor 4 + slot draws the sprite bank of the slot
    /// character's Gear byte (the field guest's too); a slot without a character or a Gear leaves the actor without a sprite. Its place, pose and visibility
    /// are the task's (<see cref="ParkedGears"/>).</summary>
    private void MapGear(XenoWorld world, int slot)
    {
        string actor = (4 + slot).ToString(CultureInfo.InvariantCulture);
        _scene.Actors[actor].Visible = false;
        // 80071d6c..80071d98: the bank of the slot character's Gear byte (record +0xa0; the guest's +0xa18), none for 0xff.
        int identity = world.PartyIdentity(slot);
        if (identity == XenoWorld.EmptyPartySlot || !_gearBanks.TryGetValue((actor, _owner.CharacterGearByte(world, identity)), out var bank)) return;
        Check(_scene.SetCharacter(actor, bank), "parked Gear sprite");
    }

    /// <summary>
    /// Task 1, the leader's pad update (8009f5f4): the controlled body marks the frame as the player's (800adb68) unless a
    /// dialogue is up or control is locked; the pad moves it (cross runs) unless the menu is open, its flags4 hold it
    /// (0x38) or control is locked; fe d9's reversal turns the d-pad by half a turn.
    /// </summary>
    private void UpdateLeader()
    {
        string actor = LeaderEntity.ToString(CultureInfo.InvariantCulture); var body = _field.Entities[LeaderEntity];
        if (_scene.PlayerId != actor) throw new InvalidOperationException($"The map's controlled actor is {_scene.PlayerId}, not the leader {actor}.");
        _field.ControlledEntity = LeaderEntity; _field.PlayerControlTick = MainMenuState.OwnsFrame(_scene.Dialogues.Count != 0, !_field.EncountersEnabled);
        int buttons = _field.Input.Buttons;
        bool blocked = _field.MenuOpen || (body.Flags4 & 0x38) != 0 || !_field.EncountersEnabled;
        var axis = blocked ? Vector2.Zero : new Vector2(((buttons >> 13) & 1) - ((buttons >> 15) & 1), ((buttons >> 14) & 1) - ((buttons >> 12) & 1));
        bool running = !blocked && (buttons & 0x40) != 0;
        if (_field.ControlsReversed != 0) axis = -axis;
        bool jump = !blocked && (_field.Input.Pressed & 0x80) != 0;
        Check(_scene.SetActorControlInput(actor, axis, jump, running ? 2 : 1, running ? "run" : null), "party update");
    }

    /// <summary>One map frame of the party's movers and the encounter owner, after the party's own update.</summary>
    private void Step(XenoWorld world)
    {
        var scene = _scene; var field = _field; var encounters = _owner;
        if (!scene.Actors.TryGetValue(scene.PlayerId, out var player)) throw new InvalidOperationException("The map has no party leader actor.");
        // Arrival modes 3..5 hand the map to a scripted Yggdrasil (8008e474); the party rides it.
        if (encounters.Departure == null && encounters.DepartureFinished == 0 && field.WorldMapArrival is { } arrival && (arrival.Mode & 0x7fff) is >= 3 and <= 5)
        {
            encounters.BeginDeparture(world, arrival.Mode & 0x7fff, encounters.Arrival ?? throw new InvalidOperationException("The map departs before its arrival."));
        }
        // Arrival mode 2 (8008e474 -> state 0x24): the player's ship surfaces first (WorldMapShip states 0x24..0x26).
        if (encounters.Departure == null && encounters.Ship == null && field.WorldMapArrival is { } surfacing && (surfacing.Mode & 0x7fff) == 2)
            encounters.BeginShip(world, encounters.Arrival ?? throw new InvalidOperationException("The map hands over the ship before its arrival."), 2);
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
        ParkedGears(world);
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
            if (happened == WorldMapShipEvent.Dismounted) { player.Visible = true; ParkedGears(world); return; }
            var hull = Vector3.Zero; var hullGround = default(SurfaceHit);
            if (controlled != null) (hull, hullGround) = DrawHull(controlled);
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
                    string key = (slot + 1).ToString(CultureInfo.InvariantCulture);
                    if (!scene.Actors.ContainsKey(key)) continue;
                    PlaceSlot(world, slot);
                }
            }
            else
            {
                // The party rides inside the hull (task 1 draws nothing while aboard); the camera keeps following actor 1.
                player.Position = hull with { Y = hullGround.Ok ? hullGround.Position.Y : 0 }; player.Visible = false;
                foreach (string idle in new[] { "2", "3" }) if (scene.Actors.TryGetValue(idle, out var hidden)) hidden.Visible = false;
            }
            return;
        }
        if (encounters.Departure is { } ship)
        {
            encounters.AdvanceDeparture(world);
            var at = new Vector3((ship.X >> 12) / 64f, 0, -(ship.Z >> 12) / 64f); var ground = scene.SurfacePosition(at);
            if (ground.Ok) at.Y = ground.Position.Y;
            // y grows downward on the map: the sequence's height +0x2c above the ground there (arrival modes 4 and 5 ride the sea
            // surface or sink from -0x100000).
            if (ship.Y is int high) at.Y -= (high - _map.GroundHeight(ship.X, ship.Z)) / 4096f / 64f;
            player.Position = at; if (player.GetNodeOrNull<Node3D>("Sprite") is { } sprite) sprite.Visible = false;
            // Placements 0 and 1 are the Yggdrasil's two models (8008e534..8008e554 place instance 0; 80090620 both), turned as the
            // sequence last turned them (WorldMapYggdrasil.Turned: 8008fe90..8008fed4, 80090168..800901ac, 80090258..800902b8).
            foreach (string part in new[] { "100", "101" })
                if (scene.Actors.TryGetValue(part, out var model)) { model.Position = at; model.Basis = SceneBasis(ship.Hull()); model.Visible = part == "100" || !ship.PartsHidden; }
            // Instances 2 and 3 follow instance 1's flag (8008e33c..8008e344).
            foreach (string part in new[] { "102", "103" }) if (scene.Actors.TryGetValue(part, out var model)) model.Visible = !ship.PartsHidden;
            return;
        }
        // On foot the player task (task 1, WorldMapLeader) walks the leader with the pad: the scene's own walker is not used.
        var leader = encounters.Leader ?? throw new InvalidOperationException("The party walks on the map with no player task.");
        if (scene.ControlEnabled) scene.SetControlEnabled(false);
        // 800714c8..80071680 / 80075d4c: L2+R2 on foot seats the party in its parked Gears at the leader's place.
        if (encounters.FootToggle(world, field.Input.Buttons, scene.InputPrompt.Visible, leader.X, leader.Z)) { ParkedGears(world); return; }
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
        for (int slot = 1; slot < 3; slot++) PlaceSlot(world, slot);
        ParkedGears(world);
        // The parked hull's task runs its update while the leader walks (8008eb30, then 800905e8 -> 80090620..80090660: instance 0
        // at its place every frame, its matrix the last RotMatrixYXZ), so the hull and its parts are drawn where it stands.
        if (encounters.Ship is { } parkedShip) { DrawHull(parkedShip); Parts(parkedShip); }
    }

    /// <summary>Instances 0 and 1 (actors 100 / 101) of the Yggdrasil task's hull: RotMatrixYXZ(-(+0x70 &gt;&gt; 12), +0x48,
    /// 8009bd3c) (8008ed48..8008ed8c, 8008f174..8008f1c0, <see cref="WorldMapShipParts.Hull"/>) at its place (80090620; the scene
    /// stands it on its ground less the lift: y grows downward on the map, a positive lift sinks the hull, 8008f0bc). The scene's
    /// axes are the draw's with y negated (S.R.S, S = diag(1, -1, 1)).</summary>
    private (Vector3 Hull, SurfaceHit Ground) DrawHull(WorldMapShip ship)
    {
        var hull = new Vector3((ship.X >> 12) / 64f, 0, -(ship.Z >> 12) / 64f); var ground = _scene.SurfacePosition(hull);
        if (ground.Ok) hull.Y = ground.Position.Y;
        hull.Y -= ship.Lift / 4096f / 64f;
        var basis = SceneBasis(WorldMapShipParts.Hull(ship.Pitch, ship.Heading, ship.Roll, ship.X, ship.Y, ship.Z));
        foreach (string part in new[] { "100", "101" })
            if (_scene.Actors.TryGetValue(part, out var model)) { model.Position = hull; model.Basis = basis; model.Visible = part == "100" ? !ship.HullHidden : !ship.PartsHidden; }
        return (hull, ground);
    }

    /// <summary>A draw matrix's rotation in the scene's axes (the draw's with y negated).</summary>
    private static Basis SceneBasis(in Xeno.Battling.BattlingMatrix m)
    {
        var flip = new Basis(new Vector3(1, 0, 0), new Vector3(0, -1, 0), new Vector3(0, 0, 1));
        return flip * new Basis(new Vector3(m.M00, m.M10, m.M20) / 4096f, new Vector3(m.M01, m.M11, m.M21) / 4096f, new Vector3(m.M02, m.M12, m.M22) / 4096f) * flip;
    }

    /// <summary>Party slot 1 or 2 (actor 2 / 3): a slot whose in-Gear byte is set is drawn as its riding Gear task (5 / 6), else
    /// as its member on foot (task 2 / 3: place, heading, hidden +0x24, walking while its animation is 1); an empty slot hides.</summary>
    private void PlaceSlot(XenoWorld world, int slot)
    {
        var scene = _scene; string key = (slot + 1).ToString(CultureInfo.InvariantCulture);
        if (!scene.Actors.TryGetValue(key, out var body)) return;
        // The member tasks register no cylinder (only 8008bfd4's owners: the hull, the objects): the leader walks through them, so
        // the drawn members never block it (the engine would collide with a visible character actor).
        if (scene.ActorPhysics.GetValueOrDefault(key)?.Collision != false) scene.SetActorPhysics(key, collision: false);
        (int X, int Z, int Heading, bool Hidden, bool Walking)? task = WorldMapEncounters.InGear(world, slot)
            ? _owner.Followers[slot - 1] is { } follower ? (follower.X, follower.Z, follower.Heading, follower.Hidden, follower.Pose == 1) : null
            : _owner.Members[slot - 1] is { } member ? (member.X, member.Z, member.Heading, member.Hidden, member.Pose == 1) : null;
        if (task is not { } t) { body.Visible = false; return; }
        var place = new Vector3(t.X / 4096f / 64f, 0, -t.Z / 4096f / 64f); var floor = scene.SurfacePosition(place);
        if (floor.Ok) place.Y = floor.Position.Y;
        body.Position = place; body.Visible = !t.Hidden;
        scene.UpdateCharacterDirection(key, t.Walking, t.Heading * Mathf.Tau / 4096);
    }

    /// <summary>Landmark instances 1..3 (actors 101..103): hidden while <see cref="WorldMapShip.PartsHidden"/>; 2 and 3 turn with
    /// slot 8 (<see cref="WorldMapShipParts"/>) on the hull.</summary>
    private void Parts(WorldMapShip ship)
    {
        foreach (string part in new[] { "101", "102", "103" }) if (_scene.Actors.TryGetValue(part, out var model)) model.Visible = !ship.PartsHidden;
    }

    /// <summary>The draw task's pass over instances 2 and 3 after slot 8's update this frame (slots 7, 8, then the draw, 14).</summary>
    private void TurnParts(WorldMapShip ship) => TurnParts(ship.PartsHidden, WorldMapShipParts.Hull(ship.Pitch, ship.Heading, ship.Roll, ship.X, ship.Y, ship.Z));

    /// <summary>The same over a scripted departure's instance 0 (<see cref="WorldMapYggdrasil.Hull"/>).</summary>
    private void TurnParts(WorldMapYggdrasil departure) => TurnParts(departure.PartsHidden, departure.Hull());

    private void TurnParts(bool hidden, Xeno.Battling.BattlingMatrix parent)
    {
        if (hidden || _owner.ShipParts is not { } spin || !_scene.Actors.TryGetValue("100", out var hull)) return;
        // Instances 2 and 3 hang from instance 0 (800848b4) with slot 8's turns: the landmark draw composes them with the hull's
        // matrix and place (WorldMapShipParts.Drawn); the scene stands them at the drawn hull plus the composed offset (the
        // scene's axes are the draw's with y negated, 64 units to one).
        foreach (int instance in new[] { 2, 3 })
        {
            if (!_scene.Actors.TryGetValue((100 + instance).ToString(CultureInfo.InvariantCulture), out var node)) continue;
            spin.Drawn(_map, instance, parent, out var m);
            node.Basis = SceneBasis(m);
            node.Position = hull.Position + new Vector3(m.Tx - parent.Tx, -(m.Ty - parent.Ty), m.Tz - parent.Tz) / 64f;
        }
    }

    /// <summary>Stands actors 2 and 3 where their tasks are, after a rebinding.</summary>
    private void PlaceParty(XenoWorld world) { for (int slot = 1; slot < 3; slot++) PlaceSlot(world, slot); }

    /// <summary>The parked Gear tasks (4..6, actors 4..6 with the party Gears' sprite banks): while a slot walks its Gear stands
    /// where its task keeps it (place, heading) in pose 3 (8008cca4 / 8008d88c: sprite animation 3), unless the task hides it
    /// (+0x24, a Gear left in a field); a riding slot's Gear is drawn by its party actor instead.</summary>
    private void ParkedGears(XenoWorld world)
    {
        var scene = _scene;
        for (int slot = 0; slot < 3; slot++)
        {
            string key = (4 + slot).ToString(CultureInfo.InvariantCulture);
            if (!scene.Actors.TryGetValue(key, out var body)) continue;
            (int X, int Z, int Heading, bool Hidden)? task = slot == 0
                ? _owner.ParkedGear is { } gear ? (gear.X, gear.Z, gear.Heading, gear.Hidden) : null
                : _owner.ParkedFollower(slot) is { } follower ? (follower.X, follower.Z, follower.Heading, follower.Hidden) : null;
            if (task is not { Hidden: false } parked) { body.Visible = false; continue; }
            var at = new Vector3(parked.X / 4096f / 64f, 0, -parked.Z / 4096f / 64f); var ground = scene.SurfacePosition(at);
            if (ground.Ok) at.Y = ground.Position.Y;
            if (!body.Visible || body.Position.DistanceSquaredTo(at) > 1e-8f)
            {
                body.Position = at;
                scene.UpdateCharacterDirection(key, false, parked.Heading * Mathf.Tau / 4096);
                var posed = scene.SetActorAnimation(key, "animation.3");
                // A slot whose character has no Gear bank was given no sprite (MapGear); its task is never parked visibly.
                if (posed == Error.DoesNotExist) { body.Visible = false; continue; }
                if (posed != Error.Ok) throw new InvalidOperationException($"The parked Gear of party slot {slot} has no pose 3: {posed}.");
                body.Visible = true;
            }
        }
    }
}
