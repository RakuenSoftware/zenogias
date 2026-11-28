// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battle;
using Xeno.Battling;
using Xeno.Field;

namespace Xeno.Menu;

/// <summary>
/// The mecha module's shadow quad under a Gear (801dcf5c, in the Gear drawing 801dcec8 of 801e7d14): a POLY_FT4 the slot's
/// controller holds at +b8 (two buffers of 28h bytes), set up when the slot is bound (801e78a8..801e790c: SetPolyFT4,
/// semi-transparent, colour (40h, 40h, 40h), CLUT 3cd0h, texels (0, e0h)..(fh, efh), page 5ah: the field's contact shadow
/// picture, 4-bit at (640, 256), subtracted), its corners projected each drawn frame:
/// <list type="number">
/// <item>Skipped while the controller's +4a has bit 0 (801dcf5c); nothing of the Gear is drawn while +34 is 0 (801dcf18).</item>
/// <item>The root's drawing matrix (record 0 +0c) composed with record 1's local matrix (+2c) (8004931c); MVMVA of (0, 0,
/// 1000h) and of (0, 0, 0) through it gives the record's forward point and its place; the heading is ratan2(dz, dx)
/// (8004b32c).</item>
/// <item>The quad's matrix: RotMatrix(0, -heading, 0) (8003f738) with translation (place x, the ground +60, place z), under
/// the camera (8004931c with the drawing's camera matrix), its rotation times the scale +1c - (ground - root y) / 4
/// (toward zero, not below 0) (80049acc).</item>
/// <item>RTPS of the corners (+26, 0, +28), (-+26, 0, +28), (+26, 0, -+28), (-+26, 0, -+28) (801dd110..801dd25c, the
/// controller's s16 half sizes) into the packet's four points.</item>
/// </list>
/// </summary>
public static class GearShadow
{
    public const uint Colour = 0x2e404040;
    public const int Clut = 0x3cd0, Page = 0x5a;

    /// <summary>The shadow packet of <paramref name="controller"/> drawn under <paramref name="camera"/> (H, screen offset
    /// of the drawing), or null when the drawing skips it.</summary>
    public static MenuPacket? Packet(GearController controller, in GteMatrix camera, BattlingArctangent arctangent, int h, int offsetX = FieldProjection.OffsetX, int offsetY = FieldProjection.OffsetY)
    {
        if (controller.U8(0x34) == 0 || (controller.U16(0x4a) & 1) != 0) return null;
        var s = controller.Skeleton;
        return Packet(s.Matrix(0, 0x0c), s.Matrix(1, 0x2c), s.S32(0, GearSkeleton.Translation + 4), (short)controller.S16(0x60), (short)controller.MotionScale,
            (short)controller.S16(0x26), (short)controller.S16(0x28), camera, arctangent, h, offsetX, offsetY);
    }

    /// <summary>The quad from its inputs: the root's drawing matrix (record 0 +0c), record 1's local matrix (+2c), the root's
    /// y (+60 of record 0), the ground (+60), the drawing scale (+1c), the half sizes (+26, +28) and the camera.</summary>
    public static MenuPacket Packet(in BattlingMatrix root, in BattlingMatrix record1, int rootY, int ground, int drawingScale, int halfX, int halfZ, in GteMatrix camera, BattlingArctangent arctangent, int h, int offsetX = FieldProjection.OffsetX, int offsetY = FieldProjection.OffsetY)
    {
        BattlingMath.Compose(root, record1, out var record);
        var ahead = BattlingMath.ApplyShort(record, 0, 0, 0x1000, true); var place = BattlingMath.ApplyShort(record, 0, 0, 0, true);
        int heading = arctangent.Atan2(ahead.Z - place.Z, ahead.X - place.X);
        var quad = PsxGte.RotMatrix(0, (short)-heading, 0) with { TX = place.X, TY = ground, TZ = place.Z };
        int scale = System.Math.Max(0, drawingScale - (ground - rootY) / 4);
        quad = PsxGte.ScaleMatrix(PsxGte.CompMatrix(camera, quad), scale, scale, scale);
        uint Corner(int cx, int cz) { var p = FieldProjection.Rtps(quad, (cx, 0, cz), h, offsetX, offsetY); return (uint)(ushort)p.X | (uint)(ushort)p.Y << 16; }
        return new MenuPacket([Colour, Corner(halfX, halfZ), (uint)Clut << 16 | 0xe0u << 8, Corner(-halfX, halfZ), (uint)Page << 16 | 0xe0u << 8 | 0xf, Corner(halfX, -halfZ), 0xefu << 8, Corner(-halfX, -halfZ), 0xefu << 8 | 0xf]);
    }
}
