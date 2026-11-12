using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>The sea objects (runtime/worldmap/WorldMapSeaObjects.cs: the Thames 80087c6c / 80087fd0, the drifting object
/// 80088570 / 80088720 (its slot, fourteen instances and words +0x184c..+0x1856), the cylinders 8008bfd4
/// / 8008c040) beside the typed Yggdrasil at sea (WorldMapShip: cylinder test on every accepted step, the objects' exits
/// 8008e078) against the retail tasks run by tests/validate_worldmap_sea_objects.py --export-cases: per configuration and
/// script, every frame the ship's place, heading, state, shown name and message and object exit, the cylinder test's hit and
/// owner, the cylinder list and count, the Thames's whole task slot, its landmark instance and the four hanging from it, its
/// heading history, the campaign words +0x1844..+0x184a and its emitter calls.</summary>
internal static class WorldMapSeaObjectsContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var program = WorldMapProgram.Load(set.Disc(1));
        int cases = 0, frames = 0, hits = 0, exits = 0, calls = 0; var configurations = new System.Collections.Generic.SortedSet<int>();
        foreach (var expected in document.RootElement.EnumerateArray())
        {
            string name = expected.GetProperty("name").GetString()!; int configuration = expected.GetProperty("configuration").GetInt32(), progress = expected.GetProperty("progress").GetInt32();
            var map = WorldMapPackage.Load(set, 1, configuration, program); var rules = map.Controls ?? throw new Exception("The map has no control rules.");
            var instances = WorldMapLandmarkInstance.Place(map);
            var placed = expected.GetProperty("placed").EnumerateArray().Select(v => (ushort)v.GetInt32()).ToArray();
            var travel = new WorldMapTravelState { Flags = 0x4002, ThamesX = placed[0], ThamesZ = placed[1], ThamesRoute = placed[2], ThamesPlaced = placed[3] };
            var drifted = expected.GetProperty("drifted").EnumerateArray().Select(v => (ushort)v.GetInt32()).ToArray();
            (travel.DriftLowX, travel.DriftX, travel.DriftLowZ, travel.DriftZ, travel.DriftPlaced, travel.DriftScriptMark) = (drifted[0], drifted[1], drifted[2], drifted[3], drifted[4], drifted[5]);
            var cylinders = new WorldMapCylinders();
            var drift = new WorldMapDrift(map, 16);
            if (drift.Instance != expected.GetProperty("drift_instance").GetInt32()) throw new Exception($"{name}: drifting object instance {drift.Instance}.");
            var thames = new WorldMapThames(map, 15);
            if (thames.Instance != expected.GetProperty("instance").GetInt32()) throw new Exception($"{name}: Thames instance {thames.Instance}.");
            thames.Init(instances, travel, progress); drift.Init(instances, travel);
            var start = expected.GetProperty("start");
            var ship = new WorldMapShip(map, rules, 5, 2, start.GetProperty("x").GetInt32(), start.GetProperty("z").GetInt32(), start.GetProperty("heading").GetInt32()) { Cylinders = cylinders };
            travel.YggdrasilHeading = (ushort)ship.Heading;
            void Compare(string where, JsonElement row, bool calls)
            {
                var slot = Convert.FromHexString(row.GetProperty("thames").GetString()!);
                for (int offset = 0; offset < 0x80; offset++)
                    if (thames.Slot.Record[offset] != slot[offset] && offset is not (>= 0x18 and < 0x20)) throw new Exception($"{where}: Thames slot byte +{offset:x2} is {thames.Slot.Record[offset]:x2}, retail {slot[offset]:x2}.");
                var body = instances[thames.Instance]; var r = body.Rotation;
                int[] mine = [r.M00, r.M01, r.M02, r.M10, r.M11, r.M12, r.M20, r.M21, r.M22, body.X, body.Y, body.Z];
                int[] Ints(string key) => row.GetProperty(key).EnumerateArray().Select(v => v.GetInt32()).ToArray();
                if (!mine.SequenceEqual(Ints("instance"))) throw new Exception($"{where}: Thames instance [{string.Join(',', mine)}], retail [{string.Join(',', Ints("instance"))}].");
                int[] parents = Enumerable.Range(thames.Instance - 4, 5).Select(i => instances[i].Parent).ToArray();
                if (!parents.SequenceEqual(Ints("parents"))) throw new Exception($"{where}: parents [{string.Join(',', parents)}], retail [{string.Join(',', Ints("parents"))}].");
                if (!thames.Headings.Select(h => (int)h).SequenceEqual(Ints("headings"))) throw new Exception($"{where}: heading history differs.");
                int[] words = [travel.ThamesX, travel.ThamesZ, travel.ThamesRoute, travel.ThamesPlaced];
                if (!words.SequenceEqual(Ints("words"))) throw new Exception($"{where}: Thames words [{string.Join(',', words)}], retail [{string.Join(',', Ints("words"))}].");
                if (cylinders.Count != row.GetProperty("count").GetInt32() || cylinders.Hit != row.GetProperty("hit").GetInt32() || cylinders.Owner != row.GetProperty("owner").GetInt32())
                    throw new Exception($"{where}: cylinders count {cylinders.Count} hit {cylinders.Hit} owner {cylinders.Owner}, retail {row.GetProperty("count")} {row.GetProperty("hit")} {row.GetProperty("owner")}.");
                int index = 0;
                foreach (var entry in row.GetProperty("cylinders").EnumerateArray())
                {
                    var c = cylinders.Entries[index++]; var e = entry.EnumerateArray().Select(v => v.GetInt32()).ToArray();
                    if (c.Owner != e[0] || c.X != e[1] || c.Y != e[2] || c.Z != e[3] || c.Height != e[4] || c.Radius != e[5]) throw new Exception($"{where}: cylinder {index - 1} {c}, retail [{string.Join(',', e)}].");
                }
                var drifting = Convert.FromHexString(row.GetProperty("drift").GetString()!);
                for (int offset = 0; offset < 0x80; offset++)
                    if (drift.Slot.Record[offset] != drifting[offset] && offset is not (>= 0x18 and < 0x20)) throw new Exception($"{where}: drifting object slot byte +{offset:x2} is {drift.Slot.Record[offset]:x2}, retail {drifting[offset]:x2}.");
                int[] driftWords = [travel.DriftLowX, travel.DriftX, travel.DriftLowZ, travel.DriftZ, travel.DriftPlaced, travel.DriftScriptMark];
                if (!driftWords.SequenceEqual(Ints("drift_words"))) throw new Exception($"{where}: drift words [{string.Join(',', driftWords)}], retail [{string.Join(',', Ints("drift_words"))}].");
                int part = drift.Instance;
                foreach (var retail in row.GetProperty("drift_instances").EnumerateArray())
                {
                    var i = instances[part]; var q = i.Rotation;
                    int[] own = [q.M00, q.M01, q.M02, q.M10, q.M11, q.M12, q.M20, q.M21, q.M22, i.X, i.Y, i.Z, i.Parent];
                    var theirs = retail.EnumerateArray().Select(v => v.GetInt32()).ToArray();
                    if (!own.SequenceEqual(theirs)) throw new Exception($"{where}: drifting object instance {part} [{string.Join(',', own)}], retail [{string.Join(',', theirs)}].");
                    part++;
                }
                if (!calls) return;
                string Mine() => string.Join(' ', thames.Calls.Select(call => $"{call.Routine:x8}({string.Join(',', call.Arguments)})"));
                string Retail() => string.Join(' ', row.GetProperty("calls").EnumerateArray().Select(call => { var v = call.EnumerateArray().Select(x => x.GetInt64()).ToArray(); return $"{v[0]:x8}({string.Join(',', v.Skip(1))})"; }));
                if (Mine() != Retail()) throw new Exception($"{where}: calls [{Mine()}], retail [{Retail()}].");
            }
            Compare($"{name} init", expected.GetProperty("initial"), false);
            int frame = 0;
            foreach (var row in expected.GetProperty("frames").EnumerateArray())
            {
                int G(string key) => row.GetProperty(key).GetInt32();
                string where = $"{name} frame {frame}";
                ship.Frame(G("held"), G("pressed"), 0, travel);
                thames.Update(instances, travel, progress, cylinders); drift.Update(instances, travel, cylinders);
                if (ship.X != G("x") || ship.Z != G("z") || ship.Heading != G("heading") || ship.State != G("state"))
                    throw new Exception($"{where}: ship ({ship.X},{ship.Z}) h{ship.Heading:x} state {ship.State}, retail ({G("x")},{G("z")}) h{G("heading"):x} state {G("state")}.");
                if (ship.ShownName != G("shown") || ship.Message != G("message")) throw new Exception($"{where}: shown {ship.ShownName} message {ship.Message}, retail {G("shown")} {G("message")}.");
                uint record = row.GetProperty("exit_record").GetUInt32();
                bool objectExit = record is 0x8009b6c4 or 0x8009b6d4;
                if (objectExit != (ship.ObjectExit != null)) throw new Exception($"{where}: object exit {ship.ObjectExit}, retail record {record:x8}.");
                if ((ship.Stepped ? 1 : 0) != G("stepped")) throw new Exception($"{where}: encounter step {ship.Stepped}, retail {G("stepped")}.");
                Compare(where, row, true);
                if (cylinders.Hit != 0) hits++; if (objectExit) exits++; calls += thames.Calls.Count;
                frame++; frames++;
            }
            cases++; configurations.Add(configuration);
        }
        Console.WriteLine($"XENO_WORLDMAP_SEA_OBJECTS_PASS cases={cases} frames={frames} hit_frames={hits} object_exit_frames={exits} calls={calls} configurations={string.Join(',', configurations)}");
    }
}
