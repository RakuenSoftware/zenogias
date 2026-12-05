// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Battling;

namespace Xeno.Battle;

/// <summary>
/// The Gear rig state: the track pool and its per-update engine (800a0838), the matrix builders (8009ef3c / 8009f1c4),
/// the controller update (800aaa20), the pose routines (800a1b50 static pose, 800a1cf4 transition, 800a2434 / 800a2704
/// track poses, 800af678 bone track, 800afd98 bone write, 800afa98 visibility, 800a2acc / 800a2bb8 / 800a216c releases)
/// and the opcodes on them (battle overlay addresses; the field mecha module's copies are the same code).
/// </summary>
public sealed partial class GearVm
{
    /// <summary>800c3d0c: the one track pool every skeleton's tracks come from. Retail sizes it per battle (800a8b0c:
    /// [800658c8]+348); the host replaces it with that size.</summary>
    public GearTrackPool TrackPool { get; set; } = new(0x100);

    /// <summary>Pose record header (800a1b50, 800a2434): +02 duration, +04 flags (bit 0 no static rotations, bit 1 no
    /// static translations), +06 encoding (0 tracks: (nr+1) six-byte descriptors from +18), +0c / +0e rotation /
    /// translation counts, +10 reach (11/12 scale it into +8e), +12 event count, +14 event list offset; samples from +18.</summary>
    private static int PoseU16(byte[] pose, int at) => at >= 0 && at + 2 <= pose.Length ? pose[at] | pose[at + 1] << 8 : throw new GearProgramException($"Gear pose read at 0x{at:x} is outside its {pose.Length} bytes.");
    private static int PoseS16(byte[] pose, int at) => (short)PoseU16(pose, at);

    /// <summary>Pose n of the controller's rig (800af518 below 40h: the rig's pose table).</summary>
    public static byte[] RigPose(GearController controller, int pose)
    {
        var rig = controller.Skeleton.Rig ?? throw new GearProgramException($"Gear {controller.Name}: pose {pose} with no rig poses.");
        // 800af650: word [+14 + 4 + pose*4], the relocated pointer: slots sharing an offset name the same record.
        return (rig.Animation[0].Length >= 4 ? Xeno.Disc.ResourceContainer.At(rig.Animation[0], pose) : null) is { Length: > 0 } record ? record
            : throw new GearProgramException($"Gear {controller.Name}: rig {rig.Resource} has no pose {pose} ({rig.Poses.Length} poses).");
    }

    // ---- 800aaa20: the controller's update ---------------------------------------------------------------------

    /// <summary>
    /// 800aaa20: one frame of a controller: when +34 is set the ground under the root (800aff9c), the matrices (+37:
    /// 8009f1c4, else 8009ef3c), then per update the tracks (800a0838, flags or'ed) and the sub-timeline (800ae2a4);
    /// then the program runs (800aad54) with those flags over <paramref name="ticks"/> updates. Returns the flags.
    /// </summary>
    public int Frame(GearController c, int ticks, int extra)
    {
        // (Retail returns at once when +00, the Gear's model, is 0; every controller here has its skeleton.)
        int flags = 0;
        if (c.U8(0x34) != 0)
        {
            FollowGround(c);
            BuildMatrices(c.Skeleton, c.MotionScale, c.U8(0x37) != 0);
            for (int tick = 0; tick < ticks; tick++)
            {
                flags |= UpdateTracks(c.Skeleton, c.Group, c.MotionScale);
                Timeline(c);
            }
        }
        Run(c, flags, ticks, extra);
        return flags;
    }

    /// <summary>800aff9c: the ground under the root (x +5c, y +60, z +64 as s16) from the hint +1e (800a5914, 800a579c,
    /// 800a5870); +60 = the height, and unless +36 is set the root stands on it.</summary>
    private void FollowGround(GearController c)
    {
        var s = c.Skeleton;
        int height = Host.FollowGround(c, (short)s.S32(0, GearSkeleton.Translation), (short)s.S32(0, GearSkeleton.Translation + 4), (short)s.S32(0, GearSkeleton.Translation + 8));
        c.Set16(0x60, height);
        if (c.U8(0x36) == 0) s.Set32(0, GearSkeleton.Translation + 4, (short)height);
    }

    // ---- 800a0838: the per-update track engine ---------------------------------------------------------------------

    /// <summary>
    /// 800a0838(pool, skeleton, group, scale): every record's rotation (+70), translation (+74) and scale (+78) track
    /// advances one update. Returns flags: 1 / 2 / 4 a track of <paramref name="group"/> runs on / ended and was released /
    /// restarted (repeat); 100h / 200h / 400h the same for any track.
    /// </summary>
    public int UpdateTracks(GearSkeleton s, int group, int scale)
    {
        int flags = 0, count = s.Count;
        for (int r = 0; r < count; r++)
        {
            if (s.Tracks[r, 0] is { } rotation) flags |= UpdateRotation(s, r, rotation, group);
            if (s.Tracks[r, 1] is { } translation) flags |= UpdateTranslation(s, r, translation, group, scale);
            if (s.Tracks[r, 2] is { } scaling) flags |= UpdateScale(s, r, scaling, group);
        }
        return flags;
    }

    private static int Quotient(int value, int divisor) => Divide(value, divisor);
    /// <summary>Kinds 3: start + delta * (elapsed + 1) / ticks per axis (s16 operands, MIPS division).</summary>
    private static int Linear(GearTrack t, int axis) => Quotient(t.S16(0xa + axis * 2) * (short)(t.U16(0x10) + 1), t.S16(0x12));

    private int UpdateRotation(GearSkeleton s, int r, GearTrack t, int group)
    {
        const int at = GearSkeleton.Rotation;
        int mode = t.Mode;
        switch (mode & 0xf)
        {
            case 0: // 800a08cc
                for (int axis = 0; axis < 3; axis++) if ((mode & (0x10 << axis)) == 0) s.Set16(r, at + axis * 2, t.StreamU16());
                break;
            case 1: // 800a0938
                for (int axis = 0; axis < 3; axis++)
                {
                    if ((mode & (0x10 << axis)) != 0) continue;
                    int delta = t.StreamS8();
                    if (delta == -128) { int low = t.StreamU8(); int high = t.StreamS8(); s.Set16(r, at + axis * 2, low | high << 8); }
                    else s.Set16(r, at + axis * 2, s.U16(r, at + axis * 2) + delta);
                }
                break;
            case 2: // 800a0a60
                for (int axis = 0; axis < 3; axis++) if ((mode & (0x10 << axis)) == 0) s.Set16(r, at + axis * 2, s.U16(r, at + axis * 2) + t.StreamU16());
                break;
            case 3: // 800a0af8
                for (int axis = 0; axis < 3; axis++) s.Set16(r, at + axis * 2, t.U16(4 + axis * 2) + Linear(t, axis));
                break;
            case 4: // 800a0bfc
            {
                int ticks = t.S16(0x12);
                int[] d = new int[3];
                for (int axis = 0; axis < 3; axis++) d[axis] = Quotient(t.S16(0xa + axis * 2) - s.S16(r, at + axis * 2), ticks);
                if ((short)d[0] == 0 && (short)d[1] == 0 && (short)d[2] == 0)
                {
                    t.Set16(0x10, ticks);
                    for (int axis = 0; axis < 3; axis++) s.Set16(r, at + axis * 2, t.U16(0xa + axis * 2));
                }
                else
                {
                    for (int axis = 0; axis < 3; axis++) s.Set16(r, at + axis * 2, d[axis] + s.U16(r, at + axis * 2));
                    t.Set16(0x10, 0);
                }
                break;
            }
            case 5: // 800a0d2c
                for (int axis = 0; axis < 3; axis++)
                {
                    t.Set16(4 + axis * 2, t.U16(4 + axis * 2) + t.U16(0xa + axis * 2));
                    s.Set16(r, at + axis * 2, s.U16(r, at + axis * 2) + t.U16(4 + axis * 2));
                }
                break;
            case 7: case 8: // 800a0d9c: aim at the point +0a..+0e; never ends
            {
                int dx = t.S16(0xa) - s.S32(r, GearSkeleton.Translation), dy = t.S16(0xc) - s.S32(r, GearSkeleton.Translation + 4), dz = t.S16(0xe) - s.S32(r, GearSkeleton.Translation + 8);
                int reach = Root(unchecked(dx * dx + dy * dy + dz * dz)) + 1;
                var arctangent = Arctangent ?? throw new GearProgramException("Gear aim track (800a0d9c) needs the kernel arctangent (ratan2 8004b32c).");
                int limit = t.S16(6) + Quotient((reach + t.S16(0x10)) * t.S16(8), t.S16(4));
                Aim(s, r, at + 2, arctangent.Atan2(-dx, -dz), limit);
                if ((mode & 0xf) == 7) Aim(s, r, at, arctangent.Atan2(dy, Root(unchecked(dx * dx + dz * dz))), limit);
                int elapsed = t.S16(0x10);
                if (elapsed < 0x7d00) t.Set16(0x10, elapsed + t.U16(0x12));
                s.Set8(r, 5, 1); s.Set8(r, 4, 1);
                return 0;
            }
        }
        return End(s, r, 0, t, group, true, true);
    }

    /// <summary>800a0e00 / 800a0ed4: the axis turns toward <paramref name="angle"/> by at most <paramref name="limit"/>.</summary>
    private static void Aim(GearSkeleton s, int r, int at, int angle, int limit)
    {
        int current = s.S16(r, at);
        int turn = (angle - current) & 0xfff; if (turn >= 0x800) turn -= 0x1000;
        int value = Math.Abs(turn) < limit ? current + turn : turn >= 0 ? current + limit : current - limit;
        s.Set16(r, at, value);
    }


    private int UpdateTranslation(GearSkeleton s, int r, GearTrack t, int group, int scale)
    {
        const int at = GearSkeleton.Translation;
        int mode = t.Mode;
        switch (mode & 0xf)
        {
            case 0: // 800a106c
                for (int axis = 0; axis < 3; axis++) if ((mode & (0x10 << axis)) == 0) s.Set32(r, at + axis * 4, (short)t.StreamU16());
                break;
            case 1: // 800a10ec
                for (int axis = 0; axis < 3; axis++)
                {
                    if ((mode & (0x10 << axis)) != 0) continue;
                    int delta = t.StreamS8();
                    if (delta == -128) { int low = t.StreamU8(); int high = t.StreamS8(); s.Set32(r, at + axis * 4, low | high << 8); }
                    else s.Set32(r, at + axis * 4, s.S32(r, at + axis * 4) + delta);
                }
                break;
            case 2: // 800a120c: root-motion deltas, scaled by the record's scale, through its local matrix (+2c), times the motion scale
            {
                int[] v = new int[3];
                for (int axis = 0; axis < 3; axis++) v[axis] = (mode & (0x10 << axis)) == 0 ? (short)t.StreamU16() : 0;
                for (int axis = 0; axis < 3; axis++) v[axis] = (short)(v[axis] * s.S16(r, GearSkeleton.Scale + axis * 2) >> 12);
                var moved = BattlingMath.ApplyShort(s.Matrix(r, 0x2c), v[0], v[1], v[2], false);
                s.Set32(r, at, s.S32(r, at) + (scale * moved.X >> 12));
                s.Set32(r, at + 4, s.S32(r, at + 4) + (scale * moved.Y >> 12));
                s.Set32(r, at + 8, s.S32(r, at + 8) + (scale * moved.Z >> 12));
                break;
            }
            case 3: // 800a1368
                for (int axis = 0; axis < 3; axis++) s.Set32(r, at + axis * 4, t.S16(4 + axis * 2) + Linear(t, axis));
                break;
            case 4: // 800a146c
            {
                int ticks = t.S16(0x12);
                int[] d = new int[3];
                for (int axis = 0; axis < 3; axis++) d[axis] = Quotient(t.S16(0xa + axis * 2) - s.S32(r, at + axis * 4), ticks);
                if ((short)d[0] == 0 && (short)d[1] == 0 && (short)d[2] == 0)
                {
                    t.Set16(0x10, ticks);
                    for (int axis = 0; axis < 3; axis++) s.Set32(r, at + axis * 4, t.S16(0xa + axis * 2));
                }
                else
                {
                    for (int axis = 0; axis < 3; axis++) s.Set32(r, at + axis * 4, s.S32(r, at + axis * 4) + (short)d[axis]);
                    t.Set16(0x10, 0);
                }
                break;
            }
            case 5: // 800a15b8
                for (int axis = 0; axis < 3; axis++)
                {
                    t.Set16(4 + axis * 2, t.U16(4 + axis * 2) + t.U16(0xa + axis * 2));
                    s.Set32(r, at + axis * 4, s.S32(r, at + axis * 4) + t.S16(4 + axis * 2));
                }
                break;
        }
        return End(s, r, 1, t, group, true, false);
    }

    private int UpdateScale(GearSkeleton s, int r, GearTrack t, int group)
    {
        const int at = GearSkeleton.Scale;
        switch (t.Kind)
        {
            case 3: // 800a1768
                for (int axis = 0; axis < 3; axis++) s.Set16(r, at + axis * 2, t.U16(4 + axis * 2) + Linear(t, axis));
                break;
            case 4: // 800a186c: the start (+04) approaches the target and is the scale
            {
                int ticks = t.S16(0x12);
                int[] d = new int[3];
                for (int axis = 0; axis < 3; axis++) d[axis] = Quotient(t.S16(0xa + axis * 2) - t.S16(4 + axis * 2), ticks);
                if ((short)d[0] == 0 && (short)d[1] == 0 && (short)d[2] == 0)
                {
                    t.Set16(0x10, ticks);
                    for (int axis = 0; axis < 3; axis++) s.Set16(r, at + axis * 2, t.U16(0xa + axis * 2));
                }
                else
                {
                    for (int axis = 0; axis < 3; axis++) { t.Set16(4 + axis * 2, d[axis] + t.U16(4 + axis * 2)); s.Set16(r, at + axis * 2, t.U16(4 + axis * 2)); }
                    t.Set16(0x10, 0);
                }
                break;
            }
            case 5: // 800a19bc
                for (int axis = 0; axis < 3; axis++)
                {
                    t.Set16(4 + axis * 2, t.U16(4 + axis * 2) + t.U16(0xa + axis * 2));
                    s.Set16(r, at + axis * 2, s.U16(r, at + axis * 2) + t.U16(4 + axis * 2));
                }
                break;
        }
        return End(s, r, 2, t, group, false, true);
    }

    /// <summary>
    /// The common end of a channel (800a0f48 / 800a1630 / 800a1a28): elapsed += 1; while below the ticks the track runs
    /// on (flags 1 in the group, 100h); at the end without repeat it is released and the channel cleared (2, 200h);
    /// with repeat it restarts (4, 400h): stream kinds (rotation and translation, kind &lt; 3) from their start with elapsed
    /// 0, the others with elapsed -1 (kind 5 also clears its acceleration). The record is marked dirty (+04; rotation
    /// and scale also +05).
    /// </summary>
    private int End(GearSkeleton s, int r, int channel, GearTrack t, int group, bool streams, bool rotationDirty)
    {
        int flags;
        t.Set16(0x10, t.U16(0x10) + 1);
        bool inGroup = t.Group == group;
        if (t.S16(0x10) < t.S16(0x12)) flags = (inGroup ? 1 : 0) | 0x100;
        else if (t.Repeat == 0)
        {
            flags = (inGroup ? 2 : 0) | 0x200;
            TrackPool.Free(t); s.Tracks[r, channel] = null;
        }
        else
        {
            flags = (inGroup ? 4 : 0) | 0x400;
            if (streams && t.Kind < 3) { t.Set16(0x10, 0); t.DataCursor = t.DataStart; }
            else
            {
                t.Set16(0x10, -1);
                if (t.Kind == 5) { t.Set16(0xa, 0); t.Set16(0xc, 0); t.Set16(0xe, 0); }
            }
        }
        if (rotationDirty) s.Set8(r, 5, 1);
        s.Set8(r, 4, 1);
        return flags;
    }

    // ---- 8009ef3c / 8009f1c4: the matrices ---------------------------------------------------------------------

    /// <summary>A rotation matrix of record r's +54..+58 into its matrix at <paramref name="at"/> (3x3 only): 8004a92c
    /// when +06 is set, else RotMatrix 8003f738.</summary>
    private static void Rotate(GearSkeleton s, int r, int at)
    {
        var m = s.Matrix(r, at);
        int x = s.S16(r, GearSkeleton.Rotation), y = s.S16(r, GearSkeleton.Rotation + 2), z = s.S16(r, GearSkeleton.Rotation + 4);
        if (s.U8(r, 6) != 0) RotMatrixYxz(x, y, z, ref m); else BattlingMath.RotMatrix(x, y, z, ref m);
        s.SetMatrix(r, at, m);
    }

    /// <summary>Kernel 8004a92c over the sine/cosine words 800523f0 (a negative angle: the negated sine of its magnitude):
    /// M00 = cYcZ + sYsXsZ, M01 = -cYsZ + sYsXcZ, M02 = sYcX, M10 = sZcX, M11 = cZcX, M12 = -sX, M20 = -sYcZ + cYsXsZ,
    /// M21 = sYsZ + cYsXcZ, M22 = cYcX, each product shifted right by 12 on its own.</summary>
    public static void RotMatrixYxz(int x, int y, int z, ref BattlingMatrix m)
    {
        static (int Sin, int Cos) Angle(int angle)
        {
            short a = (short)angle;
            if (a >= 0) return (BattlingMath.Sin(a & 0xfff), BattlingMath.Cos(a & 0xfff));
            int magnitude = -a & 0xfff; return (-BattlingMath.Sin(magnitude), BattlingMath.Cos(magnitude));
        }
        var (sx, cx) = Angle(x); var (sy, cy) = Angle(y); var (sz, cz) = Angle(z);
        m.M12 = (short)-sx;
        m.M02 = (short)(sy * cx >> 12);
        m.M22 = (short)(cy * cx >> 12);
        m.M10 = (short)(sz * cx >> 12);
        m.M11 = (short)(cz * cx >> 12);
        int sysx = sy * sx >> 12;
        m.M00 = (short)((cy * cz >> 12) + (sysx * sz >> 12));
        m.M01 = (short)(-(cy * sz >> 12) + (sysx * cz >> 12));
        int cysx = cy * sx >> 12;
        m.M21 = (short)((sy * sz >> 12) + (cysx * cz >> 12));
        m.M20 = (short)(-(sy * cz >> 12) + (cysx * sz >> 12));
    }

    /// <summary>MulMatrix0 8004920c: the rotation of <paramref name="a"/> . <paramref name="b"/> into <paramref name="into"/>'s
    /// 3x3 (its translation kept).</summary>
    private static BattlingMatrix Multiply(in BattlingMatrix a, in BattlingMatrix b, in BattlingMatrix into)
    {
        BattlingMath.Compose(a with { Tx = 0, Ty = 0, Tz = 0 }, b with { Tx = 0, Ty = 0, Tz = 0 }, out var product);
        return product with { Tx = into.Tx, Ty = into.Ty, Tz = into.Tz };
    }

    /// <summary>A MulMatrix0 / CompMatrix result stored: those write M22 with a word store of IR3 (swc2 $11), so the pad
    /// halfword after it holds IR3's sign.</summary>
    private static void Store(GearSkeleton s, int r, int at, in BattlingMatrix m)
    {
        s.SetMatrix(r, at, m); s.Set16(r, at + 0x12, m.M22 < 0 ? -1 : 0);
    }

    private static BattlingMatrix Diagonal(int x, int y, int z) => new() { M00 = (short)x, M11 = (short)y, M22 = (short)z };

    /// <summary>
    /// 8009ef3c (<paramref name="scaled"/> false, +37 clear) / 8009f1c4 (set): the root's +2c = its rotation with
    /// translation +5c..+64, +0c = +2c . diag(motion scale x root scale); each record r &gt; 0: dirty from its parent
    /// (+04, and +05 for 8009f1c4), the rotation into +0c when +05 (8009f1c4: times its own scale, after the inverse of
    /// its parent's), and when +04 the translation into +0c and +2c = parent +2c . +0c (CompMatrix 8004931c), or +0c
    /// without a parent. Then +04 (and +05) clear.
    /// </summary>
    public static void BuildMatrices(GearSkeleton s, int scale, bool scaled)
    {
        int count = s.Count;
        for (int axis = 0; axis < 3; axis++) s.Set32(0, 0x40 + axis * 4, s.S32(0, GearSkeleton.Translation + axis * 4));
        Rotate(s, 0, 0x2c);
        var root = s.Matrix(0, 0x2c);
        var stretch = Diagonal(scale * s.S16(0, GearSkeleton.Scale) >> 12, scale * s.S16(0, GearSkeleton.Scale + 2) >> 12, scale * s.S16(0, GearSkeleton.Scale + 4) >> 12);
        var drawn = Multiply(root, stretch, s.Matrix(0, 0xc));
        Store(s, 0, 0xc, drawn with { Tx = root.Tx, Ty = root.Ty, Tz = root.Tz });
        for (int r = 1; r < count; r++)
        {
            int parent = s.Parents[r];
            if (scaled)
            {
                if (parent >= 0 && s.U8(parent, 5) == 1) s.Set8(r, 5, 1);
                if (parent >= 0 && s.U8(parent, 4) == 1) s.Set8(r, 4, 1);
                if (s.U8(r, 5) != 0)
                {
                    Rotate(s, r, 0xc);
                    var local = s.Matrix(r, 0xc);
                    local = Multiply(local, Diagonal(s.U16(r, GearSkeleton.Scale), s.U16(r, GearSkeleton.Scale + 2), s.U16(r, GearSkeleton.Scale + 4)), local);
                    if (parent >= 0)
                    {
                        var inverse = Diagonal(Divide(0x1000000, s.S16(parent, GearSkeleton.Scale)), Divide(0x1000000, s.S16(parent, GearSkeleton.Scale + 2)), Divide(0x1000000, s.S16(parent, GearSkeleton.Scale + 4)));
                        local = Multiply(inverse, local, local);
                    }
                    Store(s, r, 0xc, local);
                }
            }
            else
            {
                if (s.U8(r, 5) != 0) { Rotate(s, r, 0xc); s.Set8(r, 5, 0); }
                if (parent >= 0 && s.U8(parent, 4) == 1) s.Set8(r, 4, 1);
            }
            if (s.U8(r, 4) == 0) continue;
            for (int axis = 0; axis < 3; axis++) s.Set32(r, 0x20 + axis * 4, s.S32(r, GearSkeleton.Translation + axis * 4));
            if (parent >= 0) { BattlingMath.Compose(s.Matrix(parent, 0x2c), s.Matrix(r, 0xc), out var world); Store(s, r, 0x2c, world); }
            else Array.Copy(s.Records, r * GearSkeleton.RecordSize + 0xc, s.Records, r * GearSkeleton.RecordSize + 0x2c, 0x20);
        }
        for (int r = 1; r < count; r++) { s.Set8(r, 4, 0); if (scaled) s.Set8(r, 5, 0); }
    }

    // ---- releases ---------------------------------------------------------------------------------------------

    /// <summary>800a2acc: every track of every record is released unless held (group ffh).</summary>
    public void ReleaseAll(GearSkeleton s)
    {
        for (int r = 0; r < s.Count; r++)
            for (int channel = 0; channel < 3; channel++)
                if (s.Tracks[r, channel] is { } t && t.Group != 0xff) { TrackPool.Free(t); s.Tracks[r, channel] = null; }
    }

    /// <summary>800a2bb8: every track of <paramref name="group"/> is released.</summary>
    public void ReleaseGroup(GearSkeleton s, int group)
    {
        for (int r = 0; r < s.Count; r++)
            for (int channel = 0; channel < 3; channel++)
                if (s.Tracks[r, channel] is { } t && t.Group == (group & 0xff)) { TrackPool.Free(t); s.Tracks[r, channel] = null; }
    }

    /// <summary>800a216c: record <paramref name="record"/>'s tracks of the channels in <paramref name="mask"/> (1 rotation,
    /// 2 translation, 4 scale) are released, held or not; a record outside the skeleton does nothing.</summary>
    public void ReleaseRecord(GearSkeleton s, int record, int mask)
    {
        if (!(record < s.Count)) return;
        for (int channel = 0; channel < 3; channel++)
            if ((mask & (1 << channel)) != 0 && s.Track(record, channel) is { } t) { TrackPool.Free(t); s.Tracks[record, channel] = null; }
    }

    // ---- poses --------------------------------------------------------------------------------------------------

    /// <summary>The first static sample of a pose (+18, after the descriptors for encoding 0).</summary>
    private static int Statics(byte[] pose) => 0x18 + (PoseS16(pose, 6) == 0 ? (PoseU16(pose, 0xc) + 1) * 6 : 0);

    /// <summary>
    /// 800a1b50: the pose's static samples set records 1.. directly (rotation then translation per record while each
    /// count lasts and its flag allows): a value that differs is written unless the channel's track is held (group
    /// ffh); a written rotation marks +04 and +05, a translation +04.
    /// </summary>
    public static void StaticPose(GearSkeleton s, byte[] pose)
    {
        int flags = PoseU16(pose, 4), nr = PoseU16(pose, 0xc), nt = PoseU16(pose, 0xe), at = Statics(pose);
        int rotations = 0, translations = 0;
        for (int r = 1; r < s.Count; r++)
        {
            if ((flags & 1) == 0 && rotations < nr)
            {
                int x = PoseS16(pose, at), y = PoseS16(pose, at + 2), z = PoseS16(pose, at + 4); at += 6; rotations++;
                if ((s.S16(r, GearSkeleton.Rotation) != x || s.S16(r, GearSkeleton.Rotation + 2) != y || s.S16(r, GearSkeleton.Rotation + 4) != z) && s.Tracks[r, 0] is not { Group: 0xff })
                {
                    s.Set16(r, GearSkeleton.Rotation, x); s.Set16(r, GearSkeleton.Rotation + 2, y); s.Set16(r, GearSkeleton.Rotation + 4, z);
                    s.Set8(r, 4, 1); s.Set8(r, 5, 1);
                }
            }
            if ((flags & 2) == 0 && translations < nt)
            {
                int x = PoseS16(pose, at), y = PoseS16(pose, at + 2), z = PoseS16(pose, at + 4); at += 6; translations++;
                if ((s.S32(r, GearSkeleton.Translation) != x || s.S32(r, GearSkeleton.Translation + 4) != y || s.S32(r, GearSkeleton.Translation + 8) != z) && s.Tracks[r, 1] is not { Group: 0xff })
                {
                    s.Set32(r, GearSkeleton.Translation, x); s.Set32(r, GearSkeleton.Translation + 4, y); s.Set32(r, GearSkeleton.Translation + 8, z);
                    s.Set8(r, 4, 1);
                }
            }
        }
    }

    /// <summary>The record's channel track to (re)fill: its own unless held (null and <paramref name="held"/>), else a new
    /// one from the pool (null when the pool has none).</summary>
    private GearTrack? Claim(GearSkeleton s, int r, int channel, out bool held)
    {
        held = false;
        if (s.Tracks[r, channel] is { } own) { if (own.Group == 0xff) { held = true; return null; } return own; }
        return TrackPool.Allocate();
    }

    private static void Fill(GearTrack t, int mode, int repeat, int group, int ticks)
    {
        t.InUse = true; t.Mode = mode; t.Repeat = repeat; t.Group = group; t.Set16(0x10, 0); t.Set16(0x12, ticks); t.Data = [];
    }

    /// <summary>
    /// 800a1cf4: a transition to the pose over <paramref name="ticks"/> (0 is 1): for records 1.. whose static sample
    /// differs, a track of kind 3 (linear, <paramref name="approach"/> 0) or 4 (approach) from the current value: rotation
    /// delta the 12-bit wrapped difference (kind 4: plus the current value, the target), translation the difference of
    /// the low halves (kind 4: the target). Records without a differing sample have their own unheld track released.
    /// </summary>
    public void TransitionPose(GearSkeleton s, byte[] pose, int ticks, int approach, int repeat, int group)
    {
        if (ticks == 0) ticks = 1;
        approach &= 1; repeat &= 1; group &= 0xff;
        int flags = PoseU16(pose, 4), nr = PoseU16(pose, 0xc), nt = PoseU16(pose, 0xe), at = Statics(pose);
        int rotations = 0, translations = 0;
        for (int r = 1; r < s.Count; r++)
        {
            bool set = false;
            if ((flags & 1) == 0 && rotations < nr)
            {
                int[] target = [PoseS16(pose, at), PoseS16(pose, at + 2), PoseS16(pose, at + 4)]; at += 6; rotations++;
                bool equal = true; for (int axis = 0; axis < 3; axis++) equal &= s.S16(r, GearSkeleton.Rotation + axis * 2) == target[axis];
                if (!equal)
                {
                    var t = Claim(s, r, 0, out bool held);
                    if (held) set = true;
                    else if (t != null)
                    {
                        Fill(t, approach + 3, repeat, group, ticks);
                        for (int axis = 0; axis < 3; axis++)
                        {
                            int current = s.U16(r, GearSkeleton.Rotation + axis * 2);
                            t.Set16(4 + axis * 2, current);
                            int delta = (target[axis] - (short)current) & 0xfff; if (delta >= 0x800) delta -= 0x1000;
                            t.Set16(0xa + axis * 2, approach != 0 ? delta + current : delta);
                        }
                        s.Tracks[r, 0] = t; set = true;
                    }
                }
            }
            if (!set && s.Tracks[r, 0] is { } old && old.Group != 0xff) { TrackPool.Free(old); s.Tracks[r, 0] = null; }
            set = false;
            if ((flags & 2) == 0 && translations < nt)
            {
                int[] target = [PoseS16(pose, at), PoseS16(pose, at + 2), PoseS16(pose, at + 4)]; at += 6; translations++;
                bool equal = true; for (int axis = 0; axis < 3; axis++) equal &= s.S32(r, GearSkeleton.Translation + axis * 4) == target[axis];
                if (!equal)
                {
                    var t = Claim(s, r, 1, out bool held);
                    if (held) set = true;
                    else if (t != null)
                    {
                        Fill(t, approach + 3, repeat, group, ticks);
                        for (int axis = 0; axis < 3; axis++)
                        {
                            int current = s.S32(r, GearSkeleton.Translation + axis * 4) & 0xffff;
                            t.Set16(4 + axis * 2, current);
                            t.Set16(0xa + axis * 2, approach != 0 ? target[axis] : target[axis] - current);
                        }
                        s.Tracks[r, 1] = t; set = true;
                    }
                }
            }
            if (!set && s.Tracks[r, 1] is { } oldTranslation && oldTranslation.Group != 0xff) { TrackPool.Free(oldTranslation); s.Tracks[r, 1] = null; }
        }
    }

    /// <summary>
    /// 800a2434 (<paramref name="statics"/> false) / 800a2704 (true): a pose of encoding 0 starts its delta tracks on
    /// records 0..nr (at most the skeleton): per record its descriptor (+18 + r*6: u16 rotation and translation stream
    /// offsets, ffffh none; mode bytes) gives each channel a stream track (ticks = duration, less one without repeat)
    /// unless the channel is held. 800a2434 releases the unheld track of a channel without a stream (not on record 0);
    /// 800a2704 instead writes the static samples (records 1..) of every channel. Another encoding: everything unheld
    /// released (800a2acc) and the static pose (800a1b50).
    /// </summary>
    public void TrackPose(GearSkeleton s, byte[] pose, int repeat, int group, bool statics)
    {
        if (PoseU16(pose, 6) != 0) { ReleaseAll(s); StaticPose(s, pose); return; }
        repeat &= 1; group &= 0xff;
        int flags = PoseU16(pose, 4), nr = PoseU16(pose, 0xc), nt = PoseU16(pose, 0xe);
        int records = nr + 1 < s.Count ? nr + 1 : s.Count;
        int ticks = PoseU16(pose, 2) - (repeat != 0 ? 0 : 1);
        int sample = 0x18 + (nr + 1) * 6, streams = sample + ((flags & 1) == 0 ? nr * 6 : 0) + ((flags & 2) == 0 ? nt * 6 : 0);
        int rotations = 0, translations = 0;
        for (int r = 0; r < records; r++)
        {
            int descriptor = 0x18 + r * 6;
            for (int channel = 0; channel < 2; channel++)
            {
                int offset = PoseU16(pose, descriptor + channel * 2);
                GearTrack? t = null; bool streamed = offset != 0xffff;
                if (streamed) { t = Claim(s, r, channel, out bool held); if (held) streamed = false; }
                if (statics)
                {
                    bool rotation = channel == 0;
                    if ((flags & (1 << channel)) == 0 && r != 0 && (rotation ? rotations < nr : translations < nt))
                    {
                        if (streamed)
                        {
                            for (int axis = 0; axis < 3; axis++)
                            {
                                int value = PoseS16(pose, sample + axis * 2);
                                if (rotation) s.Set16(r, GearSkeleton.Rotation + axis * 2, value); else s.Set32(r, GearSkeleton.Translation + axis * 4, value);
                            }
                            s.Set8(r, 4, 1); if (rotation) s.Set8(r, 5, 1);
                        }
                        sample += 6;
                        if (rotation) rotations++; else translations++;
                    }
                }
                if (streamed)
                {
                    if (t == null) continue;
                    Fill(t, pose[descriptor + 4 + channel], repeat, group, ticks);
                    t.Stream(pose, streams + offset);
                    s.Tracks[r, channel] = t;
                }
                else if (!statics && offset == 0xffff && r != 0 && s.Tracks[r, channel] is { } old && old.Group != 0xff) { TrackPool.Free(old); s.Tracks[r, channel] = null; }
            }
        }
    }

    /// <summary>800ae1bc: a pose's event list (+12 count, +14 offset) becomes the controller's sub-timeline: +98 = 0, +9a =
    /// the duration when <paramref name="repeat"/> else -1, +9c = 0, +9e = the count, +a0 = +a4 = the list; without
    /// events +98 = -1.</summary>
    public static void PoseTimeline(GearController c, byte[] pose, int repeat)
    {
        int events = PoseU16(pose, 0x12);
        if (events == 0) { c.Set16(0x98, -1); return; }
        c.Set16(0x98, 0); c.Set16(0x9a, repeat != 0 ? PoseU16(pose, 2) : -1); c.Set16(0x9c, 0); c.Set16(0x9e, events);
        int list = PoseU16(pose, 0x14) | PoseU16(pose, 0x16) << 16;
        c.TimelineData = pose; c.CallReturn = list; c.TimelineStart = list;
    }

    /// <summary>
    /// 800af678: a track on one channel of a record (selector bits 0..2: 0 rotation, 1 translation, else scale): kind
    /// mode+3; start = operand start (+ the live value with selector 20h), +0a = operand target (+ the live value with 40h)
    /// less the start for mode 0; mode &lt; 2 writes the start at once. Selector 80h repeats it on every child record.
    /// </summary>
    public void BoneTrack(GearController c, int record, int selector, int mode, int group, int repeat, int[] start, int[] target, int ticks)
    {
        var s = c.Skeleton;
        int channel = Math.Min(selector & 7, 2);
        var t = s.Track(record, channel) ?? TrackPool.Allocate();
        if (t != null)
        {
            t.InUse = true; t.Mode = mode + 3; t.Repeat = repeat; t.Group = group; t.Data = [];
            int Live(int axis) => channel switch
            {
                0 => s.U16(record, GearSkeleton.Rotation + axis * 2),
                1 => s.S32(record, GearSkeleton.Translation + axis * 4) & 0xffff,
                _ => s.U16(record, GearSkeleton.Scale + axis * 2),
            };
            for (int axis = 0; axis < 3; axis++)
            {
                int from = (selector & 0x20) != 0 ? Live(axis) : 0, to = (selector & 0x40) != 0 ? Live(axis) : 0;
                t.Set16(4 + axis * 2, start[axis] + from);
                t.Set16(0xa + axis * 2, mode == 0 ? target[axis] + to - t.U16(4 + axis * 2) : target[axis] + to);
            }
            t.Set16(0x10, 0); t.Set16(0x12, ticks);
            if (mode < 2)
                for (int axis = 0; axis < 3; axis++)
                {
                    if (channel == 0) s.Set16(record, GearSkeleton.Rotation + axis * 2, t.U16(4 + axis * 2));
                    else if (channel == 1) s.Set32(record, GearSkeleton.Translation + axis * 4, t.S16(4 + axis * 2));
                    else s.Set16(record, GearSkeleton.Scale + axis * 2, t.U16(4 + axis * 2));
                }
            s.Tracks[record, channel] = t;
        }
        if ((selector & 0x80) == 0) return;
        for (int child = 1; child < s.Count; child++)
            if (s.Parents[child] == record) BoneTrack(c, child, selector, mode, group, repeat, start, target, ticks);
    }

    /// <summary>800afd98: a record's rotation (mode bits 0..2 = 0), translation (1) or scale (else) is set to, or with
    /// 20h increased by, the three values; +04 and +05 mark it; 80h repeats it on every child record.</summary>
    public static void BoneWrite(GearSkeleton s, int record, int mode, int x, int y, int z)
    {
        bool add = (mode & 0x20) != 0; int[] v = [x, y, z];
        for (int axis = 0; axis < 3; axis++)
            switch (mode & 7)
            {
                case 0: s.Set16(record, GearSkeleton.Rotation + axis * 2, (add ? s.U16(record, GearSkeleton.Rotation + axis * 2) : 0) + v[axis]); break;
                case 1: s.Set32(record, GearSkeleton.Translation + axis * 4, (add ? s.S32(record, GearSkeleton.Translation + axis * 4) : 0) + (short)v[axis]); break;
                default: s.Set16(record, GearSkeleton.Scale + axis * 2, (add ? s.U16(record, GearSkeleton.Scale + axis * 2) : 0) + v[axis]); break;
            }
        s.Set8(record, 4, 1); s.Set8(record, 5, 1);
        if ((mode & 0x80) == 0) return;
        for (int child = 1; child < s.Count; child++) if (s.Parents[child] == record) BoneWrite(s, child, mode, x, y, z);
    }

    /// <summary>800afa98: a record's visibility byte +07 = bit 0; 80h repeats it on every child record.</summary>
    public static void Visibility(GearSkeleton s, int record, int value)
    {
        s.Set8(record, 7, value & 1);
        if ((value & 0x80) == 0) return;
        for (int child = 1; child < s.Count; child++) if (s.Parents[child] == record) Visibility(s, child, value);
    }

    /// <summary>11/12 800ab61c: +8e = |motion scale x root scale z x pose +10| (each product shifted by 12).</summary>
    private static void Reach(GearController c, byte[] pose) => c.Set16(0x8e, Math.Abs(PoseS16(pose, 0x10) * (c.MotionScale * c.Skeleton.S16(0, GearSkeleton.Scale + 4) >> 12) >> 12));

    partial void RegisterTracks()
    {
        // 08 800ab46c: every unheld track released (800a2acc), then the sub-timeline stops (800aeeec: +98 = -1).
        Set(0x08, (c, _) => { ReleaseAll(c.Skeleton); c.Set16(0x98, -1); });
        // 09 800ab484: the tracks of group `argument` released (800a2bb8).
        Set(0x09, (c, f) => ReleaseGroup(c.Skeleton, f.Argument));
        // 0a 800ab49c / 0d 800ab554 / 0e 800ab570: record `argument`'s tracks released: all channels / rotation / translation (800a216c).
        Set(0x0a, (c, f) => ReleaseRecord(c.Skeleton, f.Argument, 7));
        Set(0x0d, (c, f) => ReleaseRecord(c.Skeleton, f.Argument, 1));
        Set(0x0e, (c, f) => ReleaseRecord(c.Skeleton, f.Argument, 2));
        // 0b 800ab4b8: every unheld track released, then records 1.. at rotation 0 and translation 0, marked +04/+05.
        Set(0x0b, (c, _) =>
        {
            var s = c.Skeleton; ReleaseAll(s);
            for (int r = 1; r < s.Count; r++)
            {
                for (int axis = 0; axis < 3; axis++) { s.Set16(r, GearSkeleton.Rotation + axis * 2, 0); s.Set32(r, GearSkeleton.Translation + axis * 4, 0); }
                s.Set8(r, 4, 1); s.Set8(r, 5, 1);
            }
        });
        // 0c 800ab520: the root's angular and linear velocity and acceleration (+70..+86) = 0.
        Set(0x0c, static (c, _) => { for (int at = 0x70; at < 0x88; at += 2) c.Set16(at, 0); });
        // 10 800ab5b0: pose `argument` (800af518) set at once (800a1b50).
        Set(0x10, (c, f) => StaticPose(c.Skeleton, Host.Pose(c, f.Argument, out _)));
        // 11 800ab5d4: pose `argument`'s delta tracks (800a2434; operand: group low byte, repeat high byte) unless the
        // stance is held; +8e = the pose's reach; flags -1; its event list becomes the sub-timeline (800ae1bc).
        // 12 800ab678: the same through 800a2704 (static samples written as well), without the event list.
        Handler poseTracks = (c, f) =>
        {
            var pose = Host.Pose(c, f.Argument, out bool held);
            int word = f.U16();
            if (held) return;
            TrackPose(c.Skeleton, pose, word >> 8, word & 0xff, f.Opcode == 0x12);
            Reach(c, pose);
            f.Flags = -1;
            if (f.Opcode == 0x11) PoseTimeline(c, pose, word >> 8);
        };
        Set(0x11, poseTracks); Set(0x12, poseTracks);
        // 13 800ab704: a transition to a pose (operand 1: pose low byte, group high byte; operand 2: repeat low byte, ticks
        // high byte; argument bit 0 approach) (800a1cf4); flags -1; the sub-timeline stops (800aeeec).
        Set(0x13, (c, f) =>
        {
            int first = f.U16(), second = f.U16();
            f.Flags = -1;
            var pose = Host.Pose(c, first & 0xff, out _);
            TransitionPose(c.Skeleton, pose, second >> 8, f.Argument, second & 0xff, first >> 8);
            c.Set16(0x98, -1);
        });
        // 18 800abbcc: pose `argument`'s event list becomes the sub-timeline, the s16 operand as its repeat (800ae1bc).
        Set(0x18, (c, f) => { var pose = Host.Pose(c, f.Argument, out _); PoseTimeline(c, pose, f.S16()); });
        // 19 800abbf8: the sub-timeline stops (800aeeec: +98 = -1).
        Set(0x19, static (c, _) => c.Set16(0x98, -1));
        // 1d 800abf2c: a bone track (800af678) on record `argument`: operand 1 selector (low) and mode (high), operand 2
        // group (low) and repeat (high), then start x/y/z, target x/y/z and ticks (s16); flags -1.
        Set(0x1d, (c, f) =>
        {
            int first = f.U16(), second = f.U16();
            int[] start = [f.S16(), f.S16(), f.S16()], target = [f.S16(), f.S16(), f.S16()];
            int ticks = f.S16();
            f.Flags = -1;
            BoneTrack(c, f.Argument, first & 0xff, first >> 8, second & 0xff, second >> 8, start, target, ticks);
        });
        // 1e 800abfec: +37 = argument (8009f1c4 builds the matrices when set, else 8009ef3c).
        Set(0x1e, static (c, f) => c.Set8(0x37, f.Argument));
        // 23 800ac154: visibility of the s16 operand's record = argument (800afa98).
        Set(0x23, static (c, f) => Visibility(c.Skeleton, f.S16(), f.Argument));
        // 27 800ac520: the matrices now (+37: 8009f1c4, else 8009ef3c).
        Set(0x27, static (c, _) => BuildMatrices(c.Skeleton, c.MotionScale, c.U8(0x37) != 0));
        // 40 800acbdc: the root turns to the three s16 operands over `argument` updates (800adf1c, shared with 41); flags -1.
        Set(0x40, (c, f) =>
        {
            short x = (short)f.U16(), y = (short)f.U16(), z = (short)f.U16();
            f.Flags = -1;
            Turn(c.Skeleton, 0, f.Argument, x, y, z);
        });
        // 62 800ad68c: a bone write (800afd98) on the s16 record with mode `argument` and the three s16 values.
        Set(0x62, static (c, f) => { int record = f.S16(); int x = f.S16(), y = f.S16(), z = f.S16(); BoneWrite(c.Skeleton, record, f.Argument, x, y, z); });
        // 26 800ac4a8: every Gear the selector names (800af438 mask; slots 0..0ch) is detached (+5c = ffh).
        Set(0x26, (c, f) =>
        {
            int mask = (1 << (Select(c, f.Argument) & 0x1f)) & 0xffff;
            for (int slot = 0; slot < 13; slot++) if ((mask >> slot & 1) != 0 && Host.Gear(slot) is { } gear) gear.Set8(0x5c, 0xff);
        });
        // 38 800ac8f0 / 39 800ac930: an aim track on the root's rotation (800ae098: kind 7 yaw and pitch / 8 yaw) at the
        // goal +88..+8c: +04 = its distance + 1, +06 = argument, +08 = operand low byte, ticks = operand high byte, group feh.
        Handler aim = (c, f) =>
        {
            int word = f.U16();
            var s = c.Skeleton;
            var t = s.Track(0, 0) ?? TrackPool.Allocate();
            if (t == null) return;
            t.InUse = true; t.Mode = (f.Opcode == 0x38 ? 0 : 1) + 7; t.Repeat = 0; t.Group = 0xfe; t.Data = [];
            int x = c.S16(0x88), y = c.S16(0x8a), z = c.S16(0x8c);
            int dx = x - s.S32(0, GearSkeleton.Translation), dy = y - s.S32(0, GearSkeleton.Translation + 4), dz = z - s.S32(0, GearSkeleton.Translation + 8);
            t.Set16(4, Root(unchecked(dx * dx + dy * dy + dz * dz)) + 1); t.Set16(6, f.Argument); t.Set16(8, word & 0xff);
            t.Set16(0xa, x); t.Set16(0xc, y); t.Set16(0xe, z); t.Set16(0x10, 0); t.Set16(0x12, word >> 8);
            s.Tracks[0, 0] = t;
        };
        Set(0x38, aim); Set(0x39, aim);
        // 3d 800aca3c: when a queued request (+2f + i, i = 1..+2b-1) is animation `argument`, the queue empties (+2b = 0)
        // and each request i = 1..count-1 starts (800aa934 with the Gear of slot +2b+i and animation +2f+i); the program
        // then leaves without storing its cursor (800ad4d8).
        Set(0x3d, (c, f) =>
        {
            int count = c.U8(0x2b);
            if (count < 2) return;
            bool queued = false;
            for (int i = 1; i < count; i++) if (c.U8(0x2f + i) == f.Argument) { queued = true; break; }
            if (!queued) return;
            c.Set8(0x2b, 0);
            for (int i = 1; i < count; i++)
                if (Host.Gear(c.U8(0x2b + i)) is { } source) StartFrom(c, source, c.U8(0x2f + i));
            f.Left = true;
        });
        // 6b 800add04: the s16 operand's record rotation order (+06) = argument.
        Set(0x6b, static (c, f) => c.Skeleton.Set8(f.S16(), 6, f.Argument));
    }
}
