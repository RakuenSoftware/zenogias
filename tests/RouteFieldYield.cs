// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Field;
namespace Xeno.Tests;

/// <summary>
/// A player who meets another solid actor in a corridor steps back and lets it pass. Patrolling script actors (for example
/// the sewer's invisible box patrols) stop while the controlled actor stands inside their footprint and re-run their touch
/// handler every time it pushes, so continued pressing deadlocks both. This reads the native contact geometry only
/// (8008237c boxes: x ± +0x18, z ± +0x1c; other actors: the sum of both radii) and never moves or edits an actor.
/// </summary>
internal sealed class RouteFieldYield
{
    private const int TrailEvery = 30, TrailKeep = 64, MaxYieldsPerPoint = 12, BackTicks = 900, HoldTicks = 600;
    private readonly List<(double X, double Z)> _trail = new();
    private int _field = -1, _point = -1, _yields, _phase, _phaseTicks, _blocker = -1;
    private (double X, double Z) _retreat, _blockerAt, _aim;

    public bool Active => _phase != 0;
    public (double X, double Z) Retreat => _retreat;
    public int Blocker => _blocker;

    /// <summary>Keep the controlled actor's recent positions (one every 30 ticks) for retreating along a known walk.</summary>
    public void Observe(int field, int point, int tick, Fixed3 me)
    {
        if (field != _field) { _field = field; _trail.Clear(); _phase = 0; }
        if (point != _point) { _point = point; _yields = 0; }
        if (_phase == 0 && tick % TrailEvery == 0)
        {
            var here = (me.X / 65536.0, me.Z / 65536.0);
            if (_trail.Count == 0 || Distance(_trail[^1], here) >= 8) { _trail.Add(here); if (_trail.Count > TrailKeep) _trail.RemoveAt(0); }
        }
    }

    /// <summary>The solid actor (not the controlled one or its party) whose native footprint the next <paramref name="reach"/>
    /// units toward the aim enter, or -1.</summary>
    public static int Ahead(IFieldHost host, FieldInterpreter vm, Fixed3 me, double aimX, double aimZ, double reach = 48)
    {
        int controlled = host.ControlledActor;
        double length = Math.Sqrt(aimX * aimX + aimZ * aimZ); if (length < 1e-6) return -1;
        double ux = aimX / length, uz = aimZ / length, x = me.X / 65536.0, z = me.Z / 65536.0;
        var self = host.Actor(controlled); int radius = self.Radius;
        int feet = (short)(me.Y >> 16), head = feet - self.Height;
        var party = new HashSet<int>();
        for (int slot = 0; slot < 3; slot++) party.Add(host.PartyActor(slot));
        int best = -1; double nearest = double.MaxValue;
        for (int a = 0; a < vm.Entities.Length; a++)
        {
            if (a == controlled || party.Contains(a)) continue;
            var entity = vm.Entities[a];
            // 80084158: +0 bit 1 actors are skipped, +0 0x80 never blocks, model surfaces (+4 0x80) are floors.
            if ((entity.Flags0 & 0x81) != 0 || (entity.Flags4 & 0x80) != 0 || !host.TryActorPosition(a, out var at)) continue;
            var actor = host.Actor(a); int bottom = (short)(at.Y >> 16), top = bottom - actor.Height;
            if (bottom < head || feet < top) continue;
            double ax = (short)(at.X >> 16), az = (short)(at.Z >> 16);
            for (double d = 0; d <= reach; d += 4)
            {
                double px = x + ux * d, pz = z + uz * d;
                bool inside = (entity.Flags0 & 0x2000) != 0
                    ? Math.Abs(px - ax) <= actor.Width + radius && Math.Abs(pz - az) <= actor.Depth + radius
                    : (px - ax) * (px - ax) + (pz - az) * (pz - az) < (double)(radius + actor.Radius) * (radius + actor.Radius);
                if (!inside) continue;
                if (d < nearest) { nearest = d; best = a; }
                break;
            }
        }
        return best;
    }

    /// <summary>Start yielding to <paramref name="blocker"/>, met while heading (<paramref name="aimX"/>, <paramref name="aimZ"/>).
    /// A head-on blocker travels the same line, so the retreat is the latest walked trail point at least 72 units to the side
    /// of that line (the box half-size plus the body radius); failing that, the trail point farthest to the side. False when
    /// this route point has used its yields.</summary>
    public bool Begin(IFieldHost host, int blocker, Fixed3 me, double aimX, double aimZ)
    {
        if (_yields >= MaxYieldsPerPoint || !host.TryActorPosition(blocker, out var at)) return false;
        double length = Math.Sqrt(aimX * aimX + aimZ * aimZ); if (length < 1e-6) return false;
        _yields++; _blocker = blocker; _phase = 1; _phaseTicks = 0;
        _blockerAt = ((short)(at.X >> 16), (short)(at.Z >> 16));
        _aim = (aimX / length, aimZ / length);
        var here = (me.X / 65536.0, me.Z / 65536.0);
        double Side((double X, double Z) p) => Math.Abs((p.X - _blockerAt.X) * _aim.Z - (p.Z - _blockerAt.Z) * _aim.X);
        int pick = -1; double widest = -1;
        for (int i = _trail.Count - 1; i >= 0; i--)
        {
            if (Distance(_trail[i], here) < 24) continue;
            double side = Side(_trail[i]);
            if (side >= 72) { pick = i; break; }
            if (side > widest) { widest = side; pick = i; }
        }
        if (pick >= 0) _retreat = _trail[pick];
        else _retreat = (here.Item1 - _aim.X * 110, here.Item2 - _aim.Z * 110);
        return true;
    }

    /// <summary>The aim while yielding (a vector from the actor), or null to hold still. Done when the blocker no longer lies
    /// ahead on the route's heading (behind the actor, or 300 units away) or the hold expires.</summary>
    public (double X, double Z)? Step(IFieldHost host, Fixed3 me, out bool done, out string note)
    {
        done = false; _phaseTicks++;
        double x = me.X / 65536.0, z = me.Z / 65536.0;
        bool passed = !host.TryActorPosition(_blocker, out var at);
        if (!passed)
        {
            double bx = (short)(at.X >> 16) - x, bz = (short)(at.Z >> 16) - z;
            passed = Distance(((short)(at.X >> 16), (short)(at.Z >> 16)), _blockerAt) >= 40 && (bx * _aim.X + bz * _aim.Z < -48 || bx * bx + bz * bz > 300 * 300);
        }
        if (_phase == 1)
        {
            double dx = _retreat.X - x, dz = _retreat.Z - z;
            note = $"yield back blocker={_blocker} to=({_retreat.X:0},{_retreat.Z:0})";
            if (dx * dx + dz * dz > 12 * 12 && _phaseTicks < BackTicks && !passed) return (dx, dz);
            _phase = 2; _phaseTicks = 0;
        }
        note = $"yield hold blocker={_blocker}";
        if (passed || _phaseTicks >= HoldTicks) { done = true; _phase = 0; note += passed ? " passed" : " expired"; }
        return null;
    }

    private static double Distance((double X, double Z) a, (double X, double Z) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}
