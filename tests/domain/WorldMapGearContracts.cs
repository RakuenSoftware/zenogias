using System;
using System.IO;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>The map's Gear tasks (runtime/worldmap/WorldMapShip.cs WorldMapGear / WorldMapGearFollower / WorldMapPartyTrail,
/// the parked ship's update, WorldMapEncounters.Control.cs) against the retail tasks 1..7 run frame by frame by
/// tests/validate_worldmap_gears.py --export-cases: the parked Gear tasks of an on-foot arrival (8008c364), the shared trail
/// on foot (8008a494, 8008aa88), L2+R2 on foot (80071594..80071688 with 80075d4c) and the Gears after it; and the re-board of
/// the parked sand cruiser (cylinder 8008eb54 / 8008c040, circle 80090d84, Gear phases 8..12, party Gear phases 8..10, ship
/// message 4 and rise 8008f6ec into state 3).</summary>
internal static class WorldMapGearContracts
{
    // Oracle task rows (slots 1..7): status, phase, +0x22, +0x24 hidden, x, y, z, heading, sprite animation +0xaf, +0x58, +0x74, +4.
    private const int Phase = 1, Hidden = 3, X = 4, Y = 5, Z = 6, Heading = 7, Pose = 8, Riders = 10;

    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path)); var root = document.RootElement;
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var map = WorldMapPackage.Load(set, 1, root.GetProperty("configuration").GetInt32());
        var rules = map.Controls ?? throw new Exception("The installed map has no control rules.");
        int frames = 0, parked = 0, boardFrame = -1, riseFrames = 0;
        foreach (var c in root.GetProperty("cases").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            if (name == "foot") frames += Foot(map, rules, c, ref parked);
            else if (name == "reboard") frames += Reboard(map, rules, c, ref boardFrame, ref riseFrames);
            else throw new Exception("Unknown Gear case " + name);
        }
        Console.WriteLine($"XENO_WORLDMAP_GEAR_CONTRACT_PASS cases=2 frames={frames} parked_checks={parked} board_frame={boardFrame} rise_frames={riseFrames}");
    }

    private static int I(JsonElement row, int index) => row[index].GetInt32();

    private static (XenoWorld World, WorldMapEncounters Owner, WorldMapArrivalPlace Place) Start(WorldMapPackage map, JsonElement c, bool mounted)
    {
        var world = new XenoWorld(); var ids = c.GetProperty("ids"); var members = new int[3];
        for (int slot = 0; slot < 3; slot++) { members[slot] = I(ids, slot); var member = new CharacterState(members[slot]); world.Roster.AddInactive(member); }
        world.Roster.SetActive(members);
        for (int slot = 0; slot < 3; slot++) { var member = world.PartyRecord(slot)!; world.AssignGear(member, member.Id); member.Mounted = mounted; }
        var words = c.GetProperty("words");
        for (int slot = 0; slot < 3; slot++) for (int part = 0; part < 3; part++) world.Variables.Write(WorldMapEncounters.GearWords + slot * 6 + part * 2, I(words[slot], part));
        var ygg = c.GetProperty("yggdrasil"); var travel = world.WorldMap;
        travel.Flags = (ushort)c.GetProperty("flags").GetInt32(); travel.YggdrasilX = (ushort)I(ygg, 0); travel.YggdrasilY = (ushort)I(ygg, 1); travel.YggdrasilZ = (ushort)I(ygg, 2); travel.YggdrasilHeading = (ushort)I(ygg, 3);
        var headings = c.GetProperty("gear_headings"); for (int slot = 0; slot < 3; slot++) travel.Saved[3 + slot] = (ushort)I(headings, slot);
        var place = c.GetProperty("place");
        var arrival = new WorldMapArrivalPlace(I(place, 0), 0, I(place, 1), c.GetProperty("heading").GetInt32(), WorldMapArrivalSource.SavedPlace);
        if (travel.EntryTravelMode(mounted) != c.GetProperty("travel_mode").GetInt32()) throw new Exception("The case's travel mode differs from the flags'.");
        var owner = new WorldMapEncounters(map, false) { Arrival = arrival };
        return (world, owner, arrival);
    }

    /// <summary>A task's place, heading, phase (retail phase 0 runs phase 1's code in both tasks: tables 800707cc, 800708f4,
    /// 80070a50) and visibility against the oracle row.</summary>
    private static void Task(string what, int frame, JsonElement row, int x, int z, int heading, int state, bool hidden)
    {
        int phase = I(row, Phase) == 0 ? 1 : I(row, Phase);
        if (x != I(row, X) || z != I(row, Z) || heading != I(row, Heading) || state != phase || hidden != (I(row, Hidden) != 0))
            throw new Exception($"{what} frame {frame}: at {x},{z} heading {heading:x} state {state:x} hidden {hidden}, retail {row}.");
    }

    private static void Words(string what, int frame, XenoWorld world, JsonElement words, JsonElement saved)
    {
        for (int slot = 0; slot < 3; slot++)
        {
            for (int part = 0; part < 3; part++)
                if ((world.Variables.Read(WorldMapEncounters.GearWords + slot * 6 + part * 2, false) & 0xffff) != I(words[slot], part)) throw new Exception($"{what} frame {frame}: variable words of slot {slot} differ from retail {words[slot]}.");
            if (world.WorldMap.Saved[3 + slot] != I(saved, 3 + slot)) throw new Exception($"{what} frame {frame}: saved Gear heading of slot {slot} {world.WorldMap.Saved[3 + slot]:x} differs from retail {I(saved, 3 + slot):x}.");
        }
    }

    private static void TrailMatches(string what, int frame, WorldMapPartyTrail trail, JsonElement f)
    {
        var records = f.GetProperty("trail");
        if (trail.Cursor != f.GetProperty("cursor").GetInt32()) throw new Exception($"{what} frame {frame}: trail cursor {trail.Cursor}, retail {f.GetProperty("cursor")}.");
        for (int index = 0; index < trail.Length; index++)
        {
            var (x, z, heading) = trail.Record(index); var r = records[index];
            if (x != I(r, 0) || z != I(r, 1) || heading != I(r, 2)) throw new Exception($"{what} frame {frame}: trail record {index} ({x},{z},{heading:x}) differs from retail {r}.");
        }
    }

    private static int Foot(WorldMapPackage map, WorldMapControlRules rules, JsonElement c, ref int parked)
    {
        var (world, owner, place) = Start(map, c, false);
        owner.BeginFoot(world, place);
        var frames = c.GetProperty("frames"); var trail = owner.Trail!; int count = 0;
        // The init frame: tasks 4..6 parked at their words or hidden (8008c364), pose 3 (8008c28c); the ship parked.
        var first = frames[0]; var tasks = first.GetProperty("tasks");
        for (int slot = 0; slot < 3; slot++)
        {
            var row = tasks[3 + slot];
            if (I(row, Pose) != 3) throw new Exception($"Retail did not pose the parked Gear of slot {slot} as 3: {row}.");
            if (slot == 0) { var g = owner.ParkedGear ?? throw new Exception("No parked Gear task for slot 0."); Task("Parked Gear 4", 0, row, g.X, g.Z, g.Heading, g.State, g.Hidden); }
            else { var f = owner.ParkedFollower(slot) ?? throw new Exception($"No parked Gear task for slot {slot}."); Task($"Parked Gear {4 + slot}", 0, row, f.X, f.Z, f.Heading, f.State, f.Hidden); }
            parked++;
        }
        var ship = owner.Ship ?? throw new Exception("No parked Yggdrasil.");
        Task("Parked ship", 0, tasks[6], ship.X, ship.Z, ship.Heading, ship.State, false);
        Words("Foot init", 0, world, first.GetProperty("words"), first.GetProperty("saved"));
        TrailMatches("Foot init", 0, trail, first);
        // The arrival frame: the leader stands at the arrival place (the owner's first frame is no step).
        owner.Advance(world, place.X, place.Z, place.Heading, false);
        // The walk: the leader's places (task 1) on foot; the trail advances on every step (8008aa88); the members on foot
        // (tasks 2 and 3) stand on its records 0xf and 0x1f behind the cursor, the place 80075d4c hands their Gears.
        for (int frame = 1; frame < frames.GetArrayLength(); frame++)
        {
            var f = frames[frame]; var lead = f.GetProperty("tasks")[0];
            owner.Advance(world, I(lead, X), I(lead, Z), I(lead, Heading), false);
            TrailMatches("Foot walk", frame, trail, f);
            for (int slot = 1; slot < 3; slot++)
            {
                var member = f.GetProperty("tasks")[slot]; var (mx, mz, mh) = trail.Behind(rules.WalkerSpacing[slot - 1]);
                if (I(member, X) != mx || I(member, Z) != mz || I(member, Heading) != mh) throw new Exception($"Foot walk frame {frame}: party member {slot} (task {1 + slot}) {member} does not stand on trail record -{rules.WalkerSpacing[slot - 1]} ({mx},{mz},{mh:x}).");
            }
            for (int slot = 0; slot < 3; slot++) if (I(f.GetProperty("tasks")[3 + slot], Pose) != 3) throw new Exception($"Foot walk frame {frame}: retail Gear {4 + slot} left pose 3.");
            count++;
        }
        // L2+R2 (gate states are the owner's: no fade, no exit shown, no encounter due).
        var last = frames[frames.GetArrayLength() - 1].GetProperty("tasks")[0];
        owner.FadeFrames = 0;
        if (!owner.FootToggle(world, 3, false, I(last, X), I(last, Z))) throw new Exception("L2+R2 on foot did not seat the party.");
        var toggled = c.GetProperty("toggled"); var gear = owner.Gear ?? throw new Exception("The leader's Gear did not board.");
        var inGear = toggled.GetProperty("in_gear"); var copy = toggled.GetProperty("copy");
        for (int slot = 0; slot < 3; slot++)
        {
            if ((world.PartyRecord(slot)!.Mounted ? 1 : 0) != I(inGear, slot) || world.WorldMap.GearCopy[slot] != I(copy, slot)) throw new Exception($"L2+R2: slot {slot} in-Gear/copy differ from retail {inGear}/{copy}.");
            if ((world.Variables.Read(WorldMapEncounters.GearWords + slot * 6, false) & 0xffff) != I(toggled.GetProperty("words")[slot], 0)) throw new Exception($"L2+R2: slot {slot}'s field word differs from retail.");
        }
        if (world.WorldMap.TravelMode(true) != toggled.GetProperty("travel_mode").GetInt32()) throw new Exception("L2+R2: the travel mode differs.");
        var toggledTasks = toggled.GetProperty("tasks");
        Task("Boarded Gear 4", 0, toggledTasks[3], gear.X, gear.Z, gear.Heading, gear.State, gear.Hidden);
        for (int slot = 1; slot < 3; slot++) { var f = owner.Followers[slot - 1]!; Task($"Boarded Gear {4 + slot}", 0, toggledTasks[3 + slot], f.X, f.Z, f.Heading, f.State, f.Hidden); }
        // The Gears drive.
        var after = c.GetProperty("after"); int steps = 0, expected = 0;
        for (int frame = 0; frame < after.GetArrayLength(); frame++)
        {
            var f = after[frame];
            owner.AdvanceControl(world, f.GetProperty("held").GetInt32(), f.GetProperty("pressed").GetInt32(), 0, false);
            var t = f.GetProperty("tasks");
            Task("Gear 4", frame, t[3], gear.X, gear.Z, gear.Heading, gear.State, gear.Hidden);
            for (int slot = 1; slot < 3; slot++) { var g = owner.Followers[slot - 1]!; Task($"Gear {4 + slot}", frame, t[3 + slot], g.X, g.Z, g.Heading, g.State, g.Hidden); }
            TrailMatches("Gear drive", frame, trail, f);
            Words("Gear drive", frame, world, f.GetProperty("words"), f.GetProperty("saved"));
            expected += f.GetProperty("steps").GetInt32(); steps = gear.Steps;
            if (steps != expected) throw new Exception($"Gear drive frame {frame}: {steps} encounter steps, retail {expected}.");
            count++;
        }
        return count + 1;
    }

    private static int Reboard(WorldMapPackage map, WorldMapControlRules rules, JsonElement c, ref int boardFrame, ref int riseFrames)
    {
        var (world, owner, place) = Start(map, c, true);
        owner.BeginGears(world, place);
        var frames = c.GetProperty("frames"); var ship = owner.Ship ?? throw new Exception("No parked Yggdrasil."); var gear = owner.Gear!;
        var followers = new[] { owner.Followers[0]!, owner.Followers[1]! }; int count = 0, steps = 0;
        (int X, int Z, int Heading) before = (ship.X, ship.Z, ship.Heading); int boarded = -1;
        void Check(int frame, JsonElement f)
        {
            var t = f.GetProperty("tasks");
            if (owner.Gear != null || frame == boarded)
            {
                Task("Gear 4", frame, t[3], gear.X, gear.Z, gear.Heading, gear.State, gear.Hidden);
                for (int slot = 1; slot < 3; slot++) { var g = followers[slot - 1]; Task($"Gear {4 + slot}", frame, t[3 + slot], g.X, g.Z, g.Heading, g.State, g.Hidden); }
            }
            // Aboard the Gear tasks stay in phase 2, hidden, on the ship's place of the frame before (the owner keeps only
            // their saved words, checked below).
            else for (int slot = 0; slot < 3; slot++) Task($"Aboard Gear {4 + slot}", frame, t[3 + slot], before.X, before.Z, before.Heading, 2, true);
            var s = t[6]; int y = ship.Y;
            if (y - ship.Lift != map.GroundHeight(ship.X, ship.Z) && ship.State is 1 or 0xc) throw new Exception($"Ship frame {frame}: height {y} and lift {ship.Lift} disagree with the ground.");
            // The ship's height is compared once it has updated (the init frame stands it on the ground, 8008e2a0).
            if (frame > 0 && y != I(s, Y)) throw new Exception($"Ship frame {frame}: height {y} (lift {ship.Lift}), retail {s}.");
            Task("Ship", frame, s, ship.X, ship.Z, ship.Heading, ship.State, false);
            if (ship.Riders != I(s, Riders)) throw new Exception($"Ship frame {frame}: {ship.Riders} riders, retail {s}.");
            var cylinders = gear.Cylinders;
            if (cylinders.Hit != f.GetProperty("hit").GetInt32() || cylinders.Hit != 0 && cylinders.Owner != f.GetProperty("owner").GetInt32() || cylinders.Count != f.GetProperty("count").GetInt32())
                throw new Exception($"Frame {frame}: cylinders hit {cylinders.Hit} owner {cylinders.Owner} count {cylinders.Count}, retail {f.GetProperty("hit")} {f.GetProperty("owner")} {f.GetProperty("count")}.");
            bool mounted = world.PartyRecord(0)!.Mounted;
            if (world.WorldMap.Flags != f.GetProperty("flags").GetInt32() || world.WorldMap.TravelMode(mounted) != f.GetProperty("travel_mode").GetInt32()) throw new Exception($"Frame {frame}: flags {world.WorldMap.Flags:x4} travel mode {world.WorldMap.TravelMode(mounted)}, retail {f.GetProperty("flags")} {f.GetProperty("travel_mode")}.");
            var inGear = f.GetProperty("in_gear");
            for (int slot = 0; slot < 3; slot++) if ((world.PartyRecord(slot)!.Mounted ? 1 : 0) != I(inGear, slot)) throw new Exception($"Frame {frame}: in-Gear byte of slot {slot} differs.");
            var position = f.GetProperty("position");
            if (owner.X != I(position, 0) || owner.Z != I(position, 2)) throw new Exception($"Frame {frame}: party place {owner.X},{owner.Z}, retail {position}.");
            Words("Re-board", frame, world, f.GetProperty("words"), f.GetProperty("saved"));
        }
        Check(0, frames[0]);
        for (int frame = 1; frame < frames.GetArrayLength(); frame++)
        {
            var f = frames[frame]; before = (ship.X, ship.Z, ship.Heading);
            var happened = owner.AdvanceControl(world, f.GetProperty("held").GetInt32(), f.GetProperty("pressed").GetInt32(), 0, false);
            if (happened == WorldMapShipEvent.Boarded) boardFrame = boarded = frame;
            if (ship.State == 0xc) riseFrames++;
            Check(frame, f);
            if (owner.Gear != null) { steps += f.GetProperty("steps").GetInt32(); if (gear.Steps != steps) throw new Exception($"Re-board frame {frame}: {gear.Steps} encounter steps, retail {steps}."); }
            count++;
        }
        if (boardFrame < 0 || owner.Gear != null || !owner.Aboard || ship.State != 3) throw new Exception("The re-board did not end aboard in state 3.");
        return count + 1;
    }
}
