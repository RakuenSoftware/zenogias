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
        int frames = 0, parked = 0, boardFrame = -1, riseFrames = 0, cases = 0; var stats = new ScriptStats();
        foreach (var c in root.GetProperty("cases").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!; cases++;
            if (name == "foot") frames += Foot(map, rules, c, ref parked);
            else if (name == "reboard") frames += Reboard(map, rules, c, ref boardFrame, ref riseFrames);
            else if (c.TryGetProperty("steps", out _)) frames += Script(map, rules, c, stats);
            else throw new Exception("Unknown Gear case " + name);
        }
        Console.WriteLine($"XENO_WORLDMAP_GEAR_CONTRACT_PASS cases={cases} frames={frames} parked_checks={parked} board_frame={boardFrame} rise_frames={riseFrames}");
        Console.WriteLine($"XENO_WORLDMAP_PARTY_CONTRACT_PASS scripted={stats.Cases} steps={stats.Steps} leader_rows={stats.Leaders} member_rows={stats.Members} gear_rows={stats.Gears} ship_rows={stats.Ships} emitter_checks={stats.Emitters} refused={string.Join(',', stats.Refused)}");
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
        // The walk: the player task (task 1, WorldMapLeader) walks with the pad; the trail advances on every step (8008aa88);
        // the members on foot (tasks 2 and 3) stand on its records 0xf and 0x1f behind the cursor, the place 80075d4c hands
        // their Gears.
        var leader = owner.Leader ?? throw new Exception("No player task on foot.");
        for (int frame = 1; frame < frames.GetArrayLength(); frame++)
        {
            var f = frames[frame]; var lead = f.GetProperty("tasks")[0];
            owner.AdvanceFoot(world, f.GetProperty("held").GetInt32(), f.GetProperty("pressed").GetInt32(), 0, false);
            Task("Leader", frame, lead, leader.X, leader.Z, leader.Heading, leader.State, leader.Hidden);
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
        owner.FadeFrames = 0;
        if (!owner.FootToggle(world, 3, false, leader.X, leader.Z)) throw new Exception("L2+R2 on foot did not seat the party.");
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

    private sealed class ScriptStats { public int Cases, Steps, Members, Gears, Ships, Emitters, Leaders; public readonly System.Collections.Generic.List<string> Refused = new(); }

    /// <summary>A scripted case (tests/validate_worldmap_gears.py case()): the party per slot (ids, in-Gear bytes, Gears), the
    /// arrival's Begin (aboard, the leader riding, or the leader on foot), then every step: an on-foot frame runs
    /// <see cref="WorldMapEncounters.Advance"/> with the leader's retail place, a mover frame <see cref="WorldMapEncounters.AdvanceControl"/>;
    /// 'toggle' is L2+R2 after the frame (on foot <see cref="WorldMapEncounters.FootToggle"/>; riding, the frame's own
    /// dismount). Each step compares tasks 2..7, the in-Gear bytes and their copy, the variable words, the travel mode and
    /// flags, the cylinder list, landmark instances 1..3 and the emitter groups of the party tasks.</summary>
    private static int Script(WorldMapPackage map, WorldMapControlRules rules, JsonElement c, ScriptStats stats)
    {
        string name = c.GetProperty("name").GetString()!;
        var world = new XenoWorld(); var ids = c.GetProperty("ids"); var inGear = c.GetProperty("in_gear"); var gears = c.GetProperty("gears");
        var active = new System.Collections.Generic.List<int>(); int guest = -1;
        for (int slot = 0; slot < 3; slot++) { int id = I(ids, slot); if (id == 0xff) continue; if (id == XenoWorld.FieldGuest) { guest = active.Count; continue; } world.Roster.AddInactive(new CharacterState(id)); active.Add(id); }
        world.Roster.SetActive(active.ToArray());
        if (guest >= 0) world.RestoreGuest(true, guest);
        for (int slot = 0; slot < 3; slot++)
            if (world.PartyRecord(slot) is { } member)
            {
                int gear = gears.TryGetProperty(member.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var g) ? g.GetInt32() : 0xff;
                if (gear != 0xff) world.AssignGear(member, gear);
                member.Mounted = I(inGear, slot) != 0;
            }
        // The guest's Gear byte (campaign +0x26c + 0xa0 + 11 * 0xa4 = +0xa18, byte +0xa0 of Gear record 0, which no typed field
        // holds): the campaign's carried record keeps it.
        if (gears.TryGetProperty("11", out var guestByte))
        {
            const int at = XenoWorld.CharacterRecords + 0xa0 + XenoWorld.FieldGuest * XenoWorld.CharacterRecordSize;
            world.RecordCarried = new byte[XenoMemoryCard.RecordSize]; world.RecordCarried[at] = (byte)guestByte.GetInt32();
            if (world.CampaignByte(at) != guestByte.GetInt32()) throw new Exception("The guest's Gear byte is not the campaign's +0xa18.");
        }
        var words = c.GetProperty("words");
        for (int slot = 0; slot < 3; slot++) for (int part = 0; part < 3; part++) world.Variables.Write(WorldMapEncounters.GearWords + slot * 6 + part * 2, I(words[slot], part));
        var ygg = c.GetProperty("yggdrasil"); var travel = world.WorldMap;
        travel.Flags = (ushort)c.GetProperty("flags").GetInt32(); travel.YggdrasilX = (ushort)I(ygg, 0); travel.YggdrasilY = (ushort)I(ygg, 1); travel.YggdrasilZ = (ushort)I(ygg, 2); travel.YggdrasilHeading = (ushort)I(ygg, 3);
        var headings = c.GetProperty("gear_headings"); for (int slot = 0; slot < 3; slot++) travel.Saved[3 + slot] = (ushort)I(headings, slot);
        var place = c.GetProperty("place");
        var arrival = new WorldMapArrivalPlace(I(place, 0), 0, I(place, 1), c.GetProperty("heading").GetInt32(), WorldMapArrivalSource.SavedPlace);
        // 80073300 at the entry: the saved place the members' inits read (+0x1820..+0x1824) is the arrival's here.
        // 8008a4e0..8008a514 (task 1's init, before tasks 2 and 3): its place and heading; on foot the place is the arrival's,
        // riding or aboard it is still the cleared origin.
        if (c.GetProperty("travel_mode").GetInt32() < 4 && I(inGear, 0) == 0) { travel.Saved[0] = (ushort)(I(place, 0) >> 12); travel.Saved[1] = (ushort)(I(place, 1) >> 12); }
        travel.Saved[2] = (ushort)c.GetProperty("heading").GetInt32();
        var owner = new WorldMapEncounters(map, false) { Arrival = arrival };
        owner.StartEffects(1);
        int mode = c.GetProperty("travel_mode").GetInt32();
        if (mode >= 4) owner.BeginShip(world, arrival);
        else if (I(inGear, 0) != 0) owner.BeginGears(world, arrival);
        else owner.BeginFoot(world, arrival);
        if (owner.TravelMode != mode) throw new Exception($"{name}: travel mode {owner.TravelMode}, retail {mode}.");
        var steps = c.GetProperty("steps"); stats.Cases++;
        var emitters = new System.Collections.Generic.Dictionary<int, bool>();
        int[] groups = [0x2c, 0x2d, 0x2e, 0x2f, 0x30, 0x31, 5, 6, 7];
        for (int index = 0; index < steps.GetArrayLength(); index++)
        {
            var f = steps[index]; string kind = f.GetProperty("kind").GetString()!;
            bool nextToggle = index + 1 < steps.GetArrayLength() && steps[index + 1].GetProperty("kind").GetString() == "toggle", ridingBefore = owner.Gear != null;
            try
            {
                if (kind == "frame")
                {
                    int held = f.GetProperty("held").GetInt32(), pressed = f.GetProperty("pressed").GetInt32();
                    if (nextToggle) owner.FadeFrames = 0;
                    if (owner.Gear != null || owner.Ship is { State: not (0 or 1) } || owner.Ship is { Wait: > 0 } || owner.Stranded) owner.AdvanceControl(world, held, pressed, 0, false);
                    else owner.AdvanceFoot(world, held, pressed, 0, false);
                }
                else if (kind == "message")
                {
                    // 80097770 before the frame, as the case's sender calls it; then the frame.
                    var m = f.GetProperty("message"); int task = I(m, 0), message = I(m, 1);
                    bool taken = task is 2 or 3 ? owner.Members[task - 2]!.Send(message) : throw new Exception($"{name}: message to task {task}.");
                    if (taken != (I(m, 2) != 0)) throw new Exception($"{name} step {index}: message {message} to task {task} taken {taken}, retail {m}.");
                    if (owner.Gear != null) owner.AdvanceControl(world, 0, 0, 0, false); else owner.AdvanceFoot(world, 0, 0, 0, false);
                }
                else if (kind == "resume") owner.ResumeTasks();
                else if (kind == "toggle" && owner.Gear == null)
                {
                    var lead = owner.Leader ?? throw new Exception($"{name}: L2+R2 on foot with no player task."); owner.FadeFrames = 0;
                    owner.FootToggle(world, 3, false, lead.X, lead.Z);
                }
            }
            catch (NotSupportedException refused)
            {
                // A precise refusal ends the case where the retail state is not converted; it must be one the case expects.
                if (!name.StartsWith("reboard_type3", StringComparison.Ordinal)) throw;
                stats.Refused.Add($"{name}@{index}:{refused.Message[..Math.Min(40, refused.Message.Length)]}");
                break;
            }
            foreach (var call in f.GetProperty("calls").EnumerateArray())
            {
                long routine = call[0].GetInt64(); int group = call[1].GetInt32();
                if (Array.IndexOf(groups, group) < 0) continue;
                if (routine == 0x80089160) emitters[group] = true; else if (routine == 0x800894c8) emitters[group] = false;
            }
            if (kind == "frame" && nextToggle && ridingBefore) continue;   // riding: the toggle row checks the frame
            Compare(name, index, f, world, owner, rules, map, stats);
            foreach (var (group, on) in emitters)
            {
                bool live = (owner.Effects!.Emitters[group * WorldMapEffects.GroupSize * WorldMapEffects.EmitterSize + 0x4f] & 0x80) != 0;
                if (live != on) throw new Exception($"{name} step {index}: emitter group {group:x} is {(live ? "on" : "off")}, retail {(on ? "started" : "stopped")} it.");
                stats.Emitters++;
            }
            stats.Steps++;
        }
        return steps.GetArrayLength();
    }

    private static void Compare(string name, int index, JsonElement f, XenoWorld world, WorldMapEncounters owner, WorldMapControlRules rules, WorldMapPackage map, ScriptStats stats)
    {
        var t = f.GetProperty("tasks"); string at = $"{name} step {index}";
        bool aboardNow = owner.Gear == null && (owner.Ship is { State: not (0 or 1) } || owner.Stranded || owner.Ship is { Wait: > 0 });
        if (owner.Leader is { } leader && owner.Gear == null && !aboardNow)
        {
            Task($"{at} leader", index, t[0], leader.X, leader.Z, leader.Heading, leader.State, leader.Hidden);
            if (I(t[0], Pose) != leader.Pose) throw new Exception($"{at}: leader pose {leader.Pose}, retail {t[0]}.");
            stats.Leaders++;
        }
        for (int slot = 1; slot < 3; slot++)
        {
            var row = t[slot]; var member = owner.Members[slot - 1];
            if (I(row, 0) == 3) { if (member != null) throw new Exception($"{at}: member task {1 + slot} lives, retail ended it."); continue; }
            if (member == null) throw new Exception($"{at}: no member task {1 + slot}, retail {row}.");
            Task($"{at} member {1 + slot}", index, row, member.X, member.Z, member.Heading & 0xffff, member.State, member.Hidden);
            if (I(row, Pose) != member.Pose) throw new Exception($"{at}: member {1 + slot} pose {member.Pose}, retail {row}.");
            stats.Members++;
        }
        bool aboard = owner.Gear == null && (owner.Ship is { State: not (0 or 1) } || owner.Stranded || owner.Ship is { Wait: > 0 });
        for (int slot = 0; slot < 3 && !aboard; slot++)
        {
            var row = t[3 + slot];
            (int X, int Z, int H, int State, bool Hidden, int Pose)? task = slot == 0
                ? (owner.Gear ?? owner.ParkedGear) is { } g ? (g.X, g.Z, g.Heading, g.State, g.Hidden, g.Pose) : null
                : owner.GearTask(slot) is { } p ? (p.X, p.Z, p.Heading, p.State, p.Hidden, p.Pose) : null;
            if (I(row, 0) == 3) { if (task != null) throw new Exception($"{at}: Gear task {4 + slot} lives, retail ended it."); continue; }
            if (task is not { } k) throw new Exception($"{at}: no Gear task {4 + slot}, retail {row}.");
            // The descent's message 3 (8008f904..8008f974) waits in +4 until the task's next update; the owner starts the task in
            // phase 0x30 at once, so that row is retail's phase 2 still.
            if (k.State == 0x30) { if (I(row, 11) != 3 || I(row, Phase) != 2) throw new Exception($"{at}: Gear {4 + slot} starts its walk-out, retail {row} has no message 3."); continue; }
            Task($"{at} Gear {4 + slot}", index, row, k.X, k.Z, k.H & 0xffff, k.State, k.Hidden);
            if ((slot > 0 || !EncountersInGear(world, 0)) && I(row, Pose) != k.Pose) throw new Exception($"{at}: Gear {4 + slot} pose {k.Pose}, retail {row}.");
            stats.Gears++;
        }
        if (owner.Ship is { } ship)
        {
            var s = t[6];
            Task($"{at} ship", index, s, ship.X, ship.Z, ship.Heading, ship.State, false);
            if (index > 0 && ship.Y != I(s, Y)) throw new Exception($"{at}: ship height {ship.Y}, retail {s}.");
            if (ship.Riders != I(s, Riders)) throw new Exception($"{at}: ship riders {ship.Riders}, retail {s}.");
            var parts = f.GetProperty("parts");
            for (int part = 0; part < 3; part++) if ((I(parts, part) != 0) != ship.PartsHidden) throw new Exception($"{at}: landmark instance {part + 1} hidden {ship.PartsHidden}, retail {parts}.");
            // Aboard with no object task the owner keeps no list: retail's is empty then.
            var cylinders = ship.Cylinders ?? new WorldMapCylinders();
            if (cylinders.Count != f.GetProperty("count").GetInt32() || cylinders.Hit != f.GetProperty("hit").GetInt32() || cylinders.Hit != 0 && cylinders.Owner != f.GetProperty("owner").GetInt32())
                throw new Exception($"{at}: cylinders count {cylinders.Count} hit {cylinders.Hit} owner {cylinders.Owner}, retail {f.GetProperty("count")} {f.GetProperty("hit")} {f.GetProperty("owner")}.");
            stats.Ships++;
        }
        var bytes = f.GetProperty("in_gear"); var copy = f.GetProperty("copy");
        for (int slot = 0; slot < 3; slot++)
            if ((WorldMapEncounters.InGear(world, slot) ? 1 : 0) != I(bytes, slot) || world.WorldMap.GearCopy[slot] != I(copy, slot)) throw new Exception($"{at}: in-Gear bytes / copy of slot {slot} differ from retail {bytes} / {copy}.");
        if (owner.TravelMode != f.GetProperty("travel_mode").GetInt32() || world.WorldMap.Flags != f.GetProperty("flags").GetInt32()) throw new Exception($"{at}: travel mode {owner.TravelMode} flags {world.WorldMap.Flags:x4}, retail {f.GetProperty("travel_mode")} {f.GetProperty("flags")}.");
        Words(at, index, world, f.GetProperty("words"), f.GetProperty("saved"));
    }

    private static bool EncountersInGear(XenoWorld world, int slot) => WorldMapEncounters.InGear(world, slot);
}
