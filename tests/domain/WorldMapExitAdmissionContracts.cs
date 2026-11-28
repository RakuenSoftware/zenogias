// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>Actual native dock records through the production destination admission and field transition owner.
/// The renderer/WorldMapTasks wrapper is qualified separately by normal gameplay; this is a method/unit contract.</summary>
internal static class WorldMapExitAdmissionContracts
{
    internal static void Run(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        var program = WorldMapProgram.Load(disc); int checks = 0, docks = 0;
        void Check(bool value, string detail) { if (!value) throw new Exception(detail); checks++; }
        foreach (int configuration in new[] { 2, 4 })
        {
            var map = WorldMapPackage.Load(disc, configuration, program);
            var admitted = map.FieldExits().ToArray();
            Check(admitted.All(e => e.Kind is WorldMapExitKind.Confirm or WorldMapExitKind.Contact or WorldMapExitKind.Dock), "A region without a field destination was admitted.");
            foreach (var exit in map.ExitGroups.Take(3).SelectMany(g => g))
                if (exit.Kind is WorldMapExitKind.Confirm or WorldMapExitKind.Contact)
                    Check(admitted.Contains(exit), "An existing native contact/confirm destination was lost.");
            foreach (var dock in map.ExitGroups[2].Where(e => e.Kind == WorldMapExitKind.Dock))
            {
                // Source tables provide placement/type; these are explicit isolated method inputs, never campaign state.
                int x = dock.X + dock.Width / 2, z = dock.Z + dock.Depth / 2;
                var travel = new WorldMapTravelState { Flags = 0x6001, YggdrasilX = (ushort)x, YggdrasilZ = (ushort)z };
                var ship = new WorldMapShip(map, program.Controls, 4, 1, x << 12, z << 12, 0);
                var clock = new WorldMapSurfaceClock(program);
                ship.Frame(0, 0, 0, clock, travel); clock.Advance();
                Check(ship.ShownName == dock.Name && ship.Record >= 0, "The actual dock did not present its native name.");
                ship.Frame(0, 0x20, 0, clock, travel);
                Check(ship.DockExit == dock, "Fresh Circle did not capture the actual source dock record.");
                for (int frame = 0; frame < 3000 && !ship.Docked; frame++) { clock.Advance(); ship.Frame(0, 0, 0, clock, travel); }
                Check(ship.Docked && ship.State == 0x40 && ship.DockExit == dock, "Native docking did not preserve its selected record through completion.");
                Check(admitted.Contains(ship.DockExit!.Value), "The production field admission omitted the completed native dock.");
                var world = new XenoWorld(); var field = new XenoFieldState(1024, 0);
                var destination = new FieldDestination(dock.Field | dock.FieldFlags, dock.Entry, 2, 0x20);
                Check(field.RequestTransition(world, destination, new(-1, -1, 1, 0), null, 0, false), "The actual captured dock destination failed the field transition owner.");
                Check(field.Transition.Destination == destination && world.Variables.Read(2, false) == dock.Entry, "Field flags/entry were changed during the native dock handoff.");
                docks++;
            }
        }
        Check(docks > 0, "The native dock regression ran no source docks.");
        Console.WriteLine($"WORLD_MAP_EXIT_ADMISSION_PASS checks={checks} native_docks={docks} captured_record=1 production_admission=1 field_transition=1 renderer_not_exercised=1 campaign=0 cards=0");
    }
}
