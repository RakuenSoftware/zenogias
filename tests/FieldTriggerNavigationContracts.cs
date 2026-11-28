// SPDX-License-Identifier: AGPL-3.0-only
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
            var arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable());
            foreach (var (field, quad, x, z) in new[] { (57, 0, 230, -117), (57, 1, 230, -117), (60, 0, 1194, 72) })
            {
                var archive = FieldArchive.Load(disc, field); var mesh = new FieldWalkmesh(archive.Walkmesh);
                if (field == 57) mesh.Materials[152] = (mesh.Materials[152] & 0xffffff00) | 0xf2; // original57@006e/0087/0095
                var host = new UnboundFieldHost { ControlledActor = 0, TriggerBlock = archive.Triggers, Atan2 = arctangent.Atan2 };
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
            foreach (var boxCase in new[] {
                (Field:79, Target:34, X:-239, Z:-323, BX:-817, BY:0, BZ:-950, Width:20, Depth:60, Height:60),
                (Field:79, Target:33, X:-789, Z:443, BX:88, BY:0, BZ:732, Width:20, Depth:60, Height:60),
                (Field:75, Target:19, X:537, Z:-150, BX:537, BY:145, BZ:-353, Width:240, Depth:140, Height:180) })
            {
                var archive = FieldArchive.Load(disc, boxCase.Field); var mesh = new FieldWalkmesh(archive.Walkmesh);
                var host = new UnboundFieldHost { ControlledActor = 0, Atan2 = arctangent.Atan2 };
                int triangle = mesh.Layers[0].Surface(boxCase.X, boxCase.Z, out int y);
                host.Positions[0] = new(boxCase.X << 16, y << 16, boxCase.Z << 16);
                host.Actor(0).Height = 96; host.Actor(0).Triangles[0] = (short)triangle;
                host.Positions[boxCase.Target] = new(boxCase.BX << 16, boxCase.BY << 16, boxCase.BZ << 16);
                var box = host.Actor(boxCase.Target); box.Width = (ushort)boxCase.Width; box.Depth = (ushort)boxCase.Depth; box.Height = (ushort)boxCase.Height;
                var vm = new FieldInterpreter(new FieldScript(archive.Script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
                vm.Entities[0].Flags0 = 0x24430; vm.Entities[0].Flags4 = 0x04010400;
                var aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], boxCase.BX, boxCase.BZ, -1, out var goal, boxCase.Target);
                if (goal is not { } chosen || aim == null) throw new Exception($"No reachable native{boxCase.Field} box{boxCase.Target} approach.");
                var candidates = RouteFieldTalk.Candidates(mesh.Layers, host, boxCase.Target);
                var selected = candidates.First(p => p.Value == chosen); int layer = selected.Key >> 16, goalTri = selected.Key & 0xffff;
                int goalY = mesh.Layers[layer].Height(goalTri, chosen.X, chosen.Z);
                if (!RouteFieldTalk.BoxReached(host, boxCase.Target, new(chosen.X << 16, goalY << 16, chosen.Z << 16))) throw new Exception("Selected approach is outside native Box Talk volume.");
                if (boxCase.Field == 79 && (chosen.X == boxCase.BX && chosen.Z == boxCase.BZ || goalY < -60)) throw new Exception("Door approach still uses void centre or wrong deck.");
                GD.Print($"FIELD_BOX_ASTAR_PASS field={boxCase.Field} actor={boxCase.Target} start=({boxCase.X},{y},{boxCase.Z}) goal=({chosen.X},{goalY},{chosen.Z}) aim={aim}");
                vm.Entities[0].Flags4 |= 7;
                ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], boxCase.BX, boxCase.BZ, -1, out var excluded, boxCase.Target);
                if (excluded != null) throw new Exception("Movement-class-excluded box floor still reported reachable.");
                vm.Entities[0].Flags4 &= ~7u;
                Array.Fill(mesh.Materials, 0x800000u);
                ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], boxCase.BX, boxCase.BZ, -1, out var blocked, boxCase.Target);
                if (blocked != null) throw new Exception("Closed box approach still reported reachable.");
            }
            // Original93's two observed stair shortcuts, including the rise hidden by the old centroid tolerance.
            foreach (var (triangle, x, z, forbidden) in new[] { (57, -500, 925, 173), (59, -566, 901, 169), (67, -628, 824, 287) })
            {
                var archive = FieldArchive.Load(disc, 93); var mesh = new FieldWalkmesh(archive.Walkmesh);
                var layer = mesh.Layers[0]; var landing = layer.Triangles[triangle]; var steep = layer.Triangles[landing.CA];
                if (!steep.Steep || landing.CA != forbidden) throw new Exception("Original93 stair fixture changed.");
                var host = new UnboundFieldHost { ControlledActor = 0, Atan2 = arctangent.Atan2 };
                int y = triangle == 67 ? -277 : layer.Height(triangle, x, z);
                host.Positions[0] = new(x << 16, y << 16, z << 16); host.Actor(0).Triangles[0] = (short)triangle; host.Actor(0).Height = 96;
                host.Positions[17] = new(0, 0, 1981 << 16); host.Actor(17).Height = 250;
                var vm = new FieldInterpreter(new FieldScript(archive.Script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
                vm.Entities[0].Flags0 = 0x24430; vm.Entities[0].Flags4 = 0x04010400;
                var aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], 0, 1981, -1, out var goal, roundTarget: 17);
                if (aim is not { } chosen || ValidateDiscOpening.NavWait) throw new Exception("Original93 stair route lost its admitted approach/alignment.");
                var baseline = triangle == 57 ? (-423.5, 1046.5) : triangle == 59 ? (-481.0, 988.0) : (-640.0, 862.0);
                if (chosen != baseline || goal is not { X: -4, Z: 1957 })
                    throw new Exception("Original93 direct graph's reachable Talk fallback was replaced by portal recovery.");
                double Side(double x, double z)
                {
                    int a = landing.C * 3, b = landing.A * 3; var vertices = layer.Vertices;
                    return (vertices[b] - vertices[a]) * (z - vertices[a + 2]) - (vertices[b + 2] - vertices[a + 2]) * (x - vertices[a]);
                }
                if ((Side(x, z) >= 0) != (Side(chosen.X, chosen.Z) >= 0))
                    throw new Exception("Original93 stair lookahead still cuts uphill across its steep inner face.");
                var input = new FieldWalkSurface.Body { Flags0 = vm.Entities[0].Flags0, Flags4 = vm.Entities[0].Flags4, Position = host.Positions[0] };
                input.Triangles[0] = (short)triangle;
                var step = new Fixed3((int)(chosen.X * 65536) - input.Position.X, 0, (int)(chosen.Z * 65536) - input.Position.Z);
                int direction = -(short)host.Ratan2(step.Z, step.X) & 0xfff;
                if (new FieldWalkSurface(mesh, host.Ratan2).CheckStep(input, step, direction, true, false) != 0)
                    throw new Exception("Original93 selected aim needs native wall sliding.");
                GD.Print($"FIELD_STAIR_ASTAR_PASS field=93 start={triangle} steep={forbidden} aim={chosen} goal={goal} native_probes=1");
                if (triangle == 67)
                {
                    var original = (uint[])mesh.Materials.Clone(); Array.Fill(mesh.Materials, 0x800000u);
                    var blocked = ValidateDiscOpening.NavigateAim(mesh, host, vm, input.Position, 0, 1981, -1, out _, roundTarget: 17);
                    if (blocked != null || !ValidateDiscOpening.NavWait) throw new Exception("Blocked navigation did not explicitly wait.");
                    original.CopyTo(mesh.Materials, 0);
                    var restored = ValidateDiscOpening.NavigateAim(mesh, host, vm, input.Position, 0, 1981, -1, out _, roundTarget: 17);
                    if (restored == null || ValidateDiscOpening.NavWait) throw new Exception("A fresh navigation query inherited WAIT.");
                }
            }
            // Actual C95's Nisan road exit: same native portal criterion, with the observed body flags and feet.
            {
                var archive = FieldArchive.Load(disc, 93); var mesh = new FieldWalkmesh(archive.Walkmesh);
                var host = new UnboundFieldHost { ControlledActor = 0, TriggerBlock = archive.Triggers, Atan2 = arctangent.Atan2 };
                host.Positions[0] = new(2 << 16, 0, 1950 << 16); host.Actor(0).Triangles[0] = 105; host.Actor(0).Height = 96;
                var vm = new FieldInterpreter(new FieldScript(archive.Script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
                vm.Entities[0].Flags0 = 0x04024430; vm.Entities[0].Flags4 = 0x04010400;
                var center = RouteFieldTrigger.Center(archive.Triggers, 3);
                var aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], center.X, center.Z, 3, out var goal);
                if (aim is not { } chosen || goal == null || ValidateDiscOpening.NavWait)
                    throw new Exception("Original93 quad3 lost its native portal-connected interior.");
                int tri = mesh.Layers[0].Surface(goal.Value.X, goal.Value.Z, out int y);
                if (tri < 0 || !RouteFieldTrigger.Contains(archive.Triggers, 3, goal.Value.X, y, goal.Value.Z, 96, goal.Value.Height))
                    throw new Exception("Original93 quad3 selected an invalid native interior.");
                var body = new FieldWalkSurface.Body { Flags0 = vm.Entities[0].Flags0, Flags4 = vm.Entities[0].Flags4, Position = host.Positions[0] };
                body.Triangles[0] = 105;
                var step = new Fixed3((int)(chosen.X * 65536) - body.Position.X, 0, (int)(chosen.Z * 65536) - body.Position.Z);
                if (new FieldWalkSurface(mesh, host.Ratan2).CheckStep(body, step, -(short)host.Ratan2(step.Z, step.X) & 0xfff, true, false) != 0)
                    throw new Exception("Original93 quad3 selected a blocked native segment.");
                GD.Print($"FIELD_PORTAL_ASTAR_PASS field=93 quad=3 start=105 aim={chosen} goal={goal} native_probes=1");
            }
            // Original94's adjacent road triangles form a concave bend: their centroid chord hits a wall.
            // Keep both legs through the authored edge instead of deleting that real adjacency or smoothing it away.
            {
                var archive = FieldArchive.Load(disc, 94); var mesh = new FieldWalkmesh(archive.Walkmesh);
                var host = new UnboundFieldHost { ControlledActor = 0, Atan2 = arctangent.Atan2 };
                host.Positions[0] = new(-68 << 16, -150 << 16, -1429 << 16); host.Actor(0).Triangles[0] = 89;
                var vm = new FieldInterpreter(new FieldScript(archive.Script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
                vm.Entities[0].Flags0 = 0x24430; vm.Entities[0].Flags4 = 0x04010400;
                var surface = new FieldWalkSurface(mesh, host.Ratan2);
                var body = new FieldWalkSurface.Body { Flags0 = vm.Entities[0].Flags0, Flags4 = vm.Entities[0].Flags4, Position = host.Positions[0] };
                body.Triangles[0] = 89;
                var chord = new Fixed3(67 << 16, 0, -101 << 16);
                if (surface.CheckStep(body, chord, -(short)host.Ratan2(chord.Z, chord.X) & 0xfff, true, false) != -1)
                    throw new Exception("Original94 concave centroid counterexample changed.");
                var aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], -1, -1530, -1, out _);
                if (aim is not { } portal || ValidateDiscOpening.NavWait || portal != (-61.5, -1478.5))
                    throw new Exception("Original94 route lost its shared portal turn.");
                var leg = new Fixed3((int)(portal.X * 65536) - body.Position.X, 0, (int)(portal.Z * 65536) - body.Position.Z);
                if (surface.CheckStep(body, leg, -(short)host.Ratan2(leg.Z, leg.X) & 0xfff, true, false) != 0)
                    throw new Exception("Original94 portal approach is not natively admitted.");
                host.Positions[0] = new(-62 << 16, mesh.Layers[0].Height(92, -62, -1479) << 16, -1479 << 16);
                host.Actor(0).Triangles[0] = 92;
                var after = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], -1, -1530, -1, out _);
                if (after != (-1.0, -1530.0) || ValidateDiscOpening.NavWait)
                    throw new Exception("Original94 direct leg after the portal was changed.");
                GD.Print($"FIELD_PORTAL_ASTAR_PASS field=94 edge=89->92 rejected_chord=1 aim={portal} after={after}");
            }
            // Actual95 upper-gallery pose and Margie's source-authored stage12 location share a walkable component.
            // The old straight-centroid graph falsely disconnected it at the narrow gallery bends.
            {
                var archive = FieldArchive.Load(disc, 95); var mesh = new FieldWalkmesh(archive.Walkmesh);
                var host = new UnboundFieldHost { ControlledActor = 0, Atan2 = arctangent.Atan2 };
                host.Positions[0] = new(495 << 16, -776 << 16, 493 << 16); host.Layers[0] = 1;
                host.Actor(0).Triangles[1] = 53; host.Actor(0).Height = 96;
                host.Positions[14] = new(-70 << 16, -776 << 16, -1353 << 16); host.Actor(14).Radius = 20; host.Actor(14).Height = 500;
                var vm = new FieldInterpreter(new FieldScript(archive.Script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
                vm.Entities[0].Flags0 = 0x24430; vm.Entities[0].Flags4 = 0x04010400;
                var aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], -70, -1353, -1, out var goal, roundTarget: 14);
                if (aim is not { } chosen || goal == null || ValidateDiscOpening.NavWait)
                    throw new Exception("Original95 upper-gallery actor approach remained disconnected.");
                if (mesh.Layers[1].Surface(goal.Value.X, goal.Value.Z, out int floor) < 0)
                    throw new Exception("Original95 resolved gallery goal has no native upper floor.");
                var point = new Fixed3(goal.Value.X << 16, floor << 16, goal.Value.Z << 16);
                if (!RouteFieldTalk.RoundReached(host, 14, point, 2)) throw new Exception("Original95 resolved gallery goal is outside native Talk reach.");
                var body = new FieldWalkSurface.Body { Flags0 = vm.Entities[0].Flags0, Flags4 = vm.Entities[0].Flags4, Layer = 1, Position = host.Positions[0] };
                body.Triangles[1] = 53;
                var step = new Fixed3((int)(chosen.X * 65536) - body.Position.X, 0, (int)(chosen.Z * 65536) - body.Position.Z);
                if (new FieldWalkSurface(mesh, host.Ratan2).CheckStep(body, step, -(short)host.Ratan2(step.Z, step.X) & 0xfff, true, false) != 0)
                    throw new Exception("Original95 selected gallery segment is not natively admitted.");
                GD.Print($"FIELD_PORTAL_ASTAR_PASS field=95 start=1:53 goal={goal} aim={chosen} native_probes=1");
            }
            int currentGoalFailures = 0;
            foreach (var fixture in new[] {
                (Actor:39, Layer:0, Triangle:402, X:267, Y:0, Z:-1289, TX:0, TZ:-1440, ForwardZ:0),
                (Actor:42, Layer:1, Triangle:171, X:-513, Y:-776, Z:-847, TX:-575, TZ:-753, ForwardZ:-36) })
            {
                try
                {
                    var archive = FieldArchive.Load(disc, 95); var mesh = new FieldWalkmesh(archive.Walkmesh);
                    var host = new UnboundFieldHost { ControlledActor = 0, Atan2 = arctangent.Atan2 };
                    host.Positions[0] = new(fixture.X << 16, fixture.Y << 16, fixture.Z << 16); host.Layers[0] = fixture.Layer;
                    var actor = host.Actor(0); actor.Triangles[fixture.Layer] = (short)fixture.Triangle; actor.Radius = 16; actor.Height = 96;
                    host.Positions[fixture.Actor] = new(fixture.TX << 16, fixture.Y << 16, fixture.TZ << 16);
                    var target = host.Actor(fixture.Actor); target.Radius = 16; target.Height = 96; target.ForwardZ = (short)fixture.ForwardZ;
                    var vm = new FieldInterpreter(new FieldScript(archive.Script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
                    vm.Entities[0].Flags0 = 0x24430; vm.Entities[0].Flags4 = 0x04010400;
                    var candidates = RouteFieldTalk.Candidates(mesh.Layers, host, fixture.Actor, true);
                    int node = fixture.Layer << 16 | fixture.Triangle;
                    if (!candidates.TryGetValue(node, out var rejected)) throw new Exception("Observed current-triangle Talk candidate missing.");
                    var body = new FieldWalkSurface.Body { Flags0 = vm.Entities[0].Flags0, Flags4 = vm.Entities[0].Flags4, Layer = fixture.Layer, Position = host.Positions[0] };
                    body.Triangles[fixture.Layer] = (short)fixture.Triangle;
                    var surface = new FieldWalkSurface(mesh, host.Ratan2);
                    int Check((double X, double Z) point)
                    {
                        var step = new Fixed3((int)(point.X * 65536) - body.Position.X, 0, (int)(point.Z * 65536) - body.Position.Z);
                        return surface.CheckStep(body, step, -(short)host.Ratan2(step.Z, step.X) & 0xfff, true, false);
                    }
                    if (Check((rejected.X, rejected.Z)) == 0) throw new Exception("Observed rejected current-goal ray is now admitted.");
                    var aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], fixture.TX, fixture.TZ + fixture.ForwardZ, -1, out var goal, roundTarget: fixture.Actor);
                    if (aim is not { } chosen || goal == null || goal == rejected || ValidateDiscOpening.NavWait)
                        throw new Exception("Rejected current-goal candidate prevented a search for other native interiors.");
                    var selected = candidates.First(p => p.Value == goal.Value);
                    int selectedLayer = selected.Key >> 16, triangle = selected.Key & 0xffff;
                    int y = mesh.Layers[selectedLayer].Height(triangle, goal.Value.X, goal.Value.Z);
                    if (!RouteFieldTalk.RoundReached(host, fixture.Actor, new(goal.Value.X << 16, y << 16, goal.Value.Z << 16), 2) || Check(chosen) != 0)
                        throw new Exception("Replacement goal or first walking segment is not natively admitted.");
                    GD.Print($"FIELD_CURRENT_GOAL_PASS field=95 actor={fixture.Actor} start={node} rejected={rejected} selected={goal} aim={chosen}");
                    if (fixture.Actor == 39)
                    {
                        host.Positions[0] = new(goal.Value.X << 16, y << 16, goal.Value.Z << 16); host.Layers[0] = selectedLayer;
                        actor.Triangles[selectedLayer] = (short)triangle;
                        var direct = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], fixture.TX, fixture.TZ, -1, out var preserved, roundTarget: fixture.Actor);
                        if (preserved != goal || direct != ((double)goal.Value.X, (double)goal.Value.Z) || ValidateDiscOpening.NavWait)
                            throw new Exception("An admitted current-goal interior was not preserved.");
                        GD.Print("FIELD_CURRENT_GOAL_PASS admitted_current_preserved=1");
                    }
                }
                catch (Exception error) { currentGoalFailures++; GD.PrintErr($"FIELD_CURRENT_GOAL_FAIL actor={fixture.Actor} " + error); }
            }
            if (currentGoalFailures != 0) throw new Exception($"Current-goal native fixtures failed: {currentGoalFailures}.");
            // Actual175 portal60/658 is tangent to the six-unit stride. Its next triangle is an uncontrolled steep slide.
            {
                var archive = FieldArchive.Load(disc, 175); var mesh = new FieldWalkmesh(archive.Walkmesh);
                var host = new UnboundFieldHost { ControlledActor = 0, TriggerBlock = archive.Triggers, Atan2 = arctangent.Atan2 };
                host.Positions[0] = new(-853 << 16, 324 << 16, -862 << 16);
                var words = host.Actor(0); words.Triangles[0] = 60; words.Ground = words.WalkHeight = 324;
                words.Height = 96; words.Radius = 16; words.Carrier = 0xff; words.ModelSpeed = 6 << 16;
                var vm = new FieldInterpreter(new FieldScript(archive.Script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
                vm.Entities[0].Flags0 = 0x24230; vm.Entities[0].Flags4 = 0x04000400; vm.Entities[0].ObjectFlags = 0x240;
                var ways = new System.Collections.Generic.Dictionary<string, (double X, double Z)>();
                string[] names = ["ui_up", "ui_up+ui_right", "ui_right", "ui_right+ui_down", "ui_down", "ui_down+ui_left", "ui_left", "ui_left+ui_up"];
                // Declared complete octant set; the continuous fixture uses the real camera's pad table.
                for (int n = 0; n < 8; n++) ways[names[n]] = (10 * Math.Cos(n * Math.PI / 4), -10 * Math.Sin(n * Math.PI / 4));
                var aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], 1392, 1315, 0, out var goal);
                if (aim is not { } tangent || tangent != (-857d, -862d) || goal == null) throw new Exception("Original175 tangent portal counterexample changed.");
                var chosen = ValidateDiscOpening.NavigationDirection(mesh, host, vm, host.Positions[0], ways,
                    tangent.X + 853, tangent.Z + 862, 240);
                if (chosen != null || !ValidateDiscOpening.NavWait) throw new Exception("Uncontrolled steep portal entry was issued as an ordinary walking pad.");
                GD.Print("FIELD_PORTAL_PAD_PASS field=175 tangent=1 finite_stride=6 uncontrolled_steep_wait=1");
                aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], 1392, 1315, 0, out _);
                words.Motion40 = new(1, 0, 0);
                chosen = ValidateDiscOpening.NavigationDirection(mesh, host, vm, host.Positions[0], ways, aim!.Value.X + 853, aim.Value.Z + 862, 0);
                if (chosen != null || !ValidateDiscOpening.NavWait) throw new Exception("Unknown portal pad motion bypassed WAIT.");
                words.Motion40 = default;
                ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], -857, -862, -1, out _);
                chosen = ValidateDiscOpening.NavigationDirection(mesh, host, vm, host.Positions[0], ways, -4, 0, 240);
                if (chosen != ValidateDiscOpening.AimButton(ways, -4, 0) || ValidateDiscOpening.NavWait)
                    throw new Exception("A blocked steep sideways proposal displaced the admitted preferred direction.");
                GD.Print("FIELD_PORTAL_PAD_PASS unknown_motion_wait=1 blind_sideways_rejected=1 preferred_preserved=1");
                // A cached lookahead may cross the first shared edge away from its midpoint (actual C100's higher terrace).
                host.Positions[0] = new(595 << 16, 108 << 16, 604 << 16); words.Triangles[0] = 478; words.Ground = words.WalkHeight = 108;
                var lookahead = ValidateDiscOpening.NavigateAim(mesh, host, vm, host.Positions[0], 1392, 1315, 0, out _);
                if (lookahead is not { } crossingAim || crossingAim != (500.5, 659.5)) throw new Exception("Original175 higher-terrace lookahead counterexample changed.");
                // Declared input to that same cached query, still in its owning triangle, before a six-unit step enters1054.
                host.Positions[0] = new(515 << 16, 108 << 16, 645 << 16);
                if (mesh.Layers[0].Surface(515, 645, out _) != 478) throw new Exception("Lookahead crossing fixture left its original owning triangle.");
                chosen = ValidateDiscOpening.NavigationDirection(mesh, host, vm, host.Positions[0], ways,
                    crossingAim.X - 515, crossingAim.Z - 645, 0);
                if (chosen != null || !ValidateDiscOpening.NavWait) throw new Exception("A smoothed lookahead bypassed the native steep-entry guard.");
                GD.Print("FIELD_PORTAL_PAD_PASS smoothed_lookahead_crossing_wait=1 original478_to1054=1");

            }
            // Actual C111's human wedge, plus the earlier strict-zero animation bootstrap found by normal Continue.
            foreach (var fixture in new[] { (Field:196,X:-522,Y:235,Z:-953,Triangle:690,Speed:5,TargetX:786,TargetZ:-1397),
                (Field:213,X:88,Y:0,Z:133,Triangle:42,Speed:0,TargetX:141,TargetZ:-214),
                (Field:194,X:-278,Y:-75,Z:727,Triangle:4,Speed:0,TargetX:-560,TargetZ:800),
                (Field:194,X:-303,Y:-75,Z:690,Triangle:4,Speed:5,TargetX:-560,TargetZ:800) })
            {
                var archive=FieldArchive.Load(disc,fixture.Field);var mesh=new FieldWalkmesh(archive.Walkmesh);
                var host=new UnboundFieldHost{ControlledActor=0,Atan2=arctangent.Atan2};
                host.Positions[0]=new(fixture.X<<16,fixture.Y<<16,fixture.Z<<16);
                var words=host.Actor(0);words.Triangles[0]=(short)fixture.Triangle;words.Ground=words.WalkHeight=(short)fixture.Y;
                words.Carrier=0xff;words.Height=96;words.Radius=16;words.ModelRate=0x100;words.ModelSpeed=fixture.Speed<<16;
                words.Material=(int)mesh.Materials[mesh.Layers[0].Triangles[fixture.Triangle].Material];
                var vm=new FieldInterpreter(new FieldScript(archive.Script),new FieldVariableBank(new ScriptVariables(),new ScriptVariables()),host);
                vm.Entities[0].Flags0=0x04024430;vm.Entities[0].Flags4=0x04010400;vm.Entities[0].ObjectFlags=0x240;
                var ways=new System.Collections.Generic.Dictionary<string,(double X,double Z)>();
                foreach(var pair in new[]{("ui_up",0),("ui_up+ui_right",0x200),("ui_right",0x400),("ui_right+ui_down",0x600),
                    ("ui_down",0x800),("ui_down+ui_left",0xa00),("ui_left",0xc00),("ui_left+ui_up",0xe00)})
                    ways[pair.Item1]=(10*Math.Cos(pair.Item2*Math.PI/2048),-10*Math.Sin(pair.Item2*Math.PI/2048));
                var aim=ValidateDiscOpening.NavigateAim(mesh,host,vm,host.Positions[0],fixture.TargetX,fixture.TargetZ,-1,out _);
                if(aim==null||ValidateDiscOpening.NavWait)throw new Exception($"Original slide/idle geometry path changed: {fixture.Field} {ValidateDiscOpening.NavigationNote}");
                var chosen=ValidateDiscOpening.NavigationDirection(mesh,host,vm,host.Positions[0],ways,aim.Value.X-fixture.X,aim.Value.Z-fixture.Z,0);
                if(fixture.Speed>0||chosen==null||ValidateDiscOpening.NavWait)
                {
                    var surface=vm.WalkSurface??new Xeno.Field.FieldWalkSurface(mesh,host.Ratan2);
                    bool positiveSlide=false;
                    foreach(var pair in ways)
                    {
                        int h=(int)Math.Round(Math.Atan2(-pair.Value.Z,pair.Value.X)*2048/Math.PI)&0xfff;
                        int speed=(words.ModelSpeed>>4<<8)/words.ModelRate;
                        var step=new Fixed3((unchecked((Xeno.Battling.BattlingMath.Cos(h)>>2)*speed)>>6)&~0xfff,0,(unchecked(-(Xeno.Battling.BattlingMath.Sin(h)>>2)*speed)>>6)&~0xfff);
                        var b=new Xeno.Field.FieldWalkSurface.Body{Flags0=vm.Entities[0].Flags0,Flags4=vm.Entities[0].Flags4,Layer=0,Position=host.Positions[0],WalkHeight=words.WalkHeight,Material=words.Material,Triangles=(short[])words.Triangles.Clone()};
                        var requested=step;
                        int strict=surface.CheckStep(b,step,h,true,false);var e=default(Xeno.Field.FieldWalkSurface.Edge);int native=surface.Step(b,ref step,h,true,false,ref e);
                        b.Velocity=step;int surf=surface.LayerSurface(b,0,false,out _,out _,out short tri,out _);
                        if(strict==-1&&native==0&&(step.X!=0||step.Z!=0)&&(double)step.X*requested.X+(double)step.Z*requested.Z>0)
                        {
                            positiveSlide=true;
                            if(step.X==requested.X&&step.Z==requested.Z)throw new Exception("Declared native slide control unexpectedly retained exact endpoint.");
                        }
                        GD.Print($"FIELD_DIAG field={fixture.Field} pad={pair.Key} strict={strict} native={native} resolved={step} surf={surf} tri={tri} edge={e}");
                    }
                    if(fixture.Field==194&&!positiveSlide)throw new Exception("No positive native slide counterexample was exercised.");
                    if(fixture.Field==194)GD.Print("FIELD_NATIVE_SLIDE_CONTROL_PASS strict_refused=1 native_positive_forward=1 endpoint_changed=1 no_endpoint_credit=1");
                    if(chosen==null||ValidateDiscOpening.NavWait)throw new Exception($"Original{fixture.Field} slide/idle admission rejected: {ValidateDiscOpening.NavigationNote}");
                }
                GD.Print($"FIELD_SLIDE_PAD_PASS field={fixture.Field} triangle={fixture.Triangle} speed={fixture.Speed} chosen={chosen}");
                if(fixture.Field==213&&fixture.Speed==0)
                {
                    foreach(int buttons in new[]{0,0x40})
                    {
                        host.Buttons=buttons;
                        var a=ValidateDiscOpening.NavigateAim(mesh,host,vm,host.Positions[0],fixture.TargetX,fixture.TargetZ,-1,out _);
                        var pad=ValidateDiscOpening.NavigationDirection(mesh,host,vm,host.Positions[0],ways,a!.Value.X-fixture.X,a.Value.Z-fixture.Z,0);
                        if(pad==null||ValidateDiscOpening.NavWait||!ValidateDiscOpening.NavigationNote.Contains("animation-start")||words.ModelSpeed!=0)
                            throw new Exception("Idle walk/run did not remain a zero-speed ordinary animation request.");
                    }
                    host.Buttons=0;
                    foreach(string unknown in new[]{"motion","rate","material"})
                    {
                        var a=ValidateDiscOpening.NavigateAim(mesh,host,vm,host.Positions[0],fixture.TargetX,fixture.TargetZ,-1,out _);
                        int oldMaterial=words.Material;
                        if(unknown=="motion")words.Motion40=new(1,0,0);
                        if(unknown=="rate")words.ModelRate=0;
                        if(unknown=="material")words.Material|=0x400000;
                        var pad=ValidateDiscOpening.NavigationDirection(mesh,host,vm,host.Positions[0],ways,a!.Value.X-fixture.X,a.Value.Z-fixture.Z,0);
                        words.Motion40=default;words.ModelRate=0x100;words.Material=oldMaterial;
                        if(pad!=null||!ValidateDiscOpening.NavWait)throw new Exception("Idle animation-start bypassed "+unknown+" gate.");
                    }
                    foreach(uint nativeMode in new uint[]{0x800,0x1000,0x40000})
                    {
                        var a=ValidateDiscOpening.NavigateAim(mesh,host,vm,host.Positions[0],fixture.TargetX,fixture.TargetZ,-1,out _);
                        vm.Entities[0].Flags0|=nativeMode;
                        var pad=ValidateDiscOpening.NavigationDirection(mesh,host,vm,host.Positions[0],ways,a!.Value.X-fixture.X,a.Value.Z-fixture.Z,0);
                        vm.Entities[0].Flags0&=~nativeMode;
                        if(pad!=ValidateDiscOpening.AimButton(ways,a.Value.X-fixture.X,a.Value.Z-fixture.Z)||ValidateDiscOpening.NavWait||ValidateDiscOpening.NavigationNote.Contains("animation-start"))
                            throw new Exception("Air/jump/held mode entered the grounded animation-start query.");
                    }
                    ValidateDiscOpening.NavigateAim(mesh,host,vm,host.Positions[0],fixture.TargetX,fixture.TargetZ,-1,out _);
                    GD.Print("FIELD_IDLE_START_BOUNDS_PASS walk_run_zero_unchanged=1 unknown_motion_rate_material_wait=1 air_jump_held_existing_policy=1");
                }
                host.Positions[0]=default;words.Triangles[0]=1;
                chosen=ValidateDiscOpening.NavigationDirection(mesh,host,vm,host.Positions[0],ways,1,0,0);
                if(chosen!=null)throw new Exception("Foreign cached portal ownership was bypassed.");
                GD.Print("FIELD_SLIDE_PAD_PASS foreign_prefix_rejected=1");
            }
            // Declared arithmetic-domain negative control: original VectorNormalS traps on these s16 squares.
            bool originalTrap = false;
            try { Xeno.Battling.BattlingMath.Normalize(0x8000, 0, 0x8000, out _); }
            catch (OverflowException) { originalTrap = true; }
            if (!originalTrap) throw new Exception("Original VectorNormalS overflow domain was widened or swallowed.");
            GD.Print("FIELD_GRAPH_LONG_STEP_PASS original_native_overflow_trap_preserved=1");
            // Geometry-only source fixtures around the archived C122 roof lookahead region; no live actors or world are copied.
            {
                var archive=FieldArchive.Load(disc,196);var mesh=new FieldWalkmesh(archive.Walkmesh);
                foreach(var point in new[]{(X:-397,Z:458),(X:-397,Z:480),(X:-397,Z:500),(X:-400,Z:520),(X:-400,Z:540),(X:-400,Z:560)})
                {
                    int tri=mesh.Layers[1].Surface(point.X,point.Z,out _);
                    if(tri<0)throw new Exception("Declared long-graph fixture is off its source layer.");
                    int y=mesh.Layers[1].Height(tri,point.X,point.Z);
                    var host=new UnboundFieldHost{ControlledActor=0,TriggerBlock=archive.Triggers,Atan2=arctangent.Atan2};
                    host.SetActorLayer(0,1);host.Positions[0]=new(point.X<<16,y<<16,point.Z<<16);
                    var words=host.Actor(0);words.Triangles[1]=(short)tri;words.Ground=words.WalkHeight=(short)y;
                    words.Height=96;words.Radius=16;words.Carrier=0xff;words.ModelSpeed=5<<16;words.ModelRate=0x100;
                    words.Material=(int)mesh.Materials[mesh.Layers[1].Triangles[tri].Material];
                    var vm=new FieldInterpreter(new FieldScript(archive.Script),new FieldVariableBank(new ScriptVariables(),new ScriptVariables()),host);
                    vm.Entities[0].Flags0=0x24430;vm.Entities[0].Flags4=0x04010400;vm.Entities[0].ObjectFlags=0x240;
                    var aim=ValidateDiscOpening.NavigateAim(mesh,host,vm,host.Positions[0],-791,936,0,out _);
                    if(aim==null&&!ValidateDiscOpening.NavWait)throw new Exception("Graph query returned neither admitted aim nor an owned wait.");
                    GD.Print($"FIELD_GRAPH_LONG_STEP_PASS declared196=({point.X},{y},{point.Z}) tri={tri} no_overflow=1 owned_wait={ValidateDiscOpening.NavWait} aim={aim}");
                }
            }
            GD.Print("FIELD_TRIGGER_NAVIGATION_PASS failures=0"); result = 0;
        }
        catch (Exception error) { GD.PrintErr("FIELD_TRIGGER_NAVIGATION_FAIL " + error); }
        GetTree().Quit(result);
    }
}
