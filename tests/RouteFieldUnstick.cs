// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Xeno.Field;
namespace Xeno.Tests;

/// <summary>
/// When the planned pad direction makes no progress (the walkmesh model and the native mover disagree near walls, stair
/// mouths and pillars), a player tries the neighbouring directions. Each candidate, best-aligned with the aim first, is
/// held for a short probe; the first one the native movement actually carries toward the aim is kept for a while before
/// the navigator takes over again. Movement is judged only by the actor's real position.
/// </summary>
internal sealed class RouteFieldUnstick
{
    private const int ProbeTicks = 24, KeepTicks = 45;
    /// <summary>A height change (units) that ends a probe or a kept direction: the body is stepping off a ledge or onto stairs
    /// the walkmesh plan did not choose, and holding on would carry it to another level.</summary>
    private const int LevelChange = 6;
    private const double Progress = 6;
    private string[] _order = [];
    private int _index, _ticks, _keep;
    private string? _chosen;
    private (double X, double Z) _start, _aim;
    private int _startY;

    public bool Active { get; private set; }

    public void Begin(IReadOnlyDictionary<string, (double X, double Z)> ways, double aimX, double aimZ, Fixed3 me)
    {
        double length = Math.Sqrt(aimX * aimX + aimZ * aimZ); if (length < 1e-6) return;
        _aim = (aimX / length, aimZ / length);
        double Dot((double X, double Z) way) { double l = Math.Sqrt(way.X * way.X + way.Z * way.Z); return l < 1e-6 ? -2 : (way.X * _aim.X + way.Z * _aim.Z) / l; }
        _order = ways.Where(pair => Dot(pair.Value) > -0.2).OrderByDescending(pair => Dot(pair.Value)).Select(pair => pair.Key).ToArray();
        if (_order.Length == 0) return;
        Active = true; _index = 0; _ticks = 0; _chosen = null; _keep = 0;
        _start = (me.X / 65536.0, me.Z / 65536.0); _startY = me.Y >> 16;
    }

    /// <summary>Stop probing or holding (the caller's goal was reached another way).</summary>
    public void Cancel() => Active = false;

    /// <summary>The pad direction to hold this tick; Active turns false once a kept direction expires or every probe fails.</summary>
    public string? Step(Fixed3 me, out string note)
    {
        note = "";
        if (!Active) return null;
        if (Math.Abs((me.Y >> 16) - _startY) > LevelChange)
        {
            Active = false; note = $"unstick stopped level-change dy={(me.Y >> 16) - _startY} dir={_chosen ?? _order[_index]}";
            return null;
        }
        if (_chosen != null)
        {
            if (--_keep <= 0) { Active = false; note = $"unstick done kept={_chosen}"; }
            return _chosen;
        }
        double x = me.X / 65536.0, z = me.Z / 65536.0;
        if (++_ticks >= ProbeTicks)
        {
            double moved = (x - _start.X) * _aim.X + (z - _start.Z) * _aim.Z;
            if (moved > Progress) { _chosen = _order[_index]; _keep = KeepTicks; note = $"unstick chose={_chosen} progress={moved:0}"; return _chosen; }
            note = $"unstick refused={_order[_index]} progress={moved:0}";
            if (++_index >= _order.Length) { Active = false; note += " exhausted"; return null; }
            _ticks = 0; _start = (x, z);
        }
        return _order[_index];
    }
}
