// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>The typed Yggdrasil and map Gear control (runtime/worldmap/WorldMapMover.cs, WorldMapShip.cs) against the
/// retail routines run by tests/validate_worldmap_travel.py --export-cases: the mover 80095414, the disembark search
/// 8008e0f0, the pad reads 80090e14 / 80090c68, the exit test 80094238, the ship's turn 8008ef80, and a whole drive from
/// Bart's Lair (entry 9) to the Bledavik exit (101:0) in the sand cruiser and the Gear.</summary>
internal static class WorldMapControlContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path)); var root = document.RootElement;
        // The map is decoded from the installed Disc 1 files; the oracle's own package (converted by the old pipeline from
        // the same disc) is only its record of which configuration it ran.
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var map = WorldMapPackage.Load(set, 1, root.GetProperty("package").GetProperty("configuration").GetInt32());
        var rules = map.Controls ?? throw new Exception("The exported package has no control rules.");
        int I(JsonElement row, int index) => row[index].GetInt32();
        int moves = 0, refused = 0;
        foreach (var row in root.GetProperty("moves").EnumerateArray())
        {
            int result = WorldMapMover.Move(map, I(row, 0), I(row, 1), I(row, 2), I(row, 3), I(row, 4), I(row, 5), out int x, out int z);
            if (result != I(row, 6) || x != I(row, 7) || z != I(row, 8)) throw new Exception($"Mover case {moves} ({row}) gave {result} {x} {z}.");
            moves++; if (result == 0) refused++;
        }
        int searches = 0;
        foreach (var row in root.GetProperty("searches").EnumerateArray())
        {
            int found = WorldMapShip.DisembarkSearch(map, rules, I(row, 0), I(row, 1));
            if (found != I(row, 2)) throw new Exception($"Disembark search {row} gave {found}.");
            searches++;
        }
        int pads = 0;
        foreach (var row in root.GetProperty("pads").EnumerateArray())
        {
            bool isGear = I(row, 0) != 0; int heading = I(row, 4);
            rules.Steer(I(row, 1), I(row, 3), ref heading, out int vx, out int vz);
            bool request; int result = isGear ? WorldMapGear.Input(I(row, 2), I(row, 5), I(row, 6), false, out request) : WorldMapShip.Input(I(row, 2), I(row, 5), I(row, 6), out request);
            // The retail task keeps its last velocity when no direction is held; the sandbox record starts at zero.
            if (result != I(row, 7) || (heading & 0xffff) != I(row, 8) || vx != I(row, 9) || vz != I(row, 10) || (request ? 1 : 0) != I(row, 11)) throw new Exception($"Pad case {row} gave {result} {heading} {vx} {vz} {request}.");
            pads++;
        }
        int exits = 0;
        foreach (var row in root.GetProperty("exits").EnumerateArray())
        {
            var (shown, message, recordIndex) = map.ExitShown(I(row, 0), I(row, 1), I(row, 2));
            if (shown != I(row, 3) || message != I(row, 4) || recordIndex != I(row, 5)) throw new Exception($"Exit case {row} gave {shown} {message} {recordIndex}.");
            exits++;
        }
        int turns = 0;
        foreach (var row in root.GetProperty("turns").EnumerateArray())
        {
            if (WorldMapShip.Turn(I(row, 0), I(row, 1), rules.ShipTurn) != I(row, 2)) throw new Exception($"Turn case {row} differs.");
            turns++;
        }
        // The drive.
        var drive = root.GetProperty("drive"); var start = drive.GetProperty("start"); int camera = drive.GetProperty("camera").GetInt32();
        var travel = new WorldMapTravelState { Flags = 0x4001 };
        var ship = new WorldMapShip(map, rules, travel.TravelMode(false), travel.YggdrasilType, I(start, 0) << 12, I(start, 1) << 12, I(start, 2));
        int frame = 0; var surface = new WorldMapSurfaceClock(map.Program);
        foreach (var row in drive.GetProperty("frames").EnumerateArray())
        {
            var happened = ship.Frame(I(row, 0), I(row, 1), camera, surface, travel); surface.Advance();
            if (ship.X != I(row, 2) || ship.Z != I(row, 3) || ship.State != I(row, 5) || I(row, 5) == 3 && (ship.Heading != I(row, 4) || ship.ShownName != I(row, 6) || ship.Message != I(row, 7) || ship.Record != I(row, 8)) || happened != WorldMapShipEvent.None)
                throw new Exception($"Drive frame {frame} {row}: ship at {ship.X},{ship.Z} heading {ship.Heading} state {ship.State:x} shown {ship.ShownName} event {happened}.");
            frame++;
        }
        if (ship.DisembarkHeading != drive.GetProperty("disembark").GetInt32()) throw new Exception("The disembark heading differs.");
        int descent = 0; WorldMapShipEvent ended;
        do { ended = ship.Frame(0, 0, camera, surface, travel); surface.Advance(); descent++; } while (ended == WorldMapShipEvent.None && descent < 1000);
        if (ended != WorldMapShipEvent.Disembarked || descent != drive.GetProperty("descent").GetInt32() || ship.State != 1 || travel.Flags != 0x0001 || travel.TravelMode(true) != 2)
            throw new Exception($"The disembark ended {ended} after {descent} frames, state {ship.State}, flags {travel.Flags:x4}.");
        var trail = new WorldMapPartyTrail(rules, 0, 0, 0);
        // 8008f90c..8008f974: message 3 to the Gear tasks aboard, taken at their next update.
        var gear = WorldMapGear.Aboard(map, rules, ship, trail); gear.SendDescent(); int gearFrame = 0, steps = 0; bool confirm = false;
        var followers = new[] { WorldMapGearFollower.Aboard(rules, ship, trail, 5, null), WorldMapGearFollower.Aboard(rules, ship, trail, 6, null) };
        foreach (var row in drive.GetProperty("gear").EnumerateArray())
        {
            bool stepped = gear.Frame(I(row, 0), I(row, 1), camera, travel, out confirm);
            int expected = I(row, 5);
            if (gear.X != I(row, 2) || gear.Z != I(row, 3) || expected == 0x32 && gear.State != 1 || expected == 1 && (gear.Heading != I(row, 4) || gear.ShownName != I(row, 6) || gear.Message != I(row, 7) || gear.Record != I(row, 8) || stepped != (I(row, 9) != 0)) || confirm)
                throw new Exception($"Gear frame {gearFrame} {row}: at {gear.X},{gear.Z} heading {gear.Heading} state {gear.State:x} shown {gear.ShownName} stepped {stepped}.");
            if (stepped) steps++;
            for (int index = 0; index < 2; index++)
            {
                var follower = followers[index]; follower.Frame(travel);
                if (follower.X != I(row, 10 + index * 3) || follower.Z != I(row, 11 + index * 3) || follower.State != I(row, 12 + index * 3))
                    throw new Exception($"Party Gear {5 + index} frame {gearFrame}: at {follower.X},{follower.Z} state {follower.State:x}, expected {row}.");
            }
            gearFrame++;
        }
        gear.Frame(0, 0x20, camera, travel, out confirm);
        var exit = drive.GetProperty("exit"); var record = map.ExitGroups[1][gear.Record];
        if (!confirm || gear.Record != exit.GetProperty("record").GetInt32() || record.Field != exit.GetProperty("field").GetInt32() || record.Entry != exit.GetProperty("entry").GetInt32() || gear.TravelMode != 2)
            throw new Exception("The Gear did not confirm the Bledavik exit.");
        Console.WriteLine($"XENO_WORLDMAP_CONTROL_PASS moves={moves} refused={refused} searches={searches} pads={pads} exits={exits} turns={turns} ship_frames={frame} disembark={ship.DisembarkHeading:x} descent={descent} gear_frames={gearFrame} gear_steps={steps} followers={followers[0].X >> 12},{followers[0].Z >> 12}/{followers[1].X >> 12},{followers[1].Z >> 12} exit={record.Field}:{record.Entry} flags={travel.Flags:x4} travel_mode={gear.TravelMode}");
    }
}
