using System;
using System.IO;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>The typed Yggdrasil at sea (runtime/worldmap/WorldMapShip.cs, travel mode 5, states 3 and 4) against the
/// retail task 8008e190 / 8008e76c run by tests/validate_worldmap_sea.py --export-cases over configuration 4: every frame
/// the place, heading, state, spray countdown, shown exit and message, encounter step and the saved cells +0x182c/+0x1830/
/// +0x1832. The map is decoded from the installed Disc 1 files.</summary>
internal static class WorldMapSeaContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path)); var root = document.RootElement;
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var map = WorldMapPackage.Load(set, 1, root.GetProperty("configuration").GetInt32());
        var rules = map.Controls ?? throw new Exception("The map has no control rules.");
        int travelMode = root.GetProperty("travel_mode").GetInt32(), type = root.GetProperty("type").GetInt32();
        int cases = 0, frames = 0, sea = 0, sand = 0, transitions = 0, steps = 0;
        foreach (var expected in root.GetProperty("cases").EnumerateArray())
        {
            string name = expected.GetProperty("name").GetString()!; var start = expected.GetProperty("start");
            var travel = new WorldMapTravelState { Flags = (ushort)(0x4000 | type) };
            int heading = start.GetProperty("heading").GetInt32();
            var ship = new WorldMapShip(map, rules, travelMode, type, start.GetProperty("x").GetInt32(), start.GetProperty("z").GetInt32(), heading);
            if (ship.State != start.GetProperty("state").GetInt32()) throw new Exception($"{name}: the ship starts in state {ship.State}.");
            travel.YggdrasilHeading = (ushort)ship.Heading;
            int frame = 0, last = ship.State;
            foreach (var row in expected.GetProperty("frames").EnumerateArray())
            {
                int G(string key) => row.GetProperty(key).GetInt32();
                var happened = ship.Frame(G("held"), G("pressed"), 0, travel);
                string where = $"{name} frame {frame}";
                if (ship.X != G("x") || ship.Z != G("z") || ship.Heading != G("heading") || ship.State != G("state"))
                    throw new Exception($"{where}: ship ({ship.X},{ship.Z}) h{ship.Heading:x} state {ship.State}, retail ({G("x")},{G("z")}) h{G("heading"):x} state {G("state")}.");
                if (ship.State == 4 && ship.Spray != G("spray")) throw new Exception($"{where}: spray {ship.Spray}, retail {G("spray")}.");
                if (ship.ShownName != G("shown") || ship.Message != G("message")) throw new Exception($"{where}: shown {ship.ShownName} message {ship.Message}, retail {G("shown")} {G("message")}.");
                if ((ship.Stepped ? 1 : 0) != G("stepped")) throw new Exception($"{where}: encounter step {ship.Stepped}, retail {G("stepped")}.");
                if ((happened == WorldMapShipEvent.Bridge ? 1 : 0) != (G("bridge") != 0 ? 1 : 0)) throw new Exception($"{where}: bridge request {happened}, retail {G("bridge")}.");
                var saved = row.GetProperty("saved");
                if (travel.YggdrasilX != saved[0].GetInt32() || travel.YggdrasilZ != saved[2].GetInt32() || travel.YggdrasilHeading != saved[3].GetInt32())
                    throw new Exception($"{where}: saved cells {travel.YggdrasilX},{travel.YggdrasilZ} h{travel.YggdrasilHeading}, retail {saved}.");
                if (ship.State != last) transitions++;
                last = ship.State; if (ship.State == 4) sea++; else sand++; if (ship.Stepped) steps++;
                frame++; frames++;
            }
            cases++;
        }
        Console.WriteLine($"XENO_WORLDMAP_SEA_CONTRACT_PASS cases={cases} frames={frames} state4_frames={sea} state3_frames={sand} transitions={transitions} encounter_steps={steps} configuration={map.Configuration} travel_mode={travelMode}");
    }
}
