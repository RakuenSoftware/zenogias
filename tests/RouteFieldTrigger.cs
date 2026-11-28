// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Battling;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno;

/// <summary>Test-driver geometry only. The VM remains the owner of trigger execution.</summary>
internal static class RouteFieldTrigger
{
    internal enum HeightMode { Unknown, Planar, Height, Mixed }
    internal readonly record struct Goal(int X, int Z, bool Height);
    internal readonly record struct Point(double X, double Z);
    private static FieldScript? _script;
    private static Dictionary<int, HeightMode> _modes = new();

    public static HeightMode Mode(FieldScript script, int quad)
    {
        if (!ReferenceEquals(_script, script))
        {
            _script = script; _modes = new();
            bool failed = false;
            var reached = Tests.BattleVm.FieldReach.Reach(script, (_, _) => failed = true);
            foreach (var pair in reached)
            {
                int op = pair.Value.Opcode.Code;
                if (op is not (0xc9 or 0xcb or 0x0a or 0xcc)) continue;
                int index = script.Code.Span[pair.Key + 1];
                var mode = op is 0xcb or 0xcc ? HeightMode.Height : HeightMode.Planar;
                if (_modes.TryGetValue(index, out var previous) && previous != mode) mode = HeightMode.Mixed;
                _modes[index] = mode;
            }
            // A partial source walk cannot establish which height test a quad uses.
            if (failed) _modes.Clear();
        }
        return _modes.GetValueOrDefault(quad, HeightMode.Unknown);
    }

    public static (int X, int Z) Center(byte[] block, int quad)
    {
        Check(block, quad); int x = 0, z = 0;
        for (int c = 0; c < 4; c++) { x += Word(block, quad, c * 6); z += Word(block, quad, c * 6 + 4); }
        return (x / 4, z / 4);
    }

    /// <summary>Original NCLIP halfplanes and strict CB/CC height band, also used for arrival rather than an eight-unit ball.</summary>
    public static bool Contains(byte[] block, int quad, int x, int y, int z, int height, bool withHeight)
    {
        Check(block, quad);
        if (withHeight && !(Word(block, quad, 2) < y && y - height < Word(block, quad, 2))) return false;
        int Corner(int c) => unchecked((Word(block, quad, c * 6 + 4) << 16) + Word(block, quad, c * 6));
        int point = unchecked((z << 16) + x);
        for (int c = 0; c < 4; c++) if (BattlingMath.NormalClip(Corner(c), Corner((c + 1) & 3), point) < 0) return false;
        return true;
    }

    /// <summary>One interior integer goal per intersected body triangle. Reachability/material policy is applied by the existing A*.</summary>
    public static Dictionary<int, Goal> Candidates(WalkmeshLayer[] layers, byte[] block, int quad, int height, HeightMode mode)
    {
        Check(block, quad);
        if (mode == HeightMode.Mixed)
        {
            var qualified = Candidates(layers, block, quad, height, HeightMode.Height);
            return qualified.Count > 0 ? qualified : Candidates(layers, block, quad, height, HeightMode.Planar);
        }
        var result = new Dictionary<int, Goal>(); var center = Center(block, quad);
        for (int layer = 0; layer < layers.Length - 1; layer++)
        {
            var walk = layers[layer];
            for (int triangle = 0; triangle < walk.Triangles.Length; triangle++)
            {
                var goal = Find(mode == HeightMode.Height);
                if (goal is { } found) result[layer << 16 | triangle] = found;

                Goal? Find(bool withHeight)
                {
                    var t = walk.Triangles[triangle];
                    Point Vertex(int i) => new(walk.Vertices[i * 3], walk.Vertices[i * 3 + 2]);
                    bool Valid(int x, int z)
                    {
                        int p = WalkmeshLayer.Pack(x, z);
                        if (BattlingMath.NormalClip(walk.Packed(t.A), walk.Packed(t.B), p) < 0 ||
                            BattlingMath.NormalClip(walk.Packed(t.B), walk.Packed(t.C), p) < 0 ||
                            BattlingMath.NormalClip(walk.Packed(t.C), walk.Packed(t.A), p) < 0) return false;
                        return Contains(block, quad, x, walk.Height(triangle, x, z), z, height, withHeight);
                    }
                    if (Valid(center.X, center.Z)) return new(center.X, center.Z, withHeight);
                    var polygon = new List<Point> { Vertex(t.A), Vertex(t.B), Vertex(t.C) };
                    for (int c = 0; c < 4 && polygon.Count > 0; c++)
                    {
                        var a = new Point(Word(block, quad, c * 6), Word(block, quad, c * 6 + 4));
                        int next = (c + 1) & 3;
                        var b = new Point(Word(block, quad, next * 6), Word(block, quad, next * 6 + 4));
                        polygon = Clip(polygon, p => (b.X - a.X) * (p.Z - a.Z) - (b.Z - a.Z) * (p.X - a.X));
                    }
                    if (withHeight && polygon.Count > 0)
                    {
                        var a = Vertex(t.A); var b = Vertex(t.B); var c = Vertex(t.C);
                        double ay = walk.Vertices[t.A * 3 + 1], by = walk.Vertices[t.B * 3 + 1], cy = walk.Vertices[t.C * 3 + 1];
                        double determinant = (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X);
                        if (Math.Abs(determinant) < 1e-9) return null;
                        double dx = ((by - ay) * (c.Z - a.Z) - (cy - ay) * (b.Z - a.Z)) / determinant;
                        double dz = ((b.X - a.X) * (cy - ay) - (c.X - a.X) * (by - ay)) / determinant;
                        double Y(Point p) => ay + dx * (p.X - a.X) + dz * (p.Z - a.Z);
                        int top = Word(block, quad, 2);
                        polygon = Clip(polygon, p => Y(p) - top - 0.5);
                        polygon = Clip(polygon, p => top + height - 0.5 - Y(p));
                    }
                    if (polygon.Count < 3) return null;
                    double area = 0, sx = 0, sz = 0;
                    for (int i = 0; i < polygon.Count; i++)
                    {
                        var a = polygon[i]; var b = polygon[(i + 1) % polygon.Count]; double cross = a.X * b.Z - b.X * a.Z;
                        area += cross; sx += (a.X + b.X) * cross; sz += (a.Z + b.Z) * cross;
                    }
                    if (Math.Abs(area) < 1e-8) return null;
                    int cx = (int)Math.Round(sx / (3 * area)), cz = (int)Math.Round(sz / (3 * area));
                    // The final test uses the native integer plane/NCLIP, including packed-coordinate rounding at axes.
                    foreach (int radius in new[] { 0, 1, 2 })
                        for (int dx = -radius; dx <= radius; dx++) for (int dz = -radius; dz <= radius; dz++)
                            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) == radius && Valid(cx + dx, cz + dz))
                                return new(cx + dx, cz + dz, withHeight);
                    return null;
                }
            }
        }
        return result;
    }

    public static int ReachableFallback(Dictionary<int, Goal> goals, IReadOnlyDictionary<int, double> cost)
    {
        int reached = -1; double best = double.MaxValue;
        foreach (var pair in goals)
            if (cost.TryGetValue(pair.Key, out double walked) && walked < best) { best = walked; reached = pair.Key; }
        return reached;
    }

    internal static List<Point> Clip(List<Point> polygon, Func<Point, double> side)
    {
        var result = new List<Point>();
        if (polygon.Count == 0) return result;
        var previous = polygon[^1]; double before = side(previous);
        foreach (var point in polygon)
        {
            double after = side(point);
            if ((before >= 0) != (after >= 0))
            {
                double t = before / (before - after);
                result.Add(new(previous.X + (point.X - previous.X) * t, previous.Z + (point.Z - previous.Z) * t));
            }
            if (after >= 0) result.Add(point);
            previous = point; before = after;
        }
        return result;
    }

    private static short Word(byte[] block, int quad, int offset) => BitConverter.ToInt16(block, quad * FieldInterpreter.TriggerQuadSize + offset);
    private static void Check(byte[] block, int quad)
    {
        if (quad < 0 || ((long)quad + 1) * FieldInterpreter.TriggerQuadSize > block.Length) throw new ArgumentException($"No trigger quad {quad} in {block.Length} bytes.");
    }
}
