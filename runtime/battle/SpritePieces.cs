using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Xeno.Field;

namespace Xeno.Battle;

/// <summary>One textured quad (POLY_FT4) a kernel sprite object links for one built part: corners xy0..xy3 (SX / SY of the
/// GTE), texels uv0..uv3, the colour word (+4: colour and code, bit 0 of the code raw texels, bit 1 semi-transparent),
/// the texture page (+16) and CLUT (+0e) words, and the part's subgroup.</summary>
public readonly record struct SpritePiecePacket(short X0, short Y0, short X1, short Y1, short X2, short Y2, short X3, short Y3,
    byte U0, byte V0, byte U1, byte V1, byte U2, byte V2, byte U3, byte V3, uint Colour, ushort Page, ushort Clut, int Subgroup)
{
    public bool Raw => (Colour & 0x01000000u) != 0;
    public bool SemiTransparent => (Colour & 0x02000000u) != 0;
    /// <summary>The page's semi-transparency rate (bits 5..6).</summary>
    public int Rate => (Page >> 5) & 3;
}

/// <summary>
/// The kernel's sprite object drawing (8001e298: 8001e148 sets the matrix, 8001e3d8 links the parts), the one routine field
/// and battle sprites draw through. Each built part (<see cref="BattleEffectTask.Parts"/>) becomes a quad whose four
/// corners are the part's rectangle (scaled by the object's shift +40 bits 8..12, mirrored by +3c bits 3 / 4, less the
/// object's pivot +3c / +3d of the drawing object) projected by the GTE (RotTransPers4 8004a73c: each corner floored to the
/// screen as RTPS computes it) through the sprite matrix, or per subgroup through that matrix turned by the subgroup
/// table's rotation and moved by its offsets.
/// </summary>
public static class SpritePieces
{
    /// <summary>8001e148 without the battle's frame step 80022038 (800591ad / 800591ae clear): the drawing object's matrix
    /// (+20 +0c) keeps <paramref name="rotation"/> and takes the translation <paramref name="view"/>'s translation + the view
    /// rotation applied to the task's place (+2 / +6 / +0a, ApplyMatrixSV 80049cec) + the pivot (+3c / +3d of the drawing
    /// object, shifted by +40 bits 8..12, x negated with +ac bit 2) scaled by +2c (toward zero).</summary>
    public static GteMatrix Place(BattleEffectTask task, in GteMatrix rotation, in GteMatrix view)
    {
        int shift = (int)((task.U32(0x40) >> 8) & 0x1f);
        int pivotY = (sbyte)task.Object[0x3d] << shift, pivotX = (sbyte)task.Object[0x3c] << shift;
        if ((task.SpeedWord & 4) != 0) pivotX = -pivotX;
        int scale = task.S16(0x2c);
        static int Scaled(int value, int scale) { int product = unchecked(value * scale); if (product < 0) product += 0xfff; return product >> 12; }
        var applied = PsxGte.RotTrans(view with { TX = 0, TY = 0, TZ = 0 }, task.S16(2), task.S16(6), task.S16(0xa));
        return rotation with
        {
            TX = unchecked(view.TX + applied.X + Scaled(pivotX, scale)),
            TY = unchecked(view.TY + applied.Y + Scaled(pivotY, scale)),
            TZ = unchecked(view.TZ + applied.Z),
        };
    }

    /// <summary>8001e3d8's subgroup mask table 8004faf8: subgroup g is skipped while +3d (the second byte of +3c) has bit g.</summary>
    private static bool Hidden(BattleEffectTask task, int group) => (task.U8(0x3d) & (1 << group)) != 0;

    /// <summary>
    /// 8001e3d8: the quads of the object's built parts (+40 bits 2..7 of them) in link order, projected through
    /// <paramref name="sprite"/> (the drawing object's matrix, <see cref="Place"/>) with projection distance
    /// <paramref name="h"/> and screen offset (<paramref name="offsetX"/>, <paramref name="offsetY"/>). A part whose
    /// subgroup entry has offsets (+0 / +1) or a z rotation (+6) is drawn through RotMatrix of the entry's rotations
    /// (8003f738; z negated when mirrored) composed after the sprite rotation (8004987c), translated by the sprite's
    /// translation plus the offsets (shifted, x negated when mirrored, scaled by +2c toward zero).
    /// </summary>
    public static void Project(BattleEffectTask task, in GteMatrix sprite, int h, int offsetX, int offsetY, List<SpritePiecePacket> into)
    {
        uint word40 = task.U32(0x40), mode = task.U32(0x3c);
        int shift = (int)((word40 >> 8) & 0x1f), count = (int)((word40 >> 2) & 0x3f);
        int pivotY = (sbyte)task.Object[0x3d] << shift, pivotX = (sbyte)task.Object[0x3c] << shift;
        if ((task.SpeedWord & 4) != 0) pivotX = -pivotX;
        bool mirror = (mode & 8) != 0, flip = (mode & 0x10) != 0;
        int scale = task.S16(0x2c);
        static int Scaled(int value, int scale) { int product = unchecked(value * scale); if (product < 0) product += 0xfff; return product >> 12; }
        int current = -1; bool shown = false; var matrix = sprite;
        for (int index = 0; index < count; index++)
        {
            var part = task.Parts.AsSpan(index * Xeno.Disc.SpriteBank.PartSize, Xeno.Disc.SpriteBank.PartSize);
            uint flags = BinaryPrimitives.ReadUInt32LittleEndian(part[0x14..]);
            int group = (int)(flags & 7);
            if (group != current)
            {
                current = group; shown = !Hidden(task, group); matrix = sprite;
                if (task.SubgroupTable is { } table)
                {
                    var entry = table.AsSpan(group * 8, 8);
                    if (BinaryPrimitives.ReadUInt16LittleEndian(entry) != 0 || BinaryPrimitives.ReadInt16LittleEndian(entry[6..]) != 0)
                    {
                        int dy = (sbyte)entry[1] << shift, dx = (sbyte)entry[0] << shift;
                        if (mirror) dx = -dx;
                        dy = Scaled(dy, scale); dx = Scaled(dx, scale);
                        short z = BinaryPrimitives.ReadInt16LittleEndian(entry[6..]);
                        var turn = PsxGte.RotMatrix(BinaryPrimitives.ReadInt16LittleEndian(entry[2..]), BinaryPrimitives.ReadInt16LittleEndian(entry[4..]), mirror ? (short)-z : z);
                        matrix = PsxGte.MulMatrix(sprite, turn) with { TX = unchecked(sprite.TX + dx), TY = unchecked(sprite.TY + dy), TZ = sprite.TZ };
                    }
                }
            }
            if (!shown) continue;
            int width = (short)(part[6] + (sbyte)part[8]) << shift, height = (short)(part[7] + (sbyte)part[9]) << shift;
            int x = BinaryPrimitives.ReadInt16LittleEndian(part) << shift, y = BinaryPrimitives.ReadInt16LittleEndian(part[2..]) << shift;
            if (mirror) { width = -width; x = -x; }
            if (flip) { height = -height; y = -y; }
            int left = x, right = x + width, top = y, bottom = y + height;
            if ((flags & 0x10) != 0) (left, right) = (right, left);
            if ((flags & 0x20) != 0) (top, bottom) = (bottom, top);
            left -= pivotX; right -= pivotX; top -= pivotY; bottom -= pivotY;
            // RotTransPers4(v0, v1, v2, v3 -> xy0, xy1, xy3, xy2): v0 (left, top), v1 (right, top), v2 (right, bottom), v3 (left, bottom).
            var p0 = FieldProjection.Rtps(matrix, ((short)left, (short)top, 0), h, offsetX, offsetY);
            var p1 = FieldProjection.Rtps(matrix, ((short)right, (short)top, 0), h, offsetX, offsetY);
            var p3 = FieldProjection.Rtps(matrix, ((short)right, (short)bottom, 0), h, offsetX, offsetY);
            var p2 = FieldProjection.Rtps(matrix, ((short)left, (short)bottom, 0), h, offsetX, offsetY);
            // 8001e874..8001e8d4: the texels; a quad drawn right to left starts one texel left (none below 0: one narrower).
            int w = part[6], u = part[4], v = part[5], du = w - 1, dv = part[7] - 1;
            if (p3.X < p0.X) { u--; if (u < 0) { u = 0; du = w - 2; } }
            into.Add(new SpritePiecePacket((short)p0.X, (short)p0.Y, (short)p1.X, (short)p1.Y, (short)p2.X, (short)p2.Y, (short)p3.X, (short)p3.Y,
                (byte)u, (byte)v, (byte)(u + du), (byte)v, (byte)u, (byte)(v + dv), (byte)(u + du), (byte)(v + dv),
                BinaryPrimitives.ReadUInt32LittleEndian(part[0x10..]), BinaryPrimitives.ReadUInt16LittleEndian(part[0xa..]), BinaryPrimitives.ReadUInt16LittleEndian(part[0xc..]), group));
        }
    }

    /// <summary>8001f6b0 (80021b98 after the colour bytes): an object of mode 1 (+3c bits 0..1) gives every built part its colour
    /// word +28 (colour and code: raw and semi-transparent bits) and the page's rate bits 5..6 = (+3c bits 5..7) - 1 (0 stays 0).</summary>
    public static void ApplyLook(BattleEffectTask task)
    {
        uint mode = task.U32(0x3c);
        if ((mode & 3) != 1) return;
        int rate = (int)((mode >> 5) & 7); if (rate != 0) rate--;
        uint colour = task.U32(0x28);
        for (int index = 0, count = task.PartCount; index < count; index++)
        {
            var part = task.Parts.AsSpan(index * Xeno.Disc.SpriteBank.PartSize, Xeno.Disc.SpriteBank.PartSize);
            BinaryPrimitives.WriteUInt32LittleEndian(part[0x10..], colour);
            ushort page = BinaryPrimitives.ReadUInt16LittleEndian(part[0xa..]);
            BinaryPrimitives.WriteUInt16LittleEndian(part[0xa..], (ushort)((page & 0xff9f) | (rate << 5)));
        }
    }
}
