using Godot;
using System;
using System.Globalization;

namespace Xeno.Tests;

/// <summary>
/// --map-drive=&lt;plan&gt;: after a story stage hands the party to the world map, play the map like a player. The plan is a
/// list separated by ';' of map-unit waypoints "x,z" steered toward with the d-pad (the direction of the eight whose
/// heading against the map camera points closest to the waypoint), "D" (cross: leave the Yggdrasil, 80090e14 -> 8008e0f0)
/// and "C" (circle in the exit the mover stands in). Random map battles are fought through MapBattlePlayer. Nothing is
/// written into the campaign or the map owner; the stage passes when the map hands over to --map-expect=&lt;field&gt;.
/// </summary>
public partial class ValidateTransport
{
    private static readonly (int Bits, string[] Actions)[] PadDirections =
    [
        (0x1000, ["ui_up"]), (0x3000, ["ui_up", "ui_right"]), (0x2000, ["ui_right"]), (0x6000, ["ui_down", "ui_right"]),
        (0x4000, ["ui_down"]), (0xc000, ["ui_down", "ui_left"]), (0x8000, ["ui_left"]), (0x9000, ["ui_up", "ui_left"]),
    ];

    private async System.Threading.Tasks.Task DriveWorldMap(TitleLoop loop, XenoWorld world, string plan, int expect, string? capture)
    {
        var scenes = GetNode<Wol.Engine.SceneManager>("/root/SceneManager"); var steps = plan.Split(';', StringSplitOptions.RemoveEmptyEntries); int step = 0;
        var battles = new MapBattlePlayer(); int stationary = 0, lastX = 0, lastZ = 0, shipFrames = 0, gearFrames = 0, pressedCross = 0, pressedCircle = 0; bool disembarked = false, shipShot = false, gearShot = false;
        for (int tick = 0; tick < 40000; tick++)
        {
            foreach (string action in new[] { "ui_up", "ui_down", "ui_left", "ui_right", "ui_accept", "ui_cancel" }) Input.ActionRelease(action);
            // The map's exit hands over with field.change (TitleLoop.ChangeField); the stage counts from that handover. A
            // destination that is not installed yet is reported as such: its load is the next stage's business.
            if (loop.FieldId == expect)
            {
                bool loaded = !loop.Paused && !scenes.IsTransitioning && IsInstanceValid(loop.FieldView) && loop.PresentationPrepared && loop.Failure == "";
                bool missing = loop.Failure.StartsWith("Missing installed field", StringComparison.Ordinal);
                if (loaded || missing)
                {
                    GD.Print($"XENO_YGGDRASIL_ROUTE_PASS from=1024 field={loop.FieldId} entry={loop.FieldEntry} loaded={(loaded ? 1 : 0)} progress={world.Variables.Read(0, false)} ship_frames={shipFrames} gear_frames={gearFrames} disembarked={(disembarked ? 1 : 0)} flags={world.WorldMap.Flags:x4} saved_yggdrasil={world.WorldMap.YggdrasilX},{world.WorldMap.YggdrasilZ},{world.WorldMap.YggdrasilHeading} mounted={string.Join(',', System.Linq.Enumerable.Select(world.Roster.Active, member => member.Mounted ? 1 : 0))} map_battles={battles.Battles} victories={battles.Victories} escapes={battles.Escapes} inputs_cross={pressedCross} inputs_circle={pressedCircle}");
                    if (missing) GD.Print("YGGMAP_NEXT_BLOCKER " + loop.Failure);
                    return;
                }
            }
            if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
            if (battles.Drive(loop, tick, "yggmap")) { loop._PhysicsProcess(1d / loop.SceneTickHz); if ((tick & 7) == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue; }
            if (loop.Paused || scenes.IsTransitioning || !IsInstanceValid(loop.FieldView) || !loop.PresentationPrepared || loop.FieldId != 1024 || loop.FieldView!.ScriptState?.WorldMap is not { } owner)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (!loop.Paused && IsInstanceValid(loop.FieldView)) loop._PhysicsProcess(1d / loop.SceneTickHz); continue;
            }
            var field = loop.FieldView.Field;
            if (owner.Ship is { } ship)
            {
                if (owner.Gear is { } gear) { if (gear.State == 1) gearFrames++; } else if (ship.State == 3) shipFrames++;
                disembarked |= owner.Gear != null;
                int x = owner.Gear?.X ?? ship.X, z = owner.Gear?.Z ?? ship.Z; bool ready = owner.Gear is { State: 1 } || owner.Gear == null && ship.State == 3;
                if (ready && step < steps.Length)
                {
                    string next = steps[step];
                    if (next == "D") { if (owner.Gear != null) step++; else if ((tick & 1) == 0) { Input.ActionPress("ui_cancel"); pressedCross++; } }
                    else if (next == "C") { if (owner.ShownRecord >= 0) { if ((tick & 1) == 0) { Input.ActionPress("ui_accept"); pressedCircle++; } } else throw new InvalidOperationException($"The map mover stands in no exit at {x >> 12},{z >> 12}."); }
                    else
                    {
                        var parts = next.Split(','); int tx = int.Parse(parts[0], CultureInfo.InvariantCulture), tz = int.Parse(parts[1], CultureInfo.InvariantCulture);
                        int dx = tx - (x >> 12), dz = tz - (z >> 12);
                        if (dx * dx + dz * dz <= 24 * 24) { step++; GD.Print($"YGGMAP_WAYPOINT step={step} at={x >> 12},{z >> 12} mover={(owner.Gear != null ? "gear" : "ship")}"); }
                        else
                        {
                            // The map camera's heading (8009bd3a) as the scene shows it; each pad direction moves along camera + offset.
                            var forward = -field.Camera.GlobalBasis.Z; double camera = Math.Atan2(forward.X, forward.Z);
                            double length = Math.Sqrt(dx * (double)dx + dz * (double)dz); double best = double.NegativeInfinity; string[] chosen = [];
                            for (int index = 0; index < PadDirections.Length; index++)
                            {
                                double heading = camera + index * Math.PI / 4;
                                double score = (Math.Sin(heading) * dx - Math.Cos(heading) * dz) / length;
                                if (score > best) { best = score; chosen = PadDirections[index].Actions; }
                            }
                            foreach (string action in chosen) Input.ActionPress(action);
                            stationary = x == lastX && z == lastZ ? stationary + 1 : 0; lastX = x; lastZ = z;
                            if (stationary > 300) throw new InvalidOperationException($"The map mover stopped at {x >> 12},{z >> 12} on its way to {next}.");
                        }
                    }
                }
            }
            loop._PhysicsProcess(1d / loop.SceneTickHz);
            if (capture != null && (shipFrames == 120 && owner.Gear == null && !shipShot || gearFrames == 12 && !gearShot) && DisplayServer.GetName() != "headless")
            {
                if (owner.Gear == null) shipShot = true; else gearShot = true;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var picture = GetViewport().GetTexture().GetImage(); picture.SavePng(capture + (owner.Gear == null ? ".ship.png" : ".gear.png"));
            }
            if ((tick & 7) == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (tick % 600 == 0) GD.Print($"YGGMAP_STEP tick={tick} field={loop.FieldId} step={step} ship={owner.Ship?.X >> 12},{owner.Ship?.Z >> 12} state={owner.Ship?.State:x} gear={owner.Gear?.X >> 12},{owner.Gear?.Z >> 12} gear_state={owner.Gear?.State:x} group={owner.ExitGroup} record={owner.ShownRecord} steps={owner.Steps}");
        }
        throw new InvalidOperationException($"The map drive did not reach field {expect} (step {step} of {steps.Length}).");
    }
}
