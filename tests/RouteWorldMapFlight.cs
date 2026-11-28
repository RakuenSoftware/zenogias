// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace Xeno.Tests;

/// <summary>
/// Steering the flying Yggdrasil (phase 2, the pad read 80090fb4 in <see cref="WorldMapShip"/>) as a player flies it: left /
/// right (0x8000 / 0x2000) turn the heading through the turn rate +0x5c (±0x10000, 0x1000 a frame while held, 0x1200 a frame
/// back to 0 when released), square (0x80) speeds up by 0x1000 a frame to the type's speed and released the speed decays
/// 0x1000 a frame. Up / down pitch the hull and are never held. Cross lands only at speed 0 and roll 0 (80091364..80091414),
/// so the final point is approached slowly enough to stop on it. Only the live hull's words are read.
/// </summary>
internal static class RouteWorldMapFlight
{
    /// <summary>A waypoint before the last counts as passed within this many map units (the hull turns wide at speed).</summary>
    internal const int PassReach = 96;
    /// <summary>The last waypoint counts as reached at rest within this many map units.</summary>
    internal const int StopReach = 64;

    /// <summary>The flying hull (phase 2), or null.</summary>
    internal static WorldMapShip? Flying(WorldMapEncounters? map) => map?.Ship is { State: 2 } ship ? ship : null;

    /// <summary>Frames square was held without the hull gaining speed (a cylinder's rim refuses every step, 8008ecd0), and the
    /// frames left of the turn away from it.</summary>
    private static int _refused, _escape;
    private static (double X, double Z) _away;
    /// <summary>The flight crosses every terrain (passability rows 6 / 7): from the hull it aims straight at the farthest planned
    /// point whose straight way passes every registered cylinder (the planner's detours only matter near them).</summary>
    internal static int FarthestClear(IReadOnlyList<(int X, int Z)> points, int from, (double X, double Z) at, IReadOnlyList<(int X, int Z, int Reach)> obstacles)
    {
        for (int k = points.Count - 1; k > from; k--)
        {
            bool clear = true;
            foreach (var (ox, oz, reach) in obstacles)
            {
                // The segment's nearest approach to the cylinder's centre.
                double sx = points[k].X - at.X, sz = points[k].Z - at.Z, length = sx * sx + sz * sz;
                double t = length == 0 ? 0 : Math.Clamp(((ox - at.X) * sx + (oz - at.Z) * sz) / length, 0, 1);
                double nx = at.X + t * sx - ox, nz = at.Z + t * sz - oz;
                if (nx * nx + nz * nz < (double)reach * reach) { clear = false; break; }
            }
            if (clear) return k;
        }
        return from;
    }

    /// <summary>Set when a turn away from a cylinder ends: the leg is planned again from where the hull now flies.</summary>
    internal static bool Replan { get; set; }

    /// <summary>The buttons for this frame toward (dx, dz) (map units from the hull); <paramref name="arrived"/> once the hull
    /// stands still at the last point. <paramref name="obstacles"/> are the registered cylinders (<see cref="RouteWorldMapPath.Obstacles"/>).</summary>

    /// <summary>The height above the ground (map units, y up negative) the hull flies at to meet a moving object's cylinder:
    /// the object stands 0x30 below its ground with height 0xb0 (the Thames, 80088518..80088534) and the hull's own height is
    /// 0x20 (8008c040), so the hull must be within 0x80 above the ground; the flying mover's floor is 0x20 above it (80095e04).</summary>
    internal const int ObjectLift = -0x50;

    internal static string? Steer(WorldMapShip ship, double dx, double dz, bool last, IReadOnlyList<(int X, int Z, int Reach)> obstacles, out bool arrived, out string note,
        int? lift = null, WorldMapPackage? map = null)
    {
        double distance = Math.Sqrt(dx * dx + dz * dz);
        int speed = ship.Speed >> 12, rate = ship.FlightWords()[1] >> 12;
        // Held against a cylinder (the hull stays at its rim): fly away from the nearest one for a while, then aim again.
        if (_escape == 0 && _refused > 20)
        {
            double best = double.MaxValue; int hx = ship.X >> 12, hz = ship.Z >> 12;
            foreach (var (ox, oz, _) in obstacles)
            {
                double d = Math.Sqrt((double)(hx - ox) * (hx - ox) + (double)(hz - oz) * (hz - oz));
                if (d < best && d > 0) { best = d; _away = ((hx - ox) / d, (hz - oz) / d); }
            }
            if (best == double.MaxValue) _away = (-dx / Math.Max(1, distance), -dz / Math.Max(1, distance));
            _escape = 120; _refused = 0;
        }
        if (_escape > 0) { if (--_escape == 0) Replan = true; dx = _away.X * 512; dz = _away.Z * 512; distance = 512; last = false; }
        // Velocity (rsin h, -rcos h): the heading that points at the goal.
        int wanted = (int)Math.Round(Math.Atan2(dx, -dz) * 2048 / Math.PI) & 0xfff;
        int error = ((wanted - ship.Heading + 0x800) & 0xfff) - 0x800;
        // Only the last point ends the step; the driver passes the others (FarthestClear, PassReach).
        arrived = last && distance < StopReach && ship.Speed == 0 && ship.Roll == 0;
        // Height: up (0x1000) pitches the nose down and the hull sinks (+0x70 > 0, 8009113c), down (0x4000) climbs.
        string? pitch = null; int height = 0;
        if (lift is int wantedLift && map != null)
        {
            height = (ship.Y - map.GroundHeight(ship.X, ship.Z)) >> 12;
            if (height < wantedLift - 12) pitch = "ui_up"; else if (height > wantedLift + 12) pitch = "ui_down";
        }
        note = $"heading={ship.Heading} wanted={wanted} error={error} rate={rate} speed={speed} roll={ship.Roll} distance={distance:0}{(lift != null ? $" lift={height}/{lift}" : "")}{(_escape > 0 ? $" escaping={_escape}" : "")}";
        if (arrived) return null;
        // Turning: hold toward the goal until the rate's run-out (rate² / 2 at 1.125 a frame) would reach it.
        string? turn = null;
        double runOut = rate * rate / 2.25 + 4;
        if (error > 0 && (rate <= 0 || error > runOut)) turn = "ui_right";
        else if (error < 0 && (rate >= 0 || -error > runOut)) turn = "ui_left";
        if (last && distance < StopReach) turn = null;   // at the point: only stop and level
        // Speed: on course, and still able to stop (speed² / 2) before the last point.
        // Close to the heading before speeding up: the hull turns wide at speed.
        bool fast = Math.Abs(error) < 0x100 && (!last || (speed + 1) * (speed + 2) / 2.0 < distance - StopReach / 2);
        if (fast && ship.Speed == 0) _refused++; else if (ship.Speed != 0) _refused = 0;
        string? Join(params string?[] buttons) { var held = new List<string>(); foreach (var b in buttons) if (b != null) held.Add(b); return held.Count == 0 ? null : string.Join('+', held); }
        return Join(pitch, turn, fast ? "field_jump" : null);
    }
}
