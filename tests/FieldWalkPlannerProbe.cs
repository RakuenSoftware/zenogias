// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// Headless planner check on an original walkmesh, without scripts or actors: the controlled body stands at --start, the
/// route planner (<see cref="ValidateDiscOpening.NavigateAim"/>) is asked for the way to --goal each frame, and the body
/// walks one frame toward the aim with the native walk step (<see cref="FieldWalkSurface.Step"/>, its probes and wall
/// slide) and the native move (<see cref="FieldInterpreter.Commit"/>: layers, heights, refusals). It passes when the body
/// stands within --tol of the goal. Args: --disc-image=IMG --field=N --start=X,Z[,LAYER[,Y]] --goal=X,Z[,LAYER]
/// [--box=ACTOR:X:Y:Z:W:D:H] [--frames=N] [--stride=UNITS] [--flags0=HEX] [--flags4=HEX] [--tol=N]. Geometry fixture only, not campaign play.
/// </summary>
public partial class FieldWalkPlannerProbe : Node
{
    public override void _Ready()
    {
        int result = 1;
        try
        {
            string Arg(string name, string fallback) => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith(name + "="))?[(name.Length + 1)..] ?? fallback;
            using var disc = XenoDisc.OpenImage(Arg("--disc-image", "/home/virant/dev/wol/xeno/disc1.bin"));
            var arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable());
            int field = int.Parse(Arg("--field", "0"));
            int[] start = Arg("--start", "0,0").Split(',').Select(int.Parse).ToArray(), goal = Arg("--goal", "0,0").Split(',').Select(int.Parse).ToArray();
            int frames = int.Parse(Arg("--frames", "600")), tol = int.Parse(Arg("--tol", "8"));
            double stride = double.Parse(Arg("--stride", "5"), System.Globalization.CultureInfo.InvariantCulture);
            var archive = FieldArchive.Load(disc, field); var mesh = new FieldWalkmesh(archive.Walkmesh);
            var host = new UnboundFieldHost { ControlledActor = 0, TriggerBlock = archive.Triggers, Atan2 = arctangent.Atan2 };
            host.Walkmesh = mesh;
            int layer = start.Length > 2 ? start[2] : 0;
            int triangle = mesh.Layers[layer].Surface(start[0], start[1], out int y);
            if (triangle < 0) throw new Exception($"field {field}: no layer {layer} floor at ({start[0]},{start[1]}).");
            if (start.Length > 3) y = start[3];
            host.Positions[0] = new Fixed3(start[0] << 16, y << 16, start[1] << 16); host.SetActorLayer(0, layer);
            var actor = host.Actor(0); actor.Height = 64; actor.Radius = 16; actor.Gravity = 0x10000; actor.Ground = (short)y; actor.Carrier = 0xff;
            for (int l = 0; l < mesh.Layers.Length - 1 && l < 4; l++) actor.Triangles[l] = (short)Math.Max(0, mesh.Layers[l].Surface(start[0], start[1], out _));
            actor.Triangles[layer] = (short)triangle; actor.Located = host.Positions[0];
            var vm = new FieldInterpreter(new FieldScript(archive.Script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host) { ActorsSettled = true };
            vm.Entities[0].Flags0 = Convert.ToUInt32(Arg("--flags0", "24430"), 16); vm.Entities[0].Flags4 = Convert.ToUInt32(Arg("--flags4", "4010400"), 16);
            actor.Material = unchecked((int)vm.WalkSurface!.MaterialOf(layer, triangle));
            // --box=ACTOR:X:Y:Z:W:D:H: a box actor (door, sign) the walk ends inside the talk reach of (RouteFieldTalk.BoxReached).
            int box = -1;
            if (Arg("--box", "") is { Length: > 0 } boxArg)
            {
                var b = boxArg.Split(':').Select(int.Parse).ToArray(); box = b[0];
                host.Positions[box] = new Fixed3(b[1] << 16, b[2] << 16, b[3] << 16);
                var words = host.Actor(box); words.Width = (ushort)b[4]; words.Depth = (ushort)b[5]; words.Height = (ushort)b[6];
                vm.Entities[box].Flags0 |= 0x2000; goal = new[] { b[1], b[3] };
            }
            string lastNote = "";
            for (int frame = 0; frame < frames; frame++)
            {
                var at = host.Positions[0]; int x = at.X >> 16, z = at.Z >> 16; layer = host.ActorLayer(0);
                if (box >= 0 ? RouteFieldTalk.BoxReached(host, box, at) : Math.Abs(x - goal[0]) <= tol && Math.Abs(z - goal[1]) <= tol && (goal.Length < 3 || goal[2] == layer))
                {
                    GD.Print($"FIELD_WALK_PROBE_PASS field={field} frame={frame} at=({x},{at.Y >> 16},{z}) layer={layer} tri={actor.Triangles[layer]}");
                    result = 0; break;
                }
                var aim = ValidateDiscOpening.NavigateAim(mesh, host, vm, at, goal[0], goal[1], -1, out _, box);
                string note = ValidateDiscOpening.NavigationNote;
                if (note != lastNote && (frame % 10 == 0 || !note.StartsWith(lastNote.Split(" aim=")[0])))
                { GD.Print($"FIELD_WALK_PROBE frame={frame} at=({x},{at.Y >> 16},{z}) layer={layer} tri={actor.Triangles[layer]} aim={aim} {note}"); lastNote = note; }
                if (aim is not { } to) { GD.Print($"FIELD_WALK_PROBE_FAIL field={field} frame={frame} no aim: {note}"); break; }
                double dx = to.X - at.X / 65536.0, dz = to.Z - at.Z / 65536.0, length = Math.Sqrt(dx * dx + dz * dz);
                if (length < 0.5) continue;
                int heading = -(short)host.Ratan2((int)(dz * 4096), (int)(dx * 4096)) & 0xfff;
                var step = new Fixed3((int)(Xeno.Battling.BattlingMath.Cos(heading) * stride * 16) & ~0xfff, 0, (int)(-Xeno.Battling.BattlingMath.Sin(heading) * stride * 16) & ~0xfff);
                var body = new FieldWalkSurface.Body { Flags0 = vm.Entities[0].Flags0, Flags4 = vm.Entities[0].Flags4, Layer = layer, Position = at,
                    WalkHeight = actor.WalkHeight, Elevation = actor.Elevation, Material = actor.Material };
                Array.Copy(actor.Triangles, body.Triangles, 4);
                var edge = default(FieldWalkSurface.Edge);
                bool ground = (vm.Entities[0].Flags0 & 0x41800) == 0;
                if (vm.WalkSurface.Step(body, ref step, heading, ground, false, ref edge) == -1) step = default;
                vm.Entities[0].Flags0 = body.Flags0; actor.WalkHeight = body.WalkHeight;
                actor.Velocity = step;
                vm.Commit(0, 0x7fffffff, 0);
            }
            if (result != 0) GD.Print($"FIELD_WALK_PROBE_FAIL field={field} at=({host.Positions[0].X >> 16},{host.Positions[0].Y >> 16},{host.Positions[0].Z >> 16}) layer={host.ActorLayer(0)}");
        }
        catch (Exception error) { GD.PrintErr($"FIELD_WALK_PROBE_FAIL {error}"); }
        GetTree().Quit(result);
    }
}
