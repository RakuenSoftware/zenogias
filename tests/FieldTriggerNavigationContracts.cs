using Godot;
using System;
using System.Linq;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>Exact test-driver A* with original meshes. Isolated geometry fixtures, not campaign play.</summary>
public partial class FieldTriggerNavigationContracts : Node
{
    public override void _Ready()
    {
        int result = 1;
        try
        {
            string image = OS.GetCmdlineUserArgs().First(a => a.StartsWith("--disc-image="))[13..];
            using var disc = XenoDisc.OpenImage(image);
            foreach (var (field, quad, x, z) in new[] { (57, 0, 230, -117), (57, 1, 230, -117), (60, 0, 1194, 72) })
            {
                var archive = FieldArchive.Load(disc, field); var mesh = new FieldWalkmesh(archive.Walkmesh);
                if (field == 57) mesh.Materials[152] = (mesh.Materials[152] & 0xffffff00) | 0xf2; // original57@006e/0087/0095
                var host = new UnboundFieldHost { ControlledActor = 0, TriggerBlock = archive.Triggers };
                int triangle = mesh.Layers[0].Surface(x, z, out int y);
                if (triangle < 0) throw new Exception("Fixture start has no native floor.");
                host.Positions[0] = new Fixed3(x << 16, y << 16, z << 16); host.Actor(0).Height = 96;
                host.Actor(0).Triangles[0] = (short)triangle;
                var vm = new FieldInterpreter(new FieldScript(archive.Script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
                vm.Entities[0].Flags0 = 0x24430; vm.Entities[0].Flags4 = 0x04010400;
                var center = RouteFieldTrigger.Center(archive.Triggers, quad);
                var aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], center.X, center.Z, quad, out var goal);
                if (goal is not { } chosen) throw new Exception($"No reachable native{field}q{quad} interior.");
                int goalTriangle = mesh.Layers[0].Surface(chosen.X, chosen.Z, out int goalY);
                if (goalTriangle < 0 || !RouteFieldTrigger.Contains(archive.Triggers, quad, chosen.X, goalY, chosen.Z, 96, chosen.Height)) throw new Exception("A* selected an invalid native trigger interior.");
                if (field == 57 && quad == 1 && (chosen.X != center.X || chosen.Z != center.Z)) throw new Exception("Reachable valid center changed.");
                GD.Print($"FIELD_TRIGGER_ASTAR_PASS field={field} quad={quad} start=({x},{y},{z}) goal=({chosen.X},{goalY},{chosen.Z}) aim={aim}");
                if (field == 57 && quad == 0)
                {
                    var original = (uint[])mesh.Materials.Clone(); Array.Fill(mesh.Materials, 0x800000u);
                    ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], center.X, center.Z, quad, out var blocked);
                    if (blocked != null) throw new Exception("Changed live materials still reported reachable.");
                    vm.Entities[0].Flags4 |= 8; // original free-layer flag, not a policy exception
                    ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], center.X, center.Z, quad, out var free);
                    if (free == null) throw new Exception("Existing free-layer semantics changed.");
                    original.CopyTo(mesh.Materials, 0);
                    GD.Print("FIELD_TRIGGER_ASTAR_PASS material_mutation=1 free_layer=1 disconnected_rejected=1");
                }
            }
            GD.Print("FIELD_TRIGGER_NAVIGATION_PASS failures=0"); result = 0;
        }
        catch (Exception error) { GD.PrintErr("FIELD_TRIGGER_NAVIGATION_FAIL " + error); }
        GetTree().Quit(result);
    }
}
