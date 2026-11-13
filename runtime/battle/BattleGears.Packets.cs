using System;
using System.Buffers.Binary;
using Xeno.Battling;
using Xeno.Field;
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>
/// The Gears' GPU packets (<see cref="GearPackets"/>): built at each set-up (8009ec4c -> 8002c8cc) and rewritten by the Gear
/// draw every frame (800a9a50's loop 800a9e70 -> 8009f844 -> 8002c700), into the set-up's heap blocks
/// (<see cref="GearSetupHeap.Packets"/>), so a retail read past a skeleton finds the bytes retail finds there.
/// </summary>
public sealed partial class BattleGears
{
    /// <summary>The kernel state and the GTE the model routines share in the battle.</summary>
    public readonly GearPacketKernel PacketKernel = new();
    /// <summary>Whether 800c3d14 (the slots that take the pulsing back colour) is modelled: not yet.</summary>
    private const bool BackColourModelled = false;
    /// <summary>800c3666: the party Gears' texture places taken (bits 0..2; 800bb540 takes the first free one).</summary>
    private int _texturePlaces;

    /// <summary>800bb540: a party Gear's texture place: the first free of the three (800c3666), the page at 800c3668 + 4n
    /// (x, y), the CLUT at (0, 1c0h + slot).</summary>
    private (int X, int Y, int ClutX, int ClutY) PartyPlace(int slot)
    {
        int n = 0; while (n < 3 && (_texturePlaces >> n & 1) != 0) n++;
        if (n == 3) throw new GearProgramException($"Slot {slot}: 800bb540 finds no free texture place (800c3666 = {_texturePlaces:x}) and reads past the three at 800c3668.");
        _texturePlaces |= 1 << n;
        int at = checked((int)(0x800c3668 - GearRigSource.BattleOverlayBase)) + n * 4;
        return (BinaryPrimitives.ReadInt16LittleEndian(Overlay.AsSpan(at)), BinaryPrimitives.ReadInt16LittleEndian(Overlay.AsSpan(at + 2)), 0, slot + 0x1c0);
    }

    /// <summary>The executable's screen bounds 800500f8 / 800500fc and ordering-table shift 80050100.</summary>
    private void ReadPacketBounds()
    {
        var exe = _disc.Executable(); uint load = BinaryPrimitives.ReadUInt32LittleEndian(exe.AsSpan(0x18));
        uint W(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(exe.AsSpan(checked((int)(0x800 + address - load))));
        PacketKernel.XBound = W(0x800500f8); PacketKernel.YBound = W(0x800500fc); PacketKernel.OrderShift = (int)W(0x80050100);
    }

    private static void SetMatrix(GteRegisters g, int at, in BattlingMatrix m)
    {
        static uint P(short a, short b) => (ushort)a | (uint)(ushort)b << 16;
        g.WriteControl(at, P(m.M00, m.M01)); g.WriteControl(at + 1, P(m.M02, m.M10)); g.WriteControl(at + 2, P(m.M11, m.M12));
        g.WriteControl(at + 3, P(m.M20, m.M21)); g.WriteControl(at + 4, (ushort)m.M22);
    }

    private static BattlingMatrix Matrix(in GteMatrix m) => new() { M00 = m.M11, M01 = m.M12, M02 = m.M13, M10 = m.M21, M11 = m.M22, M12 = m.M23, M20 = m.M31, M21 = m.M32, M22 = m.M33, Tx = m.TX, Ty = m.TY, Tz = m.TZ };

    /// <summary>The frame's view matrix 800d30bc (800bb9d4, before the controllers and the camera tracks run: LookAt of the
    /// drawn eye and target, the shake in its translation).</summary>
    private BattlingMatrix DrawView()
    {
        var v = Matrix(Camera.View()); var s = Camera.ShakeOffset;
        v.Tx += s.X; v.Ty += s.Y; v.Tz += s.Z;
        return v;
    }

    /// <summary>800a9e38..800a9f3c: with 800c3b74, the colour matrix [800d2fc0] (80049f5c: column 0 the arena light's
    /// colour +46c..+470, columns 1 / 2 the point lights' colours), then for slots 0..1eh with a controller the back colour
    /// (8004a0ec: the arena's +474..+476 &lt;&lt; 4), 80050104 = 0 for +4a bit 6 else 1, and 8009f844 in mode 1 into buffer
    /// half <paramref name="half"/> (800be808's +c84).</summary>
    public void DrawGears(in BattlingMatrix view, int half)
    {
        if (!(Effects?.Flag800c3b74 ?? true)) return;   // 800c3b74 (the effect interpreter's subs 57 / 58)
        var k = PacketKernel; var g = k.Gte;
        // The battle's GTE before the draw: InitGeom (8001b894), SetGeomScreen 200h, the draw context's offset.
        g.WriteControl(24, (uint)(Camera.GeomOffsetX << 16)); g.WriteControl(25, (uint)(Camera.GeomOffsetY << 16)); g.WriteControl(26, BattleCamera.ScreenDistance);
        g.WriteControl(27, unchecked((uint)GteDepthCue.Battle.Dqa)); g.WriteControl(28, (uint)GteDepthCue.Battle.Dqb); g.WriteControl(29, 0x155); g.WriteControl(30, 0x100);
        // RGBC is the last GTE user's (not modelled before the draw).
        g.RgbcKnown = false; Array.Clear(g.ColourCodeKnown);
        var colour = new BattlingMatrix
        {
            M00 = (short)ArenaWord(0x46c), M10 = (short)ArenaWord(0x46e), M20 = (short)ArenaWord(0x470),
            M01 = (short)Ribbons[0].Colour[0], M11 = (short)Ribbons[0].Colour[1], M21 = (short)Ribbons[0].Colour[2],
            M02 = (short)Ribbons[1].Colour[0], M12 = (short)Ribbons[1].Colour[1], M22 = (short)Ribbons[1].Colour[2],
        };
        SetMatrix(g, 16, colour);
        for (int slot = 0; slot < 0x1f; slot++)
        {
            if (Controllers[slot] is not { } c) continue;
            // A clone (800ab8e0, slots 13h..1eh) copied its owner's skeleton records, +68 / +6c included: it draws into the
            // owner's packet buffers.
            if ((SetUpBlocks[slot] ?? (slot >= 0x13 ? SetUpBlocks[c.U8(0x21)] : null)) is not { } blocks)
                throw new GearProgramException($"Gear {c.Name} (slot {slot}): 8009f844 draws it, and its set-up's blocks (packets, model) are not modelled.");
            int back = ArenaWord(0x474), blue = _arena[0x476];
            g.WriteControl(13, (uint)(back & 0xff) << 4); g.WriteControl(14, (uint)(back >> 8 & 0xff) << 4); g.WriteControl(15, (uint)blue << 4);
            k.Cull = (c.U16(0x4a) & 0x40) != 0 ? 0u : 1u;
            DrawGear(c, blocks, view, half);
            k.Cull = 0;
        }
    }

    /// <summary>
    /// 8009f844(controller, view, light matrix 800ccb94, 1) for the records' packets: nothing unless +34; the point lights
    /// (800d330a + 14h n, n = 0, 1) give the light matrix's rows 1 and 2 (8009f8f4..8009fb58: 0 while off; their positions
    /// 800d3304.. are not modelled, so a lit one makes every colour unknown); VR = CompMatrix(view, root +0c) (8009fb80),
    /// L' = MulMatrix0(light, root +2c) (8009ff24); per record from 1 with an object and +7 set: the light matrix
    /// MulMatrix0(L', +2c) (80049f2c), RT / TR = CompMatrix(VR, +2c), with +52 &gt; 0 the rotation a scale diagonal (+1c), its
    /// column 1 VR's when +52 is 1 (8009ffb8..800a001c); 8002c700(object, the half's buffer, mode 1).
    /// </summary>
    private void DrawGear(GearController c, GearSetupHeap blocks, in BattlingMatrix view, int half)
    {
        if (c.U8(0x34) == 0) return;
        var k = PacketKernel; var g = k.Gte;
        // The colours are unknown while a point light is lit (its position 800d3304.. is not modelled) and, until 800c3d14 is
        // modelled, always: 800bcd98(mask) (target selection 800720f0, 80080674, 8008adf4 ...) gives the masked slots
        // 800aa514's pulsing back colour instead of the arena's (800a9e84..800a9ec8).
        k.LightsKnown = Ribbons[0].Width == 0 && Ribbons[1].Width == 0 && BackColourModelled;
        var light = new BattlingMatrix { M00 = (short)ArenaWord(0x464), M01 = (short)ArenaWord(0x466), M02 = (short)ArenaWord(0x468) };
        RecordMatrices(view, light, c.Skeleton, c.U16(0x1c), (r, block, l, m) =>
        {
            SetMatrix(g, 8, l); SetMatrix(g, 0, m); g.WriteControl(5, (uint)m.Tx); g.WriteControl(6, (uint)m.Ty); g.WriteControl(7, (uint)m.Tz);
            if (block >= blocks.Objects.Length)
                throw new GearProgramException($"Gear {c.Name}: record {r} draws object {block}, past its model's {blocks.Objects.Length} objects (8009f6b0 reads the object table past its end).");
            var obj = new GearPackets.ModelObject(blocks.Model, block);
            // A record set up without an object (8009eeac: +68 = +6c = 0) that has one now draws at address 0 (+c84 * the
            // size): low kernel memory, which the model does not hold; the GTE runs the same.
            var packets = blocks.Packets[r] ?? new GearPacketMemory($"Gear {c.Name} record {r}: memory at 00000000 (+68 / +6c are 0, 8009eeac)", checked(2 * (int)obj.PacketSize));
            if (blocks.Packets[r] != null && (half + 1) * (int)obj.PacketSize > packets.Length)
                throw new GearProgramException($"Gear {c.Name}: record {r} draws object {block} ({obj.PacketSize:x}h of packets per half) into buffers built for {packets.Length / 2:x}h: retail writes past the block into the next heap block, which is not modelled.");
            GearPackets.DrawObject(k, obj, blocks.Objects[block], packets, half * (int)obj.PacketSize, $"Gear {c.Name} record {r} (object {block})");
        });
    }

    /// <summary>8009f844's matrices for the records it draws: VR = CompMatrix(view, root +0c) (8009fb80), L' =
    /// MulMatrix0(<paramref name="light"/> (rows 1 and 2 the point lights'), root +2c) (8009ff24); per record from 1 whose
    /// object (+8) is not ffffh and +7 is set: the light matrix MulMatrix0(L', +2c) (80049f2c), the drawing matrix
    /// CompMatrix(VR, +2c), with +52 &gt; 0 its rotation the scale diagonal (<paramref name="scale"/>, controller +1c) with
    /// column 1 VR's when +52 is 1 (8009ffb8..800a001c).</summary>
    public static void RecordMatrices(in BattlingMatrix view, in BattlingMatrix light, GearSkeleton s, int scale, Action<int, int, BattlingMatrix, BattlingMatrix> each)
    {
        BattlingMath.Compose(view, s.Matrix(0, 0x0c), out var vr);
        var lightRoot = new BattlingMatrix(); BattlingMath.MulMatrix0(light, s.Matrix(0, 0x2c), ref lightRoot);
        for (int r = 1; r < s.Count; r++)
        {
            int block = s.U16(r, 8);
            if (block == 0xffff || s.U8(r, 7) == 0) continue;
            var local = s.Matrix(r, 0x2c);
            var l = new BattlingMatrix(); BattlingMath.MulMatrix0(lightRoot, local, ref l);
            BattlingMath.Compose(vr, local, out var m);
            if (s.S16(r, 0x52) > 0)
            {
                m.M02 = 0; m.M10 = 0; m.M12 = 0; m.M20 = 0; m.M00 = (short)scale; m.M22 = (short)scale;
                if (s.S16(r, 0x52) == 1) { m.M01 = vr.M01; m.M11 = vr.M11; m.M21 = vr.M21; }
                else { m.M01 = 0; m.M11 = (short)scale; m.M21 = 0; }
            }
            each(r, block, l, m);
        }
    }
}
