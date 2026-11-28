// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battling;
using Xeno.Disc;

namespace Xeno.Field;

/// <summary>
/// The follow update of the field camera (modes 0 and 2, 80073328..80073410): the goal points from the camera actor
/// (80072a38 with the camera area walk 8007cd80 and the wall projection 800723e4, the eye turned by heading 80073684),
/// the zoom and pitch moves, and the eye kept above the ground (8007b1c4); then every mode's tail eases the drawn points
/// toward the goals (80072e24..80073068). The engine draws the drawn eye and target.
/// </summary>
public sealed partial class FieldCamera
{
    /// <summary>800af880 / 800af890: the drawn eye and target (16.16, y down) the view is built from.</summary>
    public Fixed3 EyeDrawn, TargetDrawn;
    /// <summary>800af8b0 / 800af8c0: the eye and target goals the drawn points ease toward.</summary>
    public Fixed3 EyeGoal, TargetGoal;
    /// <summary>800af9fe: the 4096-based zoom (s16; 0x1000 at field entry 800726c0; 9d moves it, 80072c70 writes it).</summary>
    public int Zoom = 0x1000;
    /// <summary>800af9e4 / 800af9e8: the x and z angles beside the heading 800af9e6 that turn the eye around the target
    /// (80073684 RotMatrix(800af9e4)); field entry 8007260c / 80072614 clears them and nothing else writes them.</summary>
    public short AngleX, AngleZ;
    /// <summary>Follow flag 8's pitch move: 800afa00 frames left (u16), 800afa04 the pitch as 16.16, 800afa08 its step
    /// (80072ce8; its setter 8009a420 has no caller).</summary>
    public int PitchTicks, PitchFixed, PitchStep;
    /// <summary>800af9dc..800af9e2 (s16): the camera area the follow point is sought from: x, z, width and depth (e6
    /// writes x, z, width and the negated depth; field init 800712f4 sets all four to 1).</summary>
    public short AreaX = 1, AreaZ = 1, AreaWidth = 1, AreaDepth = 1;
    /// <summary>800b233e: the actor the follow camera keeps in view (16 / fe b6 with the controlled actor, fe aa alone;
    /// 0 at field init 800708a8).</summary>
    public int Actor;
    /// <summary>800adba8: set while the follow target stands at a wall with its height held (80072b10), cleared when the
    /// target is the actor again (80072b4c) and at field init (800707f0).</summary>
    public int HeightHeld;

    /// <summary>
    /// 80073328..80073410 (modes 0 and 2): the rotation 800726e8, the goals from the camera actor 800b233e (its position
    /// +0x20..+0x28 and its walk height +0x72) through 80072a38, then unless follow flag 0x4000 is set the eye goal is
    /// lifted to the ground of the last walk layer under it (8007b1c4: its height when the ground is above the eye).
    /// </summary>
    private void Follow(IFieldHost host)
    {
        HeadingMoved = Rotate(host.Buttons & 0xffff);
        var walkmesh = host.Walkmesh ?? throw new System.InvalidOperationException("The follow camera (80072a38) needs the field's walkmesh.");
        int actor = Actor & 0xffff;
        FollowPoint(walkmesh, host.ActorPosition(actor), host.ActorWalkHeight(actor));
        if ((FollowFlags & 0x4000) == 0)
        {
            int height = Ground(walkmesh, (short)(EyeGoal.X >> 16), (short)(EyeGoal.Z >> 16));
            if (height < (short)(EyeGoal.Y >> 16)) EyeGoal = EyeGoal with { Y = height << 16 };
        }
    }

    /// <summary>8007b1c4 on the last walk layer (800afb54 - 1): the height under (x, z); 0 off it (retail's zeroed point).</summary>
    private static int Ground(FieldWalkmesh walkmesh, int x, int z)
    {
        var layer = LastLayer(walkmesh);
        return layer.Surface(x, z, out int height) < 0 ? 0 : height;
    }

    /// <summary>
    /// The point at <paramref name="distance"/> * <paramref name="scale"/> from <paramref name="origin"/> along the pitch
    /// (rcos / rsin of pitch * 91 / 8 + 0xc00: y = (-(rcos * distance &lt;&lt; 5) &gt;&gt; 16) * scale &lt;&lt; 4, z the
    /// same with rsin), turned around the origin in x and z by RotMatrix(angles) (ApplyMatrixLV 8004947c on origin - point).
    /// The follow eye (80072a38 / 80073684, the zoom as scale) and ec (80091318 / 80091008, 800af93a as scale, the heading
    /// alone) share it.
    /// </summary>
    public static Fixed3 Orbit(Fixed3 origin, int pitch, int distance, int scale, short angleX, short heading, short angleZ)
    {
        int angle = (unchecked(pitch * 91) >> 3) + 0xc00;
        int y = unchecked(((-(BattlingMath.Cos(angle) * distance << 5)) >> 16) * scale << 4);
        int z = unchecked(((BattlingMath.Sin(angle) * distance << 5) >> 16) * scale << 4);
        var point = new Fixed3(origin.X, unchecked(y + origin.Y), unchecked(z + origin.Z));
        var rotation = new BattlingMatrix(); BattlingMath.RotMatrix(angleX, heading, angleZ, ref rotation);
        BattlingMath.Apply(rotation, new BattlingVector(unchecked(origin.X - point.X), unchecked(origin.Y - point.Y), unchecked(origin.Z - point.Z)), out var turned);
        return point with { X = unchecked(turned.X + origin.X), Z = unchecked(turned.Z + origin.Z) };
    }

    private static WalkmeshLayer LastLayer(FieldWalkmesh walkmesh) => walkmesh.Layers.Length > 0 ? walkmesh.Layers[^1]
        : throw new System.InvalidOperationException("The follow camera's walk (8007cd80 / 8007b1c4 on layer 800afb54 - 1) has no walk layer.");

    /// <summary>
    /// 80072a38(position, walk height): the target goal is the actor's position 0x20 up, unless the walk 8007cd80 from the
    /// camera area toward the actor meets a wall: then it is where the line from the actor to the area point crosses that
    /// edge (800723e4), at the actor's height 0x20 up when 800b21cd is set, else at the walk height the first such frame
    /// (800adba8 holds it). The eye goal is the target moved back by 2 * distance * zoom along the pitch
    /// (rcos / rsin of pitch * 91 / 8 + 0xc00) and turned around the target by the heading (80073684). Then follow flags 1
    /// and 8 step the zoom and pitch moves.
    /// </summary>
    private void FollowPoint(FieldWalkmesh walkmesh, Fixed3 position, int walkHeight)
    {
        if (AreaWalk(walkmesh, (short)(position.X >> 16), (short)(position.Z >> 16), out var edge, out var segment))
        {
            var (x, z) = Crossing(edge, segment);
            TargetGoal = TargetGoal with { X = x << 16, Z = z << 16 };
            if ((TrackHeight & 0xff) != 0) TargetGoal = TargetGoal with { Y = unchecked(position.Y - 0x200000) };
            else if (HeightHeld == 0) { TargetGoal = TargetGoal with { Y = (short)walkHeight << 16 }; HeightHeld = 1; }
        }
        else
        {
            HeightHeld = 0;
            TargetGoal = new Fixed3(position.X, unchecked(position.Y - 0x200000), position.Z);
        }
        // 80073684 turns the eye by RotMatrix(800af9e4).
        EyeGoal = Orbit(TargetGoal, (short)Pitch, Distance, (short)Zoom, AngleX, (short)Heading, AngleZ);
        // 80072c70: follow flag 1 moves the zoom; 80072ce8: follow flag 8 moves the pitch (both drop the flag, keeping the
        // word's low 16 bits, when the count reaches 0).
        if ((FollowFlags & 1) != 0)
        {
            int ticks = (short)ZoomTicks;
            if (ticks != 0) { ZoomFixed = unchecked(ZoomFixed + ZoomStep); Zoom = (short)(ZoomFixed >> 16); }
            ZoomTicks = (short)(ticks - 1);
            if ((ZoomTicks & 0xffff) == 0) FollowFlags &= 0xfffe;
        }
        if ((FollowFlags & 8) != 0)
        {
            PitchFixed = unchecked(PitchFixed + PitchStep); Pitch = (short)(PitchFixed >> 16);
            PitchTicks = (PitchTicks - 1) & 0xffff;
            if (PitchTicks == 0) FollowFlags &= 0xfff7;
        }
    }

    /// <summary>A walkmesh edge (x, z of its two ends) and the segment from the actor to the area point (x, z, x, z).</summary>
    private readonly record struct Edge(short AX, short AZ, short BX, short BZ);

    /// <summary>
    /// 8007cd80 on the last walk layer: the actor point P (x, z) is clamped into the camera area (x within [x, x + width],
    /// z within [z + depth, z]) as the seed S, whose triangle (8007b1c4, triangle 0 off the layer) starts a walk toward P:
    /// each step the side tests NCLIP(A, B, P), (B, C, P), (C, A, P) choose the edge P lies beyond (two sides: NCLIP of
    /// the shared corner, P and S picks), and the walk crosses it into the neighbour while that triangle's material has
    /// 0x800000. Reaching P's triangle (or 0xf0 crossings... the count stops at 0xff) inside the region is no wall; a
    /// missing neighbour, a triangle without the bit or the 0xf0th crossing is the wall at that edge.
    /// </summary>
    private bool AreaWalk(FieldWalkmesh walkmesh, int x, int z, out Edge edge, out Edge segment)
    {
        var layer = LastLayer(walkmesh);
        int minX = AreaX, maxX = AreaX + AreaWidth, highZ = AreaZ, lowZ = AreaZ + AreaDepth;
        int sx = x < minX ? minX : maxX < x ? maxX : x;
        int sz = highZ < z ? highZ : z < lowZ ? lowZ : z;
        int point = WalkmeshLayer.Pack(x, z), seed = WalkmeshLayer.Pack(sx, sz);
        segment = new Edge((short)x, (short)z, (short)sx, (short)sz);
        int next = System.Math.Max(0, layer.Surface(sx, sz, out _)), steps = 0, side, current;
        while (true)
        {
            current = next;
            var t = layer.Triangles[current];
            int a = layer.Packed(t.A), b = layer.Packed(t.B), c = layer.Packed(t.C);
            side = (BattlingMath.NormalClip(a, b, point) < 0 ? 1 : 0) | (BattlingMath.NormalClip(b, c, point) < 0 ? 2 : 0) | (BattlingMath.NormalClip(c, a, point) < 0 ? 4 : 0);
            switch (side)
            {
                case 0: steps = 0xff; break;
                case 1: next = t.AB; break;
                case 2: next = t.BC; break;
                case 3: if (BattlingMath.NormalClip(b, point, seed) < 0) { next = t.AB; side = 1; } else { next = t.BC; side = 2; } break;
                case 4: next = t.CA; break;
                case 5: if (BattlingMath.NormalClip(a, point, seed) < 0) { next = t.CA; side = 4; } else { next = t.AB; side = 1; } break;
                case 6: if (BattlingMath.NormalClip(c, point, seed) >= 0) { next = t.CA; side = 4; } else { next = t.BC; side = 2; } break;
                default: next = -1; break;
            }
            // 8007d0f4: the next triangle's material must have 0x800000 to go on (a missing neighbour ends the walk).
            if (next < 0 || (layer.Triangles[next].MaterialFlags & 0x800000) == 0) break;
            if (++steps >= 0xf0)
            {
                if (steps != 0xf0) { edge = default; return false; }
                break;
            }
        }
        var w = layer.Triangles[current];
        (int from, int to) = side switch
        {
            1 => (w.A, w.B), 2 => (w.B, w.C), 4 => (w.C, w.A),
            _ => throw new System.InvalidOperationException($"Follow camera walk (8007cd80): the walk from ({sx}, {sz}) toward ({x}, {z}) stops in triangle {current} with side {side}, where retail returns -1 without writing the wall edge (80072a38 then reads stale stack words)."),
        };
        edge = new Edge(layer.Vertices[from * 3], layer.Vertices[from * 3 + 2], layer.Vertices[to * 3], layer.Vertices[to * 3 + 2]);
        return true;
    }

    /// <summary>800723e4: where the segment's line (from its first point toward its second) crosses the edge's line:
    /// both directions normalized (VectorNormal 80048d7c), t = ((p.z - a.z) * e.x - (p.x - a.x) * e.z) / ((d.x * e.z -
    /// d.z * e.x) &gt;&gt; 12) (0 when that is 0), the point p + t * d &gt;&gt; 12, kept to 16 bits.</summary>
    private static (short X, short Z) Crossing(Edge edge, Edge segment)
    {
        BattlingMath.Normalize(edge.BX - edge.AX, 0, edge.BZ - edge.AZ, out var e);
        BattlingMath.Normalize(segment.BX - segment.AX, 0, segment.BZ - segment.AZ, out var d);
        int denominator = unchecked(d.X * e.Z - d.Z * e.X) >> 12, t = 0;
        if (denominator != 0)
        {
            int numerator = unchecked((segment.AZ - edge.AZ) * e.X - (segment.AX - edge.AX) * e.Z);
            t = numerator == int.MinValue && denominator == -1 ? numerator : numerator / denominator;
        }
        return ((short)(segment.AX + (unchecked(t * d.X) >> 12)), (short)(segment.AZ + (unchecked(t * d.Z) >> 12)));
    }

    /// <summary>80072e24..80073068: each axis of the drawn eye (rate 800af988) and target (rate 800af984) whose integer part
    /// differs from its goal's moves by (goal - drawn) / rate, unless the integer difference squared is below rate
    /// squared (32-bit products).</summary>
    private void Ease()
    {
        int targetSquare = unchecked(TargetRate * TargetRate), eyeSquare = unchecked(EyeRate * EyeRate);
        int Axis(int drawn, int goal, int rate, int square)
        {
            if (drawn >> 16 == goal >> 16) return drawn;
            int difference = unchecked(goal - drawn), whole = difference >> 16;
            if (whole * whole < square) return drawn;
            if (rate == 0) throw new System.InvalidOperationException("Field camera easing (80072e84): a response rate of 0 divides by zero.");
            return unchecked(drawn + (difference == int.MinValue && rate == -1 ? difference : difference / rate));
        }
        EyeDrawn = new Fixed3(Axis(EyeDrawn.X, EyeGoal.X, EyeRate, eyeSquare), Axis(EyeDrawn.Y, EyeGoal.Y, EyeRate, eyeSquare), Axis(EyeDrawn.Z, EyeGoal.Z, EyeRate, eyeSquare));
        TargetDrawn = new Fixed3(Axis(TargetDrawn.X, TargetGoal.X, TargetRate, targetSquare), Axis(TargetDrawn.Y, TargetGoal.Y, TargetRate, targetSquare), Axis(TargetDrawn.Z, TargetGoal.Z, TargetRate, targetSquare));
    }
}
