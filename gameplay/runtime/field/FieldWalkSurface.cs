// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Battling;
using Xeno.Disc;

namespace Xeno.Field;

/// <summary>
/// The field overlay's walk-surface routines over the field's walkmesh (the one walkmesh reader, <see cref="FieldWalkmesh"/>;
/// 800afb18..800afb54 as 80071198..80071280 load it): the triangle under a point (8007b1c4), the material word under an
/// actor (80080968), the walk step along the surface (8007b814 / 8007bac0 with their crossings 8007c694 / 8007bef4 and the
/// wall slide 8007b6c4) and one layer's surface under a moving actor (8007d3d4). They read and write the script entity's
/// own words: +0 / +4 flags, +8..+0xe the triangle of each walk layer, +0x10 the layer, +0x20..+0x28 the position (16.16),
/// +0x30..+0x38 the velocity, +0x72 the walk height, +0xec the held height. The engine is only told the result.
/// </summary>
public sealed class FieldWalkSurface
{
    public FieldWalkmesh Mesh { get; }
    /// <summary>Diagnostic seam: the walk reports why a step was refused. Null (the default) costs nothing.</summary>
    public static Action<string>? Trace;

    private readonly Func<int, int, int> _ratan2;

    public FieldWalkSurface(FieldWalkmesh mesh, Func<int, int, int> ratan2) { Mesh = mesh; _ratan2 = ratan2; }

    /// <summary>800afb54: the walkmesh's layer count (the bodies use layers 0 .. count - 2; the last is the camera's).</summary>
    public int Layers => Mesh.Layers.Length;

    /// <summary>A wall edge the crossings hand back (7 halfwords: x0 y0 z0, pad, x1 y1 z1).</summary>
    public struct Edge { public short X0, Y0, Z0, X1, Y1, Z1; }

    /// <summary>The words of the script entity the routines read and write.</summary>
    public sealed class Body
    {
        public uint Flags0, Flags4;
        public int Layer;
        public short[] Triangles = new short[4];
        public Fixed3 Position, Velocity;
        public short WalkHeight, Elevation;
        public int Material;
    }

    /// <summary>8007b1c4(x, z, layer): the first triangle of the layer whose three NCLIPs with the point are not negative, its
    /// height and plane normal (8007b07c). Retail returns triangle 0 with the point and normal zeroed when none holds it.</summary>
    public int Locate(int layer, int x, int z, out int height, out (int X, int Y, int Z) normal)
    {
        var walk = Mesh.Layers[layer];
        int found = walk.Surface(x, z, out height);
        if (found < 0) { height = 0; normal = default; return 0; }
        normal = walk.Normal(found);
        return found;
    }

    /// <summary>80080968: the material word of the actor's triangle on its layer (+8 + 2 * layer), 0 while +4 bit (layer + 3)
    /// frees the layer.</summary>
    public int Material(uint flags4, int layer, short triangle)
    {
        if (((flags4 >> ((layer + 3) & 31)) & 1) != 0) return 0;
        return unchecked((int)MaterialOf(layer, triangle));
    }

    /// <summary>The material word of a triangle of a layer (800afb20[triangle +0xc]).</summary>
    public uint MaterialOf(int layer, int triangle)
    {
        var walk = Layer(layer);
        if ((uint)triangle >= (uint)walk.Triangles.Length) throw new InvalidOperationException($"80080968: triangle {triangle} is outside walk layer {layer}'s {walk.Triangles.Length} triangles.");
        int material = walk.Triangles[triangle].Material;
        if (material >= Mesh.Materials.Length) throw new InvalidOperationException($"80080968: material {material} of layer {layer} triangle {triangle} is past the walkmesh's {Mesh.Materials.Length} material words.");
        return Mesh.Materials[material];
    }

    private WalkmeshLayer Layer(int layer)
    {
        if ((uint)layer >= (uint)Mesh.Layers.Length) throw new InvalidOperationException($"The walk surface has {Mesh.Layers.Length} layers; layer {layer} (+0x10) has no triangles (800afb24 + 4 * layer).");
        return Mesh.Layers[layer];
    }

    /// <summary>The material mask of 8007bef4 / 8007c694 / 8007d3d4: none while +4 bit (layer + 3) frees the layer or 800b21cc
    /// suspends the party, else every bit.</summary>
    private static uint Mask(uint flags4, int layer, bool suspended) => ((flags4 >> ((layer + 3) & 31)) & 1) != 0 || suspended ? 0u : 0xffffffffu;

    /// <summary>One step of the walk across the layer's triangles from <paramref name="start"/> toward the point (packed): the
    /// NCLIP outcome of the three edges picks the neighbour (a vertex region by the side of the line from the old point).</summary>
    private static short Cross(WalkmeshTriangle t, WalkmeshLayer walk, int point, int old, ref int edge)
    {
        int a = walk.Packed(t.A), b = walk.Packed(t.B), c = walk.Packed(t.C);
        int bits = (BattlingMath.NormalClip(a, b, point) < 0 ? 1 : 0) | (BattlingMath.NormalClip(b, c, point) < 0 ? 2 : 0) | (BattlingMath.NormalClip(c, a, point) < 0 ? 4 : 0);
        edge = bits;
        switch (bits)
        {
            case 0: return short.MaxValue;   // inside: the caller's loop ends here
            case 1: return t.AB;
            case 2: return t.BC;
            case 3: if (BattlingMath.NormalClip(b, point, old) < 0) { edge = 1; return t.AB; } edge = 2; return t.BC;
            case 4: return t.CA;
            case 5: if (BattlingMath.NormalClip(a, point, old) < 0) { edge = 4; return t.CA; } edge = 1; return t.AB;
            case 6: if (BattlingMath.NormalClip(c, point, old) >= 0) { edge = 4; return t.CA; } edge = 2; return t.BC;
            default: return -1;
        }
    }

    /// <summary>The wall edge of triangle <paramref name="triangle"/> the walk crossed (1 = A-B, 2 = B-C, 4 = C-A); false (the
    /// edge left as it was) for any other outcome.</summary>
    private static bool WallEdge(WalkmeshLayer walk, int triangle, int crossed, ref Edge edge)
    {
        var t = walk.Triangles[triangle];
        (int from, int to) = crossed switch { 1 => (t.A, t.B), 2 => (t.B, t.C), 4 => (t.C, t.A), _ => (-1, -1) };
        if (from < 0) return false;
        var v = walk.Vertices;
        edge.X0 = v[from * 3]; edge.Y0 = v[from * 3 + 1]; edge.Z0 = v[from * 3 + 2];
        edge.X1 = v[to * 3]; edge.Y1 = v[to * 3 + 1]; edge.Z1 = v[to * 3 + 2];
        return true;
    }

    /// <summary>
    /// 8007c694 (<paramref name="steep"/> false) and 8007bef4 (true): the point position + step (whole units) is walked to
    /// from the actor's triangle on its layer over at most 0x20 crossings. Every triangle entered (and the start one when the
    /// point stays in it) is tested against the actor's classes with its material word masked (<see cref="Mask"/>): 8007c694
    /// stops at jump classes (+0 bits 9..10 against material bits 3..4) and movement classes (+0 bits 8..10 against bits
    /// 5..7), 8007bef4 at movement classes and, unless the start triangle is steep itself, at a steep triangle (0x400000)
    /// whose height at the point is above the feet; both at 0x800000 on layer 0. A stop or the crossing limit hands back the
    /// last crossed edge (-1); arriving gives 0 and, when <paramref name="height"/> is set, the triangle's height at the
    /// point. 8007bef4 also hands back the last masked material word.
    /// </summary>
    private int Walk(Fixed3 step, Body body, bool suspended, bool steep, bool height, ref Edge edge, out (short X, short Y, short Z) point, out uint material)
    {
        point = default; material = 0;
        int layer = body.Layer; var walk = Layer(layer);
        short current = body.Triangles[layer];
        if (current == -1) return -1;
        int ax = unchecked(body.Position.X + step.X) >> 16, az = unchecked(body.Position.Z + step.Z) >> 16;
        point = ((short)ax, 0, (short)az);
        int target = unchecked((ax << 16) + az), old = unchecked(((body.Position.X >> 16) << 16) + (body.Position.Z >> 16));
        uint mask = Mask(body.Flags4, layer, suspended);
        bool startSteep = steep && (MaterialOf(layer, current) & mask & 0x400000) != 0;
        int count = 0, crossed = 0, previous = current;
        while (true)
        {
            previous = current;
            if ((uint)current >= (uint)walk.Triangles.Length) throw new InvalidOperationException($"Walk layer {layer} has no triangle {current} (8007c694 / 8007bef4).");
            short next = Cross(walk.Triangles[current], walk, target, old, ref crossed);
            if (next == short.MaxValue) count = 0xff; else current = next;
            if (current != -1)
            {
                // The triangle's material, masked (8007c984 / 8007c248; retail reads the row before the table for -1, which can only
                // stop the walk the same way).
                uint m = MaterialOf(layer, current) & mask;
                if (steep) material = m;
                bool stop = (((body.Flags0 >> 8) & 7) & (m >> 5)) != 0 || ((m & 0x800000) != 0 && layer == 0);
                string why = stop ? "class" : "";
                if (!steep && (((body.Flags0 >> 9) & 3) & (m >> 3)) != 0) { stop = true; why = "jumpclass"; }
                if (!stop && steep && (m & 0x400000) != 0 && !startSteep)
                {
                    point.Y = (short)walk.Height(current, point.X, point.Z);
                    if (point.Y < (short)(body.Position.Y >> 16)) { stop = true; why = $"steep(h={point.Y}<feet={(short)(body.Position.Y >> 16)})"; }
                }
                Trace?.Invoke($"cross T{current} mat={m:x8} why={why} stop={stop} layer={layer}");
                if (stop) current = -1;
            }
            if (current == -1) break;
            if (++count >= 0x20) break;
        }
        if (current == -1 || count == 0x20)
        {
            WallEdge(walk, previous, crossed, ref edge);
            Trace?.Invoke($"walk blocked layer={layer} from=T{previous} crossed={crossed} edge=({edge.X0},{edge.Y0},{edge.Z0})->({edge.X1},{edge.Y1},{edge.Z1}) count={count} matFrom={MaterialOf(layer, previous):x8} feet={(body.Position.Y >> 16)} point=({ax},{az}) startSteep={startSteep} classes={(body.Flags0 >> 8) & 7}");
            return -1;
        }
        if (height) point.Y = (short)walk.Height(current, point.X, point.Z);
        return 0;
    }

    /// <summary>
    /// Read-only admission through the existing native crossing routine, before wall sliding: 0 reaches the requested
    /// point and -1 meets a blocked crossing or its 32-crossing limit. The input body and step are unchanged.
    /// Grounded crossings use 8007bef4's final-point plane/feet test; airborne crossings use 8007c694.
    /// A successful <see cref="Step"/> can instead have slid along a wall and does not imply this admission succeeded.
    /// </summary>
    public int CheckCrossing(Body body, Fixed3 step, bool ground, bool suspended)
    {
        var edge = default(Edge);
        return Walk(step, body, suspended, ground, false, ref edge, out _, out _);
    }

    /// <summary>Read-only pre-slide admission: the same ordered probes as <see cref="Step"/>, followed by the
    /// requested crossing. Returns -1 if a probe or crossing blocks, even when Step could slide and return 0.
    /// The body and step are unchanged; this does not resolve the final motion or its height.</summary>
    public int CheckStep(Body body, Fixed3 step, int direction, bool ground, bool suspended)
    {
        var edge = default(Edge);
        if (ProbeBlocked(body, step, direction, ground, suspended, ref edge)) return -1;
        return Walk(step, body, suspended, ground, false, ref edge, out _, out _);
    }

    /// <summary>8007b6c4(direction, edge, &amp;vector): the step slides along the wall edge. The angle between the walk direction
    /// (0xc00 - direction) and the edge's (-ratan2(dz, dx)) within 0x80 of a right angle stops it; otherwise the step keeps
    /// its x/z length (80099a4c of the step &gt;&gt; 12) along the edge's VectorNormal, pointing the way the walk goes.</summary>
    private void Slide(int direction, Edge edge, ref Fixed3 vector)
    {
        int turn = (0xc00 - (short)direction) & 0xfff;
        int along = -_ratan2(edge.Z1 - edge.Z0, edge.X1 - edge.X0) & 0xfff;
        turn = (turn + along) & 0xfff;
        if ((uint)(turn - 0x80) >= 0xf01) { Trace?.Invoke($"slide blocked turn={turn:x4} edge=({edge.X0},{edge.Z0})->({edge.X1},{edge.Z1})"); vector = default; return; }
        int dx, dz;
        if (turn < 0x800) { dx = edge.X0 - edge.X1; dz = edge.Z0 - edge.Z1; } else { dx = edge.X1 - edge.X0; dz = edge.Z1 - edge.Z0; }
        BattlingMath.Normalize(dx, 0, dz, out var n);
        int length = Root(vector.X >> 12, vector.Z >> 12);
        vector = new(unchecked(n.X * length), 0, unchecked(n.Z * length));
    }

    /// <summary>80099a4c: SquareRoot0 of the s16 squares (Square0 8004a414) of x and z.</summary>
    private static int Root(int x, int z) => BattlingMath.SquareRoot0(unchecked((short)x * (short)x + (short)z * (short)z));

    private Fixed3 Probe(Fixed3 step, int angle) => new(unchecked(step.X + (BattlingMath.Cos(angle) << 6)), step.Y, unchecked(step.Z - (BattlingMath.Sin(angle) << 6)));

    private bool ProbeBlocked(Body body, Fixed3 step, int direction, bool ground, bool suspended, ref Edge edge)
    {
        int angle = (short)direction;
        if (!ground)
            return Walk(Probe(step, angle & 0xfff), body, suspended, false, false, ref edge, out _, out _) == -1
                || Walk(Probe(step, (angle - 0x100) & 0xfff), body, suspended, false, false, ref edge, out _, out _) == -1
                || Walk(Probe(step, (angle + 0x100) & 0xfff), body, suspended, false, false, ref edge, out _, out _) == -1;
        return Walk(Probe(step, (angle - 0x100) & 0xfff), body, suspended, true, false, ref edge, out _, out _) == -1
            || Walk(Probe(step, (angle + 0x100) & 0xfff), body, suspended, true, false, ref edge, out _, out _) == -1
            || Walk(Probe(step, direction & 0xfff), body, suspended, true, false, ref edge, out _, out _) == -1;
    }

    /// <summary>
    /// 8007b814 (in the air, held, carried: +0 &amp; 0x41800, a carrier +0x74, or 800adb98) and 8007bac0 (on the ground): the step
    /// along the walk surface. Probes four units ahead of the step in the direction and 0x100 to each side (8007b814: ahead,
    /// left, right; 8007bac0: left, right, ahead) through the crossing; any blocked probe makes the step slide along the wall
    /// edge it met (8007b6c4). The step itself then crosses with the height; -1 (blocked) when it cannot. 8007b814 holds a +0
    /// 0x40000 actor at +0xec and refuses a point above the actor (800adb98 is only cleared, 800707c0). 8007bac0 re-aims a
    /// step that climbs, lands on a slide surface (0x200000), meets a slope / slip while on one, or drops less than 0x40, at
    /// the target point in three dimensions with its x/z length (80099a4c), crosses again and marks +0 0x4000000. Either way
    /// the step's y becomes the drop to the point and +0x72 the point's height. <paramref name="edge"/> is the caller's wall
    /// buffer (80082bb8's stack), kept across the probes.
    /// </summary>
    public int Step(Body body, ref Fixed3 step, int direction, bool ground, bool suspended, ref Edge edge)
    {
        int angle = (short)direction;
        Fixed3 vector = step; bool slide;
        if (!ground)
        {
            slide = ProbeBlocked(body, step, direction, false, suspended, ref edge);
            if (slide) Slide(angle, edge, ref vector);
            if (Walk(vector, body, suspended, false, true, ref edge, out var point, out _) == -1) { Trace?.Invoke($"airborne walk blocked feet={(body.Position.Y >> 16)} vec=({vector.X},{vector.Z})"); return -1; }
            if ((body.Flags0 & 0x40000) != 0) point.Y = body.Elevation;
            else if (unchecked(point.Y << 16) < body.Position.Y) { Trace?.Invoke($"airborne landing blocked point=({point.X},{point.Y},{point.Z}) feet={(body.Position.Y >> 16)} vec=({vector.X},{vector.Z})"); return -1; }
            return Arrive(body, ref step, vector, point.Y);
        }
        slide = ProbeBlocked(body, step, direction, true, suspended, ref edge);
        if (slide) Slide(angle, edge, ref vector);
        Trace?.Invoke($"ground step dir={direction} slide={slide} vec=({vector.X},{vector.Z}) edge=({edge.X0},{edge.Z0})->({edge.X1},{edge.Z1}) tri=L{body.Layer}:T{body.Triangles[body.Layer]} at=({body.Position.X >> 16},{body.Position.Y >> 16},{body.Position.Z >> 16}) mat={body.Material:x8}");
        if (Walk(vector, body, suspended, true, true, ref edge, out var at, out uint material) == -1) return -1;
        int feet = (short)(body.Position.Y >> 16);
        bool aim = at.Y < feet || (material & 0x200000) != 0
            || ((material & 0x420000) != 0 ? (body.Material & 0x420000) != 0 : at.Y < feet + 0x40);
        if (aim)
        {
            // 8007bd08: the step toward the point in three dimensions, normalized and scaled by its x/z length.
            int vx = -vector.X >> 8, vy = unchecked((at.Y << 16) - body.Position.Y) >> 8, vz = -vector.Z >> 8;
            BattlingMath.Normalize(vx, vy, vz, out var n);
            int length = Root(vector.X >> 8, vector.Z >> 8);
            vector = new(-unchecked(length * n.X) >> 4, unchecked(length * n.Y) >> 4, -unchecked(length * n.Z) >> 4);
            if (Walk(vector, body, suspended, true, true, ref edge, out at, out _) == -1) return -1;
            body.Flags0 |= 0x4000000;
        }
        return Arrive(body, ref step, vector, at.Y);
    }

    private static int Arrive(Body body, ref Fixed3 step, Fixed3 vector, short height)
    {
        step = vector with { Y = unchecked((height << 16) - body.Position.Y) };
        body.WalkHeight = (short)(unchecked(body.Position.Y + step.Y) >> 16);
        return 0;
    }

    /// <summary>
    /// 8007d3d4(entity, layer, &amp;height, &amp;normal, &amp;triangle, &amp;depth): the triangle of the layer under position + velocity,
    /// walked from the actor's triangle on that layer (+8 + 2 * layer) over at most 0x20 crossings (-1 when it has none or
    /// the walk leaves the layer), with its height and plane normal (8007b07c). A triangle of material 0x800000 (masked as
    /// the crossings mask it) has no height (0x7fffffff); otherwise the height is the point's on another layer and, on the
    /// actor's own layer, the step's walk height +0x72 while it moves (+0x30..+0x38 not all zero). The depth is the height
    /// plus four times the triangle's signed flags byte (+0xd, at least 0; 8007c670).
    /// </summary>
    public int LayerSurface(Body body, int layer, bool suspended, out int top, out int depth, out short triangle, out (int X, int Y, int Z) normal)
    {
        top = depth = 0; triangle = 0; normal = default;
        var walk = Layer(layer);
        short current = body.Triangles[layer];
        if (current == -1) return -1;
        int ax = unchecked(body.Position.X + body.Velocity.X) >> 16, az = unchecked(body.Position.Z + body.Velocity.Z) >> 16;
        int target = unchecked((ax << 16) + az), old = unchecked(((body.Position.X >> 16) << 16) + (body.Position.Z >> 16));
        uint mask = Mask(body.Flags4, layer, suspended);
        int count = 0, crossed = 0;
        while (true)
        {
            if ((uint)current >= (uint)walk.Triangles.Length) throw new InvalidOperationException($"Walk layer {layer} has no triangle {current} (8007d3d4).");
            short next = Cross(walk.Triangles[current], walk, target, old, ref crossed);
            if (next == short.MaxValue) count = 0xff; else current = next;
            if (current == -1) return -1;
            if (++count >= 0x20) break;
        }
        if (count == 0x20) return -1;
        var t = walk.Triangles[current];
        normal = walk.Normal(current);
        int height = walk.Height(current, (short)ax, (short)az);
        triangle = current;
        int thickness = (sbyte)t.Flags << 2; if (thickness < 0) thickness = 0;
        if ((MaterialOf(layer, current) & mask & 0x800000) != 0) { top = depth = 0x7fffffff; return 0; }
        if (body.Layer == layer && body.Velocity != default) height = body.WalkHeight;
        top = height; depth = unchecked(height + thickness);
        return 0;
    }
}
