// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>The Yggdrasil's dock and surfacing (WorldMapShip states 0x20..0x26 / 0x40 through WorldMapEncounters.BeginShip /
/// AdvanceControl) and its scripted arrival modes 4 and 5 (WorldMapYggdrasil states 0x30..0x39 through BeginDeparture /
/// AdvanceDeparture), with the camera tasks (slots 8..10, CameraFrame) and the map's draw clock, against
/// tests/validate_worldmap_ship_sequences.py --export-cases: every frame the ship's place, height, heading, state and +0x22,
/// landmark instance 0 and 1..3 hidden, the saved Yggdrasil cells, the camera record and tasks, the ship's emitter, music and
/// sound calls, and the leave (8009bbc4 with field / entry, or the dock's 8009d7cc = 0 through the record 8009d7d8).</summary>
internal static class WorldMapShipSequenceContracts
{
    private static int I(JsonElement row, int index) => row[index].GetInt32();

    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path)); var root = document.RootElement;
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var maps = new System.Collections.Generic.Dictionary<int, WorldMapPackage>();
        int cases = 0, frames = 0, calls = 0, cameras = 0, refused = 0; var names = new System.Collections.Generic.List<string>();
        foreach (var c in root.GetProperty("cases").EnumerateArray())
        {
            int configuration = c.TryGetProperty("configuration", out var own) ? own.GetInt32() : root.GetProperty("configuration").GetInt32();
            if (!maps.TryGetValue(configuration, out var map)) maps[configuration] = map = WorldMapPackage.Load(set, 1, configuration);
            var (f, k, r, m) = Case(map, c); frames += f; calls += k; refused += r; cameras += m; cases++; names.Add(c.GetProperty("name").GetString()!);
        }
        WorldMapPartsContracts.Report();
        Console.WriteLine($"XENO_WORLDMAP_SHIP_SEQUENCES_PASS cases={cases} frames={frames} camera_rows={cameras} object_rows={_objectRows} ship_calls={calls} refused={refused} names={string.Join(',', names)}");
    }

    private static (int Frames, int Calls, int Refused, int Cameras) Case(WorldMapPackage map, JsonElement c)
    {
        string name = c.GetProperty("name").GetString()!; int mode = c.GetProperty("arrival_mode").GetInt32();
        var world = new XenoWorld(); var ids = c.GetProperty("ids"); var members = new int[3];
        for (int slot = 0; slot < 3; slot++) { members[slot] = I(ids, slot); world.Roster.AddInactive(new CharacterState(members[slot])); }
        world.Roster.SetActive(members);
        for (int slot = 0; slot < 3; slot++) { var member = world.PartyRecord(slot)!; world.AssignGear(member, member.Id); member.Mounted = false; }
        // The story progress the object tasks read (8006ef64); a case without objects leaves it 0.
        if (c.TryGetProperty("progress", out var progress)) world.Variables.Write(0, progress.GetInt32());
        var words = c.GetProperty("words");
        for (int slot = 0; slot < 3; slot++) for (int part = 0; part < 3; part++) world.Variables.Write(WorldMapEncounters.GearWords + slot * 6 + part * 2, I(words[slot], part));
        var ygg = c.GetProperty("yggdrasil"); var travel = world.WorldMap;
        travel.Flags = (ushort)c.GetProperty("flags").GetInt32(); travel.YggdrasilX = (ushort)I(ygg, 0); travel.YggdrasilY = (ushort)I(ygg, 1); travel.YggdrasilZ = (ushort)I(ygg, 2); travel.YggdrasilHeading = (ushort)I(ygg, 3);
        int heading = c.GetProperty("heading").GetInt32(), travelMode = c.GetProperty("travel_mode").GetInt32();
        if (travel.TravelMode(false) != travelMode) throw new Exception($"{name}: the flags give travel mode {travel.TravelMode(false)}, retail {travelMode}.");
        travel.Saved[2] = (ushort)heading;
        var place = c.GetProperty("place");
        // Travel mode 7: the arrival's height 8009c5b0 (8008e388).
        int? placeY = c.TryGetProperty("place_y", out var py) ? py.GetInt32() : 0;
        var arrival = new WorldMapArrivalPlace(I(place, 0), placeY, I(place, 1), heading, WorldMapArrivalSource.SavedPlace);
        var owner = new WorldMapEncounters(map, false) { Arrival = arrival };
        owner.StartEffects(1);
        bool scripted = mode is 3 or 4 or 5;
        if (scripted) owner.BeginDeparture(world, mode, arrival); else owner.BeginShip(world, arrival, mode);
        owner.StartCamera(travelMode, heading);
        int frames = 0, calls = 0, refused = 0, cameras = 0, objects = 0; bool left = false;
        var steps = c.GetProperty("steps");
        for (int index = 0; index < steps.GetArrayLength(); index++)
        {
            var f = steps[index]; string at = $"{name} step {index}";
            int held = f.GetProperty("held").GetInt32(), pressed = f.GetProperty("pressed").GetInt32();
            bool done = false;
            try
            {
                if (index > 0)
                {
                    if (scripted) done = owner.AdvanceDeparture(world);
                    else owner.AdvanceControl(world, held, pressed, owner.Camera!.Yaw & 0xfff, false);
                    owner.CameraFrame(held, heading);
                }
                // 80071b44: the draw task's clock after the movers and the camera.
                owner.Surface.Advance();
            }
            catch (Exception error) { throw new Exception($"{at}: {error.Message}", error); }
            var t = f.GetProperty("tasks")[6]; var leave = f.GetProperty("leave");
            int x, y, z, h, state; bool hull, parts; string own;
            if (scripted)
            {
                var ship = owner.Departure!;
                (x, y, z, h, state, hull, parts) = (ship.X, ship.Y ?? int.MinValue, ship.Z, ship.Heading, ship.State, false, ship.PartsHidden);
                if (index > 0 && ship.State is 0x32 or >= 0x34 && (short)ship.Timer != I(f.GetProperty("ship_words"), 0))
                    throw new Exception($"{at}: +0x22 {ship.Timer}, retail {f.GetProperty("ship_words")}.");
                own = string.Join(' ', ship.Calls.Select(Call));
                if (index > 0 && done != (I(leave, 0) == 1 && !left)) throw new Exception($"{at}: named its field {done}, retail {leave}.");
                if (done && (ship.Departure.Field != I(leave, 1) || ship.Departure.Entry != I(leave, 2))) throw new Exception($"{at}: leaves to {ship.Departure.Field}:{ship.Departure.Entry}, retail {leave}.");
                left |= done;
            }
            else
            {
                var ship = owner.Ship!;
                (x, y, z, h, state, hull, parts) = (ship.X, ship.Y, ship.Z, ship.Heading, ship.State, ship.HullHidden, ship.PartsHidden);
                own = string.Join(' ', ship.Calls.Select(Call).Concat(ship.MusicCalls.Select(m => m.Routine == WorldMapShip.MusicVolume ? $"{m.Routine:x8}({m.A},{m.B})" : $"{m.Routine:x8}({m.A})")));
                refused += ship.Refused.Count;
                if (ship.Refused.Count > 0) throw new Exception($"{at}: refused {string.Join(';', ship.Refused)}.");
                // 8008faac after state 0x22: the loop's exit code 8009d7cc = 0 (the sandbox leaves it 0 throughout: the dock's leave
                // is the state 0x40 with the record the circle pressed in).
                if (ship.Docked != (state == 0x40)) throw new Exception($"{at}: docked {ship.Docked} in state {state:x}.");
                if (ship.Docked && (ship.DockExit is not { } exit || exit.Field != I(f.GetProperty("exit"), 0) || exit.Entry != I(f.GetProperty("exit"), 1)))
                    throw new Exception($"{at}: the dock leaves through {ship.DockExit}, retail record {f.GetProperty("exit")}.");
            }
            int phase = I(t, 1) == 0 ? 1 : I(t, 1);
            if (x != I(t, 4) || z != I(t, 6) || (h & 0xffff) != I(t, 7) || state != phase || y != I(t, 5))
                throw new Exception($"{at}: ship ({x},{y},{z}) h{h:x} state {state:x}, retail {t}.");
            if (hull != (f.GetProperty("hull").GetInt32() != 0) || f.GetProperty("parts").EnumerateArray().Any(p => (p.GetInt32() != 0) != parts))
                throw new Exception($"{at}: hull hidden {hull} parts {parts}, retail {f.GetProperty("hull")} {f.GetProperty("parts")}.");
            var saved = f.GetProperty("yggdrasil");
            int[] mine = [travel.YggdrasilX, travel.YggdrasilY, travel.YggdrasilZ, travel.YggdrasilHeading];
            if (!Enumerable.Range(0, 4).All(i => mine[i] == I(saved, i))) throw new Exception($"{at}: saved Yggdrasil [{string.Join(',', mine)}], retail {saved}.");
            // The object tasks' states (slots 15..), when the case runs them.
            var states = f.GetProperty("object_states");
            if (states.GetArrayLength() > 0)
            {
                var tasks = owner.SeaObjects?.Tasks ?? throw new Exception($"{at}: retail runs object tasks, the owner none.");
                if (tasks.Count != states.GetArrayLength() || Enumerable.Range(0, tasks.Count).Any(i => tasks[i].Slot.State != I(states, i)))
                    throw new Exception($"{at}: object states [{string.Join(',', tasks.Select(task => task.Slot.State))}], retail {states}.");
                objects++;
            }
            if (index > 0)
            {
                string Retail(JsonElement call) => $"{call[0].GetInt64():x8}({string.Join(',', call.EnumerateArray().Skip(1).Select(v => v.GetInt64()))})";
                int[] groups = [0, 1, 2, 3, 4, 0x2b, 0x3c, 0x3d, 0x3e, 0x3f];
                var retail = string.Join(' ', f.GetProperty("calls").EnumerateArray().Where(call => call[0].GetInt64() is 0x80089160 or 0x800894c8 && Array.IndexOf(groups, call[1].GetInt32()) >= 0 || call[0].GetInt64() is 0x8003a89c or 0x800767d4 or 0x80039e60).Select(Retail));
                if (own != retail) throw new Exception($"{at}: ship calls [{own}], retail [{retail}].");
                calls += own.Length == 0 ? 0 : own.Count(ch => ch == ' ') + 1;
                Camera(at, f, owner); cameras++;
            }
            frames++;
        }
        if (scripted ? !left : owner.Ship!.State is not (3 or 4 or 0x40)) throw new Exception($"{name}: the sequence did not end.");
        _objectRows += objects;
        return (frames, calls, refused, cameras);
    }

    private static int _objectRows;
    private static string Call(WorldMapCutsceneCall call) => $"{call.Routine:x8}({string.Join(',', call.Arguments)})";

    /// <summary>The camera record and tasks (8009bd38 pitch / yaw / roll, 8009d3f0; slots 9 and 10's state and message, slot 10's
    /// step and wanted distance / pitch and pitch, slot 9's place) and slot 8.</summary>
    private static void Camera(string at, JsonElement f, WorldMapEncounters owner)
    {
        var camera = owner.Camera!; var words = f.GetProperty("camera"); var tasks = f.GetProperty("camera_tasks");
        int[] own = [camera.Pitch, camera.Yaw, camera.Roll, camera.Distance, camera.WorldState, camera.WorldMessage, camera.CameraState, camera.CameraMessage,
            camera.Index, camera.WantedDistance, camera.WantedPitch, camera.PitchAccumulated, camera.Place[0], camera.Place[1], camera.Place[2]];
        int[] retail = [I(words, 0), I(words, 1), I(words, 2), I(words, 3), I(tasks, 0), I(tasks, 1), I(tasks, 2), I(tasks, 3), I(tasks, 6), I(tasks, 7), I(tasks, 8), I(tasks, 9), I(tasks, 10), I(tasks, 11), I(tasks, 12)];
        if (!own.AsSpan().SequenceEqual(retail)) throw new Exception($"{at}: camera [{string.Join(',', own)}], retail [{string.Join(',', retail)}].");
        var parts = f.GetProperty("spin"); var p = owner.ShipParts!;
        int[] ownParts = [p.State, p.Message, p.AngleTwo, p.AngleThree, p.SpeedTwo, p.SpeedThree];
        if (!Enumerable.Range(0, 6).All(i => ownParts[i] == I(parts, i))) throw new Exception($"{at}: slot 8 [{string.Join(',', ownParts)}], retail {parts}.");
        // Slot 11 and the landmark draw's matrices of instances 0, 2 and 3 (WorldMapPartsContracts).
        WorldMapPartsContracts.Check(at, f, owner);
    }
}
