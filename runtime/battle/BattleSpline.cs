// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace Xeno.Battle;

/// <summary>
/// 800c08cc(count, points, callback), the battle's spline walk, for five control points (the ribbon's, 800b56e4): kind 0
/// over points 0..3 at steps 0..7, then kind 4 over points 1..4 at steps 0..7 (its step 0 joined to the last point drawn),
/// then point 4 itself; the callback gets each pair of consecutive points (16 segments). A point (800c0d18) is the sum over
/// the four points of GPF with sf 1: (weight * p) &gt;&gt; 12 per axis, saturated to s16 (weights 4096 = 1, rows summing to
/// 16384), the sum shifted right by 2 (800c0f40..800c0f5c); the last point is the control point itself.
/// </summary>
public static class BattleSpline
{
    public static (int X, int Y, int Z) Point(int[] weights, int kind, int step, ReadOnlySpan<(short X, short Y, short Z)> points)
    {
        int x = 0, y = 0, z = 0;
        static int Gpf(int w, int p) => Math.Clamp((int)(((long)w * p) >> 12), -0x8000, 0x7fff);
        for (int j = 0; j < 4; j++)
        {
            int w = weights[(kind * 8 + step) * 4 + j];
            x += Gpf(w, points[j].X); y += Gpf(w, points[j].Y); z += Gpf(w, points[j].Z);
        }
        return (x >> 2, y >> 2, z >> 2);
    }

    public static List<((int X, int Y, int Z) From, (int X, int Y, int Z) To)> Segments(int[] weights, ReadOnlySpan<(short X, short Y, short Z)> points)
    {
        if (points.Length != 5) throw new ArgumentException($"800c08cc is ported for five control points (the ribbon's); {points.Length} given.");
        var segments = new List<((int, int, int), (int, int, int))>(16);
        var last = Point(weights, 0, 0, points[..4]);
        for (int step = 1; step < 8; step++) { var next = Point(weights, 0, step, points[..4]); segments.Add((last, next)); last = next; }
        for (int step = 0; step < 8; step++) { var next = Point(weights, 4, step, points[1..5]); segments.Add((last, next)); last = next; }
        segments.Add((last, (points[4].X, points[4].Y, points[4].Z)));
        return segments;
    }
}
