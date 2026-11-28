// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>The normal ship's Triangle request through the production mover/encounter owner, compared with
/// 80071890..8007197c run over the original program. These are isolated module fixtures, not earned route states.</summary>
internal static class WorldMapBridgeContracts
{
    public static void Run(string casesPath, string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        var map = WorldMapPackage.Load(disc, 2);
        using var data = JsonDocument.Parse(File.ReadAllText(casesPath));
        var row = Convert.FromHexString(data.RootElement.GetProperty("record").GetString()!);
        int field = row[8] | row[9] << 8, entry = row[10] | row[11] << 8;
        if (map.Program.BridgeReturn != (field, entry)) throw new Exception("The native bridge destination record differs.");
        int count = 0, accepted = 0;
        foreach (var c in data.RootElement.GetProperty("cases").EnumerateArray())
        {
            // Mode4 is the first ordinary sand-cruiser context. Native cases additionally qualify the loop's4..7 gate.
            if (c.GetProperty("mode").GetInt32() != 4) continue;
            var (world, owner) = Start(map);
            // The native oracle begins after the fader task; AdvanceControl first ticks that task.
            owner.FadeFrames = c.GetProperty("fade").GetInt32() == 0 ? 0 : 2;
            owner.Enabled = c.GetProperty("enabled").GetInt32() != 0;
            bool request = c.GetProperty("requested").GetInt32() != 0;
            var happened = owner.AdvanceControl(world, request ? 0x10 : 0, request ? 0x10 : 0, 0, false);
            var expected = c.GetProperty("after");
            bool wanted = expected.GetProperty("record").GetUInt32() == 0x8009b6e4;
            if (owner.BridgeRequested != wanted || owner.Enabled != (expected.GetProperty("enabled").GetInt32() != 0)
                || world.WorldMap.Flags != expected.GetProperty("flags").GetInt32())
                throw new Exception($"Bridge case{count}: request={owner.BridgeRequested}, enabled={owner.Enabled}, flags={world.WorldMap.Flags:x4}; native{expected}.");
            if (request && happened != WorldMapShipEvent.Bridge) throw new Exception("The real Triangle pad edge did not reach the ship's bridge input.");
            if (world.WorldMap.YggdrasilX != owner.Ship!.X >> 12 || world.WorldMap.YggdrasilZ != owner.Ship.Z >> 12)
                throw new Exception("The bridge request lost the ship's final saved place.");
            if (wanted)
            {
                int x = owner.Ship.X, z = owner.Ship.Z;
                owner.AdvanceControl(world, 0x2000, 0, 0, false);
                if (!owner.BridgeRequested || owner.Enabled || owner.Ship.X != x || owner.Ship.Z != z)
                    throw new Exception("The accepted bridge handoff was lost or allowed another movement frame.");
                accepted++;
            }
            count++;
        }
        var (busyWorld, busyOwner) = Start(map);
        busyOwner.FadeFrames = 0;
        busyOwner.AdvanceControl(busyWorld, 0x10, 0x10, 0, true);
        if (busyOwner.BridgeRequested || !busyOwner.Enabled || busyWorld.WorldMap.Flags != 0x4001)
            throw new Exception("A pending module handoff accepted another bridge request.");
        // Existing ship input priority: Circle enters a shown exit, Cross disembarks, and a shown exit/message blocks Triangle.
        foreach (var (pad, shown, message) in new[] { (0x30, 1, -1), (0x50, -1, -1), (0x10, 1, -1), (0x10, -1, 1) })
        {
            WorldMapShip.Input(pad, shown, message, out bool bridge);
            if (bridge) throw new Exception("Bridge input displaced an exit, message or disembark request.");
        }
        if (count != 8 || accepted != 1) throw new Exception($"Bridge oracle coverage{count}/{accepted} is incomplete.");
        Console.WriteLine($"XENO_WORLDMAP_BRIDGE_CONTRACTS PASS native={data.RootElement.GetProperty("cases").GetArrayLength()} owner={count} accepted={accepted} busy=1 inputPriority=4 destination={field}:{entry}");
    }

    private static (XenoWorld, WorldMapEncounters) Start(WorldMapPackage map)
    {
        var world = new XenoWorld();
        world.WorldMap.Flags = 0x4001;
        var owner = new WorldMapEncounters(map, false);
        // Native configuration2 point outside the sand-cruiser's entrance/message regions.
        owner.BeginShip(world, new WorldMapArrivalPlace(21917 << 12, 0, 14362 << 12, 0, WorldMapArrivalSource.SavedYggdrasil));
        owner.AdvanceControl(world, 0, 0, 0, false);
        owner.FadeFrames = 0;
        return (world, owner);
    }
}
