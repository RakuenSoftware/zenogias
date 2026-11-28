// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;

namespace Xeno.Battle;

/// <summary>
/// Module 3's shatter (entry 801fc4c4, tick 801fc0cc, draw 801fc1a8, end 801fc074): a kernel task of 74h bytes without a
/// parent (8001d1d8 with a1 = 0) that takes over a model's TMD object (+6c) and gives every polygon a fragment of 54h bytes
/// (+70): rotation +00..+04, spin +08..+0c, place +10..+18 (16.16), velocity +20..+28, gravity +30, and the corner offsets
/// from the polygon's centre +34.. (four SVECTORs; a triangle repeats its third corner). The model's matrix (object +0c, 20h
/// bytes) is kept at +38..+54 and the life (+5c) counts down each frame; below zero the task ends (its +0c, 801fc074). The
/// draw (801fc1a8): <see cref="FragmentMatrix"/> and <see cref="FragmentCorners"/>.
/// </summary>
public sealed class BattleShatterDrawing : BattleModuleDrawing
{
    public const int FragmentSize = 0x54;
    /// <summary>The task the model belonged to (its drawing object's +34 / +2c / +30 cleared by 800b6a7c).</summary>
    public readonly BattleEffectTask Source;
    /// <summary>The TMD (bank and offset of its header) and its first object's primitives, in TMD order.</summary>
    public readonly byte[] Model;
    public readonly int ModelAt;
    /// <summary>+38..+54: the model's matrix (object +0c) at the start.</summary>
    public readonly byte[] Matrix;
    /// <summary>+70: the fragments, 54h bytes each, in retail layout.</summary>
    public readonly byte[] Fragments;
    public readonly int Count;
    /// <summary>+5c: frames left (b5 &lt;&lt; 2 at the start).</summary>
    public int Life;
    /// <summary>Each fragment's TMD primitive mode byte (bit 3: a quad, four corners; else three).</summary>
    public readonly byte[] Modes;
    /// <summary>The packet colours of buffer +2c as the shatter took them (<see cref="BattleModelPackets.Stride"/> bytes a
    /// primitive); <see cref="ColoursUnknown"/>: a type-7 draw lit them with registers left by other drawing;
    /// <see cref="BuffersDiffer"/>: the other buffer held other colours (the frame parity decided).</summary>
    public byte[] Colours = [];
    public bool ColoursUnknown, BuffersDiffer;

    public BattleShatterDrawing(BattleEffectTask source, byte[] model, int modelAt, byte[] matrix, int count, int life)
    {
        Source = source; Model = model; ModelAt = modelAt; Matrix = matrix; Count = count; Life = life;
        Fragments = new byte[count * FragmentSize]; Modes = new byte[count];
    }

    /// <summary>The model's matrix as kept (+38: 3 x 3 s16, pad, translation s32 x 3).</summary>
    public Xeno.Field.GteMatrix ModelMatrix()
    {
        short S(int at) => BinaryPrimitives.ReadInt16LittleEndian(Matrix.AsSpan(at)); int I(int at) => BinaryPrimitives.ReadInt32LittleEndian(Matrix.AsSpan(at));
        return new(S(0), S(2), S(4), S(6), S(8), S(0xa), S(0xc), S(0xe), S(0x10), I(0x14), I(0x18), I(0x1c));
    }

    /// <summary>801fc1a8 for fragment <paramref name="n"/>: the GTE matrix its corners are projected with: the frame's view
    /// (8004fbb8) composed with the kept model matrix (8004931c), composed with the fragment's own: the rotation of its angles
    /// +00..+04 (8003f738) and the whole part of its place (+12, +16, +1a; 80049d9c).</summary>
    public Xeno.Field.GteMatrix FragmentMatrix(in Xeno.Field.GteMatrix view, int n)
    {
        var own = Xeno.Field.PsxGte.RotMatrix(S16(n, 0), S16(n, 2), S16(n, 4)) with { TX = S16(n, 0x12), TY = S16(n, 0x16), TZ = S16(n, 0x1a) };
        return Xeno.Field.PsxGte.CompMatrix(Xeno.Field.PsxGte.CompMatrix(view, ModelMatrix()), own);
    }

    /// <summary>The corner vectors 801fc1a8 projects for fragment <paramref name="n"/> (8004a73c for a quad, 8004a67c for a
    /// triangle), in the GPU packet's vertex order: +34, +3c, +44 (and +4c).</summary>
    public (int X, int Y, int Z)[] FragmentCorners(int n)
    {
        var corners = new (int, int, int)[(Modes[n] & 8) != 0 ? 4 : 3];
        for (int k = 0; k < corners.Length; k++) corners[k] = (S16(n, 0x34 + k * 8), S16(n, 0x36 + k * 8), S16(n, 0x38 + k * 8));
        return corners;
    }

    public int S32(int fragment, int at) => BinaryPrimitives.ReadInt32LittleEndian(Fragments.AsSpan(fragment * FragmentSize + at));
    public short S16(int fragment, int at) => BinaryPrimitives.ReadInt16LittleEndian(Fragments.AsSpan(fragment * FragmentSize + at));
    internal void Set32(int fragment, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(Fragments.AsSpan(fragment * FragmentSize + at), value);
    internal void Set16(int fragment, int at, int value) => BinaryPrimitives.WriteInt16LittleEndian(Fragments.AsSpan(fragment * FragmentSize + at), unchecked((short)value));

    /// <summary>801fc0cc: every fragment moves by its velocity, turns by its spin, its vertical velocity grows by its gravity;
    /// then the life counts down and the task ends below zero.</summary>
    public override bool Tick()
    {
        for (int n = 0; n < Count; n++)
        {
            Set32(n, 0x10, S32(n, 0x10) + S32(n, 0x20));
            Set32(n, 0x14, S32(n, 0x14) + S32(n, 0x24)); Set32(n, 0x18, S32(n, 0x18) + S32(n, 0x28));
            Set16(n, 0, S16(n, 0) + S16(n, 8)); Set16(n, 2, S16(n, 2) + S16(n, 0xa)); Set16(n, 4, S16(n, 4) + S16(n, 0xc));
            Set32(n, 0x24, S32(n, 0x24) + S32(n, 0x30));
        }
        return --Life < 0;
    }
}

public sealed partial class BattleEffectVm
{
    /// <summary>The model draws of the frame (80025718 / 800257f0, a model task: +3c mode 2, drawing type 2, 7 or 15): the
    /// object's matrix +0c as they leave it, which the shatter keeps. 80022038 rebuilds its rotation when +3c bit 28 is set
    /// (then clears it): 80022090, RotMatrix of the object's angles +00..+04 (8003f738) with row i scaled by +06 / +08 / +0a
    /// (ScaleMatrixL 8004974c), or with +40 bit 0 column j (MulMatrix0 8004920c with the identity at 80018644 rows-scaled);
    /// then a non-zero motion scale +3a scales every column by +3a &gt;&gt; 1 (800221c4: ScaleMatrix 80049dcc); the draw then puts
    /// the place's whole parts in its translation (80049d9c). Then each module drawing's draw writes its state
    /// (<see cref="BattleModuleDrawing.Draw"/>).</summary>
    private void DrawModelMatrices()
    {
        // 800be804..800be840: the frame's packet buffer flips before the draws ([gp+188], 800250e0).
        DrawBuffer ^= 1;
        foreach (var task in Tasks)
        {
            if (task.Released || task.Model == null || (task.U32(0x3c) & 3) != 2 || task.DrawRoutine != 0) continue;
            int type = (int)((task.U32(0x40) >> 13) & 0xf);
            if (type is not (2 or 7 or 15)) continue;
            RebuildObjectMatrix(task);
            if (type == 7 && task.ModelKind == SpriteModelKind.Tmd) LightPackets(task);
        }
        foreach (var task in Tasks) if (!task.Released && task.ModuleDrawing is { } drawing) drawing.Draw();
    }

    /// <summary>The packet buffer of this frame (800d3b34: 0 at battle start, 800b7980; flipped each frame), 0 = object +2c.</summary>
    public int DrawBuffer;
    /// <summary>The executable's light and colour matrices (8004fda0 / 8004fd80) a type-7 draw with +40 bit 1 starts from;
    /// null = not loaded (type-7 packet colours are then not computed).</summary>
    public BattleModelPackets.StaticLights? StaticLights;
    private readonly System.Collections.Generic.Dictionary<(byte[], int), Xeno.Disc.TmdObject> _tmds = new();

    /// <summary>The first object of a task's TMD (f3), decoded once.</summary>
    internal Xeno.Disc.TmdObject TmdOf(BattleEffectTask task)
    {
        var key = (task.Model!, task.ModelAt);
        if (!_tmds.TryGetValue(key, out var model)) _tmds[key] = model = Xeno.Disc.PsxTmd.Decode(task.Model!, task.ModelAt)[0];
        return model;
    }

    /// <summary>800257f0's packet colours (<see cref="BattleModelPackets"/>): with +40 bit 1 the lights it sets, NCS / NCT
    /// into this frame's buffer; without, the registers other drawing left (marked unknown).</summary>
    private void LightPackets(BattleEffectTask task)
    {
        if (StaticLights is not { } statics) return;
        var model = TmdOf(task); int buffer = DrawBuffer;
        var colours = task.PacketColours[buffer] ??= BattleModelPackets.Prepared(model);
        if ((task.U32(0x40) & 2) == 0) { task.PacketLightsUnknown[buffer] = true; return; }
        BattleModelPackets.Light(model, colours, BattleModelPackets.Lights(statics, task));
        task.PacketLightsUnknown[buffer] = false;
    }

    /// <summary>80022038 (rebuild the object's matrix +0c when +3c bit 28 is set, then clear it) and 80049d9c (the place's whole
    /// parts as its translation +20..+28).</summary>
    public static void RebuildObjectMatrix(BattleEffectTask task)
    {
        var o = task.Object;
        if ((task.U32(0x3c) & 0x10000000u) != 0) { ObjectRotation(task); task.Set32(0x3c, task.U32(0x3c) & ~0x10000000u); }
        BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(0x20), task.S16(2)); BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(0x24), task.S16(6)); BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(0x28), task.S16(0xa));
    }

    /// <summary>80022090: the object's matrix +0c rotation (see <see cref="DrawModelMatrices"/>).</summary>
    public static void ObjectRotation(BattleEffectTask task)
    {
        var o = task.Object;
        void S16(int at, int v) => BinaryPrimitives.WriteInt16LittleEndian(o.AsSpan(at), unchecked((short)v));
        var g = ObjectRotationMatrix(task);
        S16(0xc, g.M11); S16(0xe, g.M12); S16(0x10, g.M13); S16(0x12, g.M21); S16(0x14, g.M22); S16(0x16, g.M23); S16(0x18, g.M31); S16(0x1a, g.M32); S16(0x1c, g.M33);
    }

    /// <summary>The object's matrix +0c as the model draws keep it (written by <see cref="ObjectRotation"/>), no translation.</summary>
    public static Xeno.Field.GteMatrix ObjectMatrix(BattleEffectTask task) => new(task.ObjectS16(0xc), task.ObjectS16(0xe), task.ObjectS16(0x10),
        task.ObjectS16(0x12), task.ObjectS16(0x14), task.ObjectS16(0x16), task.ObjectS16(0x18), task.ObjectS16(0x1a), task.ObjectS16(0x1c), 0, 0, 0);

    /// <summary>80022090's rotation: RotMatrix of the angles, rows (or with +40 bit 0 columns) scaled, then the motion scale.</summary>
    private static Xeno.Field.GteMatrix ObjectRotationMatrix(BattleEffectTask task)
    {
        var m = new Xeno.Battling.BattlingMatrix();
        Xeno.Battling.BattlingMath.RotMatrix(task.ObjectS16(0), task.ObjectS16(2), task.ObjectS16(4), ref m);
        Xeno.Field.GteMatrix g;
        if ((task.U32(0x40) & 1) == 0) { Xeno.Battling.BattlingMath.ScaleMatrixRows(ref m, task.ObjectS16(6), task.ObjectS16(8), task.ObjectS16(0xa)); g = new(m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22, 0, 0, 0); }
        else
        {
            // 80018644 holds the identity: its rows scaled (8004974c) make diag(+06, +08, +0a), and MulMatrix0
            // (8004920c) puts the rotation before it.
            var scaled = new Xeno.Field.GteMatrix(task.ObjectS16(6), 0, 0, 0, task.ObjectS16(8), 0, 0, 0, task.ObjectS16(0xa), 0, 0, 0);
            g = Xeno.Field.PsxGte.MulMatrix(new(m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22, 0, 0, 0), scaled);
        }
        int motion = task.U16(0x3a) >> 1;
        if (motion != 0)
        {
            var b = new Xeno.Battling.BattlingMatrix { M00 = g.M11, M01 = g.M12, M02 = g.M13, M10 = g.M21, M11 = g.M22, M12 = g.M23, M20 = g.M31, M21 = g.M32, M22 = g.M33 };
            Xeno.Battling.BattlingMath.ScaleMatrix(ref b, motion, motion, motion);
            g = new(b.M00, b.M01, b.M02, b.M10, b.M11, b.M12, b.M20, b.M21, b.M22, 0, 0, 0);
        }
        return g;
    }

    /// <summary>The module 3 file, matched whole (3612 bytes: the shatter's entry, tick and draw 801fc000..801fce1c).</summary>
    private const string ShatterModule = "8c303aab8a88012d916e8d033f2e4cda36f388ecbb3d684a8d4729c1af3a78a3";

    /// <summary>801fc4c4's corner index offsets in a TMD primitive (from its header) by the key (mode &amp; 1c) | (flag bit 0
    /// clear) &lt;&lt; 8; four offsets for a quad (key bit 3), three for a triangle. Other primitives are not handled there (the
    /// routine would read the corners of the previous primitive).</summary>
    private static int[]? ShatterCorners(int key) => key switch
    {
        0x00 => [8, 0xa, 0xc], 0x04 => [0x14, 0x16, 0x18], 0x08 => [8, 0xa, 0xc, 0xe], 0x0c => [0x18, 0x1a, 0x1c, 0x1e],
        0x10 => [0x10, 0x12, 0x14], 0x14 => [0x1c, 0x1e, 0x20], 0x18 => [0x14, 0x16, 0x18, 0x1a], 0x1c => [0x24, 0x26, 0x28, 0x2a],
        0x100 => [0xa, 0xc, 0xe], 0x104 => [0x12, 0x14, 0x16], 0x108 => [0xa, 0xc, 0xe, 0x10], 0x10c => [0x16, 0x18, 0x1a, 0x1c],
        0x110 => [0x10, 0x16, 0x1a], 0x114 => [0x12, 0x16, 0x1a], 0x118 or 0x11c => [0x16, 0x1a, 0x1e, 0x22],
        _ => null,
    };

    private static void RegisterShatter()
    {
        // f9 1d 800b494c -> 800b6a7c: the six bytes at operand + s16: without a motion scale (+3a) gravity ((s8 b1 << 3) | b0)
        // << 5, speed b2 << 13 and its random part b3 << 13; with one each through 80022cac (<< 8, << 16, << 16); spin b4 << 4,
        // life b5 << 2. 801fc4c4 of the loaded module (3) takes the drawing object's TMD object (+34), packets (+2c) and matrix
        // (+0c); the object's +34, +2c and +30 are cleared after.
        RegisterSub(static (vm, task, at, o) =>
        {
            int record = o.At + o.S16(0); var d = o.Data;
            if (vm.ModuleIdentity() != ShatterModule) throw new BattleEffectException($"Battle effect f9 1d on {task.Name} calls 801fc4c4 of module {vm.ModuleLoaded}, whose code is not module 3's shatter (the routine at that address is not ported).");
            if (task.Model is not { } model || task.ModelKind != SpriteModelKind.Tmd) throw new BattleEffectException($"Battle effect f9 1d on {task.Name} shatters the drawing object's TMD object (+34), and the task draws no TMD (f3).");
            // With a motion scale f3 left the vertices scaled in the bank (800b1ea0, ScaleTmdVertices); the shatter reads them so.
            int gravity, speed, spread;
            int packed = (sbyte)d[record + 1] << 3 | d[record];
            if (task.U16(0x3a) != 0) { gravity = MotionScale(task, packed) << 8; speed = MotionScale(task, d[record + 2]) << 16; spread = MotionScale(task, d[record + 3]) << 16; }
            else { gravity = packed << 5; speed = d[record + 2] << 13; spread = d[record + 3] << 13; }
            vm.StartShatter(task, model, task.ModelAt, gravity, speed, spread, d[record + 4] << 4, d[record + 5] << 2);
            task.Model = null; task.ModelAt = -1; vm.Host.Drew(task);
        }, 0x1d);
    }

    /// <summary>800b1ea0(TMD object, shift): unless the object's word +18 has bit 8000h (set here), each of its vertices
    /// (the s16 x, y, z at the object + word +00, word +04 of them, 8 bytes apart) is shifted left by <paramref name="shift"/>
    /// in place, in the loaded bank, so a later f3 of the same model does not scale it again. f3 (800c1b0c) calls it on the
    /// first object (800b168c: TMD + 0ch) with shift 3 when the task has a motion scale +3a; the object's matrix then carries
    /// the scale (+3a &gt;&gt; 1, 1000h = 1, see <see cref="DrawModelMatrices"/>). True when the vertices changed.</summary>
    internal bool ScaleTmdVertices(byte[] bank, int tmd, int shift)
    {
        int obj = tmd + 0xc;
        if (obj < 0 || obj + 0x1c > bank.Length) throw new BattleEffectException($"800b1ea0: the TMD object at 0x{obj:x} is outside its bank (0x{bank.Length:x} bytes).");
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(bank.AsSpan(obj + 0x18));
        if ((flags & 0x8000) != 0) return false;
        BinaryPrimitives.WriteUInt32LittleEndian(bank.AsSpan(obj + 0x18), flags | 0x8000);
        int vertices = obj + BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(obj)), count = BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(obj + 4));
        if (count == 0) return true;
        if (count < 0 || vertices < 0 || vertices + count * 8 > bank.Length) throw new BattleEffectException($"800b1ea0: the TMD object at 0x{obj:x} has {count} vertices at 0x{vertices:x}, outside its bank (0x{bank.Length:x} bytes).");
        for (int n = 0; n < count; n++)
            for (int axis = 0; axis < 3; axis++)
            {
                var at = bank.AsSpan(vertices + n * 8 + axis * 2);
                BinaryPrimitives.WriteInt16LittleEndian(at, unchecked((short)(BinaryPrimitives.ReadInt16LittleEndian(at) << shift)));
            }
        return true;
    }

    /// <summary>801fc4c4(TMD object, packets, matrix, gravity, speed, spread, spin, life).</summary>
    private void StartShatter(BattleEffectTask task, byte[] model, int modelAt, int gravity, int speed, int spread, int spin, int life)
    {
        var arctangent = Arctangent ?? throw new BattleEffectException("The battle effect interpreter needs the kernel arctangent (8004b32c) for the shatter (800c0828).");
        int U32(int at) => BinaryPrimitives.ReadInt32LittleEndian(model.AsSpan(at));
        int table = modelAt + 12, vertices = table + U32(table), primitives = table + U32(table + 0x10), count = U32(table + 0x14);
        if (count < 0 || count > 0x10000 || primitives < 0 || primitives >= model.Length) throw new BattleEffectException($"Battle effect f9 1d on {task.Name}: the TMD at 0x{modelAt:x} has {count} primitives at 0x{primitives:x}, outside its bank.");
        var drawing = new BattleShatterDrawing(task, model, modelAt, task.Object.AsSpan(0xc, 0x20).ToArray(), count, life);
        // The shatter takes buffer +2c with the colours the draws left in it.
        drawing.Colours = (byte[]?)task.PacketColours[0]?.Clone() ?? BattleModelPackets.Prepared(TmdOf(task));
        drawing.ColoursUnknown = task.PacketLightsUnknown[0];
        drawing.BuffersDiffer = !System.Linq.Enumerable.SequenceEqual(task.PacketColours[0] ?? drawing.Colours, task.PacketColours[1] ?? BattleModelPackets.Prepared(TmdOf(task)));
        int cursor = primitives;
        ushort H(int at) => BinaryPrimitives.ReadUInt16LittleEndian(model.AsSpan(at));
        for (int n = 0; n < count; n++)
        {
            int flag = model[cursor + 2], mode = model[cursor + 3]; drawing.Modes[n] = (byte)mode; int key = (mode & 0x1c) | ((flag & 1) ^ 1) << 8;
            var corners = ShatterCorners(key) ?? throw new BattleEffectException($"Battle effect f9 1d on {task.Name}: TMD primitive {n} (flag {flag:x2}, mode {mode:x2}) is not one 801fc4c4 shatters (it would reuse the previous corners).");
            var points = new int[4];
            for (int k = 0; k < 4; k++) points[k] = vertices + H(cursor + corners[Math.Min(k, corners.Length - 1)]) * 8;
            short Axis(int corner, int axis) => (short)H(points[corner] + axis * 2);
            // The centre: the corners summed in 16 bits, a quad / 4 and a triangle / 3 (toward zero; 55555556h).
            var centre = new short[3];
            for (int axis = 0; axis < 3; axis++)
            {
                int sum = (short)(Axis(0, axis) + Axis(1, axis) + Axis(2, axis) + (corners.Length == 4 ? Axis(3, axis) : 0));
                centre[axis] = (short)(corners.Length == 4 ? (sum < 0 ? sum + 3 : sum) >> 2 : (int)(((long)sum * 0x55555556L) >> 32) - (sum >> 31));
            }
            for (int k = 0; k < 4; k++) for (int axis = 0; axis < 3; axis++) drawing.Set16(n, 0x34 + k * 8 + axis * 2, Axis(k, axis) - centre[axis]);
            for (int axis = 0; axis < 3; axis++) drawing.Set32(n, 0x10 + axis * 4, centre[axis] << 16);
            // The velocity: (speed + rand * spread >> 8, 0, 0) turned by RotMatrix(0, ratan2(dz, dx), ratan2(dy, planar)) of the
            // centre seen from the point at 801fce14 (0, 0, 0) (800c0828, 8003f738, ApplyMatrixLV 8004947c).
            int r = (Host.Random() & 0xff) * spread; r = (r < 0 ? r + 0xff : r) >> 8;
            int dx = centre[0], dy = centre[1], dz = centre[2];
            int planar = Xeno.Battling.BattlingMath.SquareRoot0(unchecked(dx * dx + dz * dz));
            var matrix = new Xeno.Battling.BattlingMatrix();
            Xeno.Battling.BattlingMath.RotMatrix(0, arctangent.Atan2(dz, dx), arctangent.Atan2(dy, planar), ref matrix);
            Xeno.Battling.BattlingMath.Apply(matrix, new Xeno.Battling.BattlingVector { X = speed + r }, out var velocity);
            drawing.Set32(n, 0x20, velocity.X); drawing.Set32(n, 0x24, velocity.Y); drawing.Set32(n, 0x28, velocity.Z);
            drawing.Set16(n, 0, 0); drawing.Set16(n, 2, 0); drawing.Set16(n, 4, 0);
            for (int axis = 0; axis < 3; axis++)
            {
                int s = (Host.Random() & 0xff) * spin; int v = (s < 0 ? s + 0xff : s) >> 8; int half = (v + (int)((uint)s >> 31)) >> 1;
                drawing.Set16(n, 8 + axis * 2, v - half);
            }
            drawing.Set32(n, 0x30, gravity);
            cursor += (model[cursor + 1] + 1) * 4;
        }
        var shatter = new BattleEffectTask { Name = $"{task.Name}/module 3 shatter", Ticker = BattleEffectTicker.ModuleDrawing, ModuleDrawing = drawing };
        Add(shatter); CountModule("shatter"); Host.Spawned(shatter);
    }
}
