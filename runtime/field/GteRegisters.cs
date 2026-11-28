// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Field;

/// <summary>
/// The GTE's register file and the commands the kernel's model routines issue (RTPS, RTPT, NCLIP, AVSZ3, AVSZ4, MVMVA,
/// OP, NCS, NCT, NCCS, NCCT), for code ported instruction by instruction: data registers 0..31 (lwc2 / mtc2 / swc2 /
/// mfc2) and control registers 0..31 (ctc2 / cfc2) with the hardware's read-back rules, saturations and the perspective
/// division (<see cref="FieldProjection.Divide"/>), following psx-spx "Geometry Transformation Engine". FLAG (control 31) is
/// not computed: none of the routines that use this model reads it.
/// <para>A colour command's CODE byte is RGBC's (data 6) top byte. RGBC is whatever the last GTE user loaded, so the model
/// tracks whether RGBC is known (<see cref="RgbcKnown"/>) and, per colour FIFO entry, whether its CODE byte is
/// (<see cref="ColourCodeKnown"/>): a routine that stores a FIFO entry stores an unknown byte when it is not.</para>
/// </summary>
public sealed class GteRegisters
{
    public readonly uint[] Data = new uint[32], Control = new uint[32];
    /// <summary>Whether RGBC (data 6) holds a value the model knows.</summary>
    public bool RgbcKnown;
    /// <summary>Per colour FIFO entry RGB0..RGB2 (data 20..22): whether its CODE byte (bits 24..31) is known.</summary>
    public readonly bool[] ColourCodeKnown = new bool[3];

    public GteRegisters Clone()
    {
        var g = new GteRegisters { RgbcKnown = RgbcKnown };
        Array.Copy(Data, g.Data, 32); Array.Copy(Control, g.Control, 32); Array.Copy(ColourCodeKnown, g.ColourCodeKnown, 3);
        return g;
    }

    private static int S16(uint v) => (short)(ushort)v;

    /// <summary>mfc2 / swc2: data register <paramref name="r"/> as the CPU reads it.</summary>
    public uint ReadData(int r)
    {
        var d = Data;
        switch (r)
        {
            case 1: case 3: case 5: case 8: case 9: case 10: case 11: return (uint)S16(d[r]);
            case 7: case 16: case 17: case 18: case 19: return d[r] & 0xffff;
            case 15: return d[14];
            case 28: case 29:
                static uint C(uint v) => (uint)Math.Clamp(S16(v) >> 7, 0, 31);
                return C(d[9]) | C(d[10]) << 5 | C(d[11]) << 10;
            case 31:
            {
                uint v = d[30]; if ((v & 0x80000000) != 0) v = ~v;
                return (uint)System.Numerics.BitOperations.LeadingZeroCount(v);
            }
            default: return d[r];
        }
    }

    /// <summary>mtc2 / lwc2: data register <paramref name="r"/> written by the CPU.</summary>
    public void WriteData(int r, uint v)
    {
        var d = Data;
        switch (r)
        {
            case 6: d[6] = v; RgbcKnown = true; return;
            case 15: d[12] = d[13]; d[13] = d[14]; d[14] = v; d[15] = v; return;
            case 28: d[9] = (v & 31) << 7; d[10] = (v >> 5 & 31) << 7; d[11] = (v >> 10 & 31) << 7; return;
            case 29: case 31: return;
            default: d[r] = v; return;
        }
    }

    /// <summary>cfc2: control register <paramref name="r"/> (the 16-bit ones sign-extended).</summary>
    public uint ReadControl(int r) => r is 4 or 12 or 20 or 26 or 27 or 29 or 30 ? (uint)S16(Control[r]) : Control[r];
    public void WriteControl(int r, uint v) => Control[r] = v;

    /// <summary>The 3x3 matrix whose first control register is <paramref name="at"/> (0 RT, 8 LLM, 16 LCM).</summary>
    private int M(int at, int row, int column)
    {
        int i = row * 3 + column; uint w = Control[at + i / 2];
        return (i & 1) == 0 ? S16(w) : S16(w >> 16);
    }
    private int V(int n, int axis) => axis switch { 0 => S16(Data[n * 2]), 1 => S16(Data[n * 2] >> 16), _ => S16(Data[n * 2 + 1]) };
    private int Ir(int i) => S16(Data[9 + i]);

    private void SetMacIr(ReadOnlySpan<long> macs, int shift, bool lm)
    {
        int low = lm ? 0 : -0x8000;
        for (int i = 0; i < 3; i++)
        {
            long m = macs[i] >> shift;
            Data[25 + i] = unchecked((uint)m);
            Data[9 + i] = unchecked((uint)(int)Math.Clamp(m, low, 0x7fff));
        }
    }

    private void PushZ(long z) { Data[16] = Data[17]; Data[17] = Data[18]; Data[18] = Data[19]; Data[19] = (uint)Math.Clamp(z, 0, 0xffff); }
    private void PushXy(long x, long y)
    {
        Data[12] = Data[13]; Data[13] = Data[14];
        Data[14] = (uint)(ushort)(short)Math.Clamp(x, -0x400, 0x3ff) | (uint)(ushort)(short)Math.Clamp(y, -0x400, 0x3ff) << 16;
    }

    private void Rtp(int n, bool sf, bool last)
    {
        Span<long> macs = stackalloc long[3];
        for (int i = 0; i < 3; i++) macs[i] = (long)(int)Control[5 + i] * 0x1000 + (long)M(0, i, 0) * V(n, 0) + (long)M(0, i, 1) * V(n, 1) + (long)M(0, i, 2) * V(n, 2);
        SetMacIr(macs, sf ? 12 : 0, false);
        PushZ(macs[2] >> 12);
        int h = (int)(Control[26] & 0xffff);
        long q = FieldProjection.Divide(h, (int)Data[19]);
        long ofx = (int)Control[24], ofy = (int)Control[25];
        PushXy((Ir(0) * q + ofx) >> 16, (Ir(1) * q + ofy) >> 16);
        if (last)
        {
            long mac0 = (int)Control[28] + (long)S16(Control[27]) * q;
            Data[24] = unchecked((uint)mac0);
            Data[8] = (uint)Math.Clamp(mac0 >> 12, 0, 0x1000);
        }
    }

    /// <summary>A GTE command word (cop2 imm25).</summary>
    public void Command(uint word)
    {
        int f = (int)(word & 0x3f); bool sf = (word >> 19 & 1) != 0, lm = (word >> 10 & 1) != 0; int shift = sf ? 12 : 0;
        Span<long> macs = stackalloc long[3];
        switch (f)
        {
            case 0x01: Rtp(0, sf, true); return;
            case 0x30: for (int n = 0; n < 3; n++) Rtp(n, sf, n == 2); return;
            case 0x06:
            {
                long x0 = S16(Data[12]), y0 = S16(Data[12] >> 16), x1 = S16(Data[13]), y1 = S16(Data[13] >> 16), x2 = S16(Data[14]), y2 = S16(Data[14] >> 16);
                Data[24] = unchecked((uint)(x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1));
                return;
            }
            case 0x2d: case 0x2e:
            {
                long sum = f == 0x2d ? (Data[17] & 0xffff) + (Data[18] & 0xffff) + (Data[19] & 0xffff)
                                     : (Data[16] & 0xffff) + (Data[17] & 0xffff) + (Data[18] & 0xffff) + (Data[19] & 0xffff);
                long mac0 = S16(Control[f == 0x2d ? 29 : 30]) * sum;
                Data[24] = unchecked((uint)mac0); Data[7] = (uint)Math.Clamp(mac0 >> 12, 0, 0xffff);
                return;
            }
            case 0x12:
            {
                int mx = (int)(word >> 17 & 3), vx = (int)(word >> 15 & 3), tx = (int)(word >> 13 & 3);
                if (mx == 3 || tx == 2) throw new NotSupportedException($"GTE MVMVA {word:x8}: matrix {mx} / translation {tx} (the hardware's garbage matrix and far-colour bug) are not modelled.");
                int at = mx * 8;
                for (int i = 0; i < 3; i++)
                {
                    long t = tx switch { 0 => (int)Control[5 + i], 1 => (int)Control[13 + i], _ => 0 };
                    long v0 = vx < 3 ? V(vx, 0) : Ir(0), v1 = vx < 3 ? V(vx, 1) : Ir(1), v2 = vx < 3 ? V(vx, 2) : Ir(2);
                    macs[i] = t * 0x1000 + M(at, i, 0) * v0 + M(at, i, 1) * v1 + M(at, i, 2) * v2;
                }
                SetMacIr(macs, shift, lm);
                return;
            }
            case 0x0c:
            {
                long d1 = M(0, 0, 0), d2 = M(0, 1, 1), d3 = M(0, 2, 2), i1 = Ir(0), i2 = Ir(1), i3 = Ir(2);
                macs[0] = i3 * d2 - i2 * d3; macs[1] = i1 * d3 - i3 * d1; macs[2] = i2 * d1 - i1 * d2;
                SetMacIr(macs, shift, lm);
                return;
            }
            case 0x1e: Normal(0, shift, lm, false); return;                                  // NCS
            case 0x20: for (int n = 0; n < 3; n++) Normal(n, shift, lm, false); return;       // NCT
            case 0x1b: Normal(0, shift, lm, true); return;                                   // NCCS
            case 0x3f: for (int n = 0; n < 3; n++) Normal(n, shift, lm, true); return;        // NCCT
            default: throw new NotSupportedException($"GTE command {word:x8} is not modelled.");
        }
    }

    /// <summary>NCS / NCCS on vector <paramref name="n"/>: IR = LLM.V; IR = BK + LCM.IR; NCC multiplies by RGBC
    /// ((R.IR1, G.IR2, B.IR3) &lt;&lt; 4 then the shift); the colour FIFO takes (MAC / 16 saturated to 0..ffh, CODE).</summary>
    private void Normal(int n, int shift, bool lm, bool colour)
    {
        Span<long> macs = stackalloc long[3];
        for (int i = 0; i < 3; i++) macs[i] = (long)M(8, i, 0) * V(n, 0) + (long)M(8, i, 1) * V(n, 1) + (long)M(8, i, 2) * V(n, 2);
        SetMacIr(macs, shift, lm);
        for (int i = 0; i < 3; i++) macs[i] = (long)(int)Control[13 + i] * 0x1000 + (long)M(16, i, 0) * Ir(0) + (long)M(16, i, 1) * Ir(1) + (long)M(16, i, 2) * Ir(2);
        SetMacIr(macs, shift, lm);
        if (colour)
        {
            uint rgb = Data[6];
            for (int i = 0; i < 3; i++) macs[i] = ((long)(rgb >> (8 * i) & 0xff) * Ir(i)) << 4;
            SetMacIr(macs, shift, lm);
        }
        uint r = (uint)Math.Clamp((int)Data[25] >> 4, 0, 0xff), g = (uint)Math.Clamp((int)Data[26] >> 4, 0, 0xff), b = (uint)Math.Clamp((int)Data[27] >> 4, 0, 0xff);
        Data[20] = Data[21]; Data[21] = Data[22]; Data[22] = r | g << 8 | b << 16 | (Data[6] & 0xff000000);
        ColourCodeKnown[0] = ColourCodeKnown[1]; ColourCodeKnown[1] = ColourCodeKnown[2]; ColourCodeKnown[2] = RgbcKnown;
    }
}
