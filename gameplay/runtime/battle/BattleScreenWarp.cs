// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Battling;
using Xeno.Field;

namespace Xeno.Battle;

/// <summary>
/// Module 6's screen warp (c3 54 -> 800b4270 -> 801fc898, on its own 2000h stack 801fc8f4): the frame on screen is copied
/// (StoreImage of (0, 0, 320, 224), every word's bit 15 set) to VRAM (2c0h, 100h), the two 64 x 256 Gear texture places it
/// covers (800c3668 +4 / +8) kept aside; the battle's clear colour is put to black; then for a4h frames, in a VSync loop of
/// its own (VSync(2) each), the warp's tick (801fc000) and draw (801fc11c) run on their own order table (ClearOTagR, 1000h
/// entries) before DrawOTag, while the battle frame waits. After it the kept places are loaded back, (0, 0, 320, 448)
/// cleared to black, a black tile drawn and the clear colour restored; the battle frame then goes on.
/// <para>The grid (801fc470 -> 801fc4a8, a 10fa4h-byte block): 20 x 14 cells of 16 x 16 pixels, each two POLY_GT3 (semi-
/// transparent, colour 80h, 15-bit texture page 2c0h + 16 * column, 100h) per buffer: triangle 0 with u/v (u, v), (u + 16,
/// v), (u, v + 16) at the corners of 801fce18 ((-80, -80), (176, -80), (-80, 176)) from (-9b0h + 100h * column, -6b0h + 100h *
/// row); triangle 1 (u + 16, v), (u + 16, v + 16), (u, v + 16) at 801fce30 ((80, -176), (80, 80), (-176, 80)) from (-950h +
/// 100h * column, (16 * row - 65h) &lt;&lt; 4); each corner's phase SquareRoot0(x² + y²) twice (with the module's mode byte
/// 801fce14 set, else three fifths).</para>
/// </summary>
public sealed class BattleScreenWarp
{
    public const int Frames = 0xa4, Columns = 20, Rows = 14;
    /// <summary>801fce14 (module 6 data): 1 in the module file; selects the tick and wave of each mode.</summary>
    public readonly bool Mode;
    /// <summary>+38 brightness, +3c phase, +40 amplitude, +44 frames, +48 speed.</summary>
    public int Brightness, Phase, Amplitude, Count, Speed;
    /// <summary>+4c..+54: the grid's translation; +5c..+60 its angles.</summary>
    public int TX, TY, TZ;
    public short AngleX, AngleY, AngleZ;
    /// <summary>Frames of the loop left (a4h at the start).</summary>
    public int FramesLeft = Frames;
    /// <summary>Frames after the loop (801fcc64..801fcd4c: VSync after the last draw, VSync after its order table is cleared,
    /// VSync after the kept places are loaded back and the screen cleared), 0..3.</summary>
    public int After;
    /// <summary>The two kept Gear texture places (StoreImage 801fc970 / 801fc994), loaded back after the loop.</summary>
    public ushort[][] KeptWords = [];
    /// <summary>The corners (x, y, z) per [triangle, row, column, corner] (cell +54) and their phases (cell +6c).</summary>
    public readonly short[,,,,] Corners = new short[2, Rows, Columns, 3, 3];
    public readonly int[,,,] Phases = new int[2, Rows, Columns, 3];
    private static readonly (short X, short Y)[][] Shapes = [[(-80, -80), (176, -80), (-80, 176)], [(80, -176), (80, 80), (-176, 80)]];

    /// <summary>801fc4a8 with the module's mode byte.</summary>
    public BattleScreenWarp(bool mode)
    {
        Mode = mode; Brightness = 0x80; Count = 0; Amplitude = 0; Speed = 0x40; Phase = 0; TZ = 0x2000;
        for (int triangle = 0; triangle < 2; triangle++)
            for (int row = 0; row < Rows; row++)
                for (int column = 0; column < Columns; column++)
                    for (int corner = 0; corner < 3; corner++)
                    {
                        var (sx, sy) = Shapes[triangle][corner];
                        int x = (short)(sx + (triangle == 0 ? -0x9b0 + 0x100 * column : -0x950 + 0x100 * column));
                        int y = (short)(sy + (triangle == 0 ? -0x6b0 + 0x100 * row : (row * 16 - 0x65) << 4));
                        Corners[triangle, row, column, corner, 0] = (short)x; Corners[triangle, row, column, corner, 1] = (short)y;
                        int root = BattlingMath.SquareRoot0(x * x + y * y);
                        Phases[triangle, row, column, corner] = mode ? root * 2 : (int)(((long)(root * 3) * 0x66666667L) >> 33) - ((root * 3) >> 31);
                    }
    }

    /// <summary>801fc000: one frame of the wave. Mode set: speed +1, frames +1, phase += 80h + speed / 4, amplitude += 40h,
    /// z -= 1eh, and from frame 65h the brightness falls by 4. Mode clear: speed += 10, amplitude += 600h, angle z += 10,
    /// frames +1, z -= speed, and from frame 19h the brightness falls by 14h.</summary>
    public void Tick()
    {
        if (Mode)
        {
            Speed++; Count++; Phase += 0x80 + (Speed >> 2); Amplitude += 0x40; TZ -= 0x1e;
            if (Count >= 0x65) Brightness -= 4;
        }
        else
        {
            Speed += 10; Amplitude += 0x600; AngleZ += 10; Count++; TZ -= Speed;
            if (Count >= 0x19) Brightness -= 0x14;
        }
        FramesLeft--;
    }

    /// <summary>One POLY_GT3 of the draw: its triangle, row and column, the corners as projected (8004a67c with the
    /// warp's matrix), their colours, u/v and the texture page's x; <see cref="Depth"/> its order-table entry (otz &gt;&gt; 6).</summary>
    public readonly record struct Triangle(int Index, int Row, int Column, (int X, int Y, int Z)[] Vectors, int[] Colours, (int U, int V)[] Uv, int PageX);

    /// <summary>801fc11c: the matrix (RotMatrix of the angles +5c, translation +4c; 8003f738, 80049d9c) and, per triangle in
    /// order (triangle, row, column), each corner's z = rsin(phase + corner phase) (mode set; rcos(corner phase) without it)
    /// times the amplitude, &gt;&gt; 14 (a negative product rounded up by fffh first), and its colour (all three channels) the
    /// brightness plus that product &gt;&gt; 19, clamped to 0..ffh. The draw projects them with H 200h and offset (a0h, 70h)
    /// (8004a14c, 8004a12c) and drops a triangle whose flag has bit 15 set.</summary>
    public (GteMatrix Matrix, List<Triangle> Triangles) Draw()
    {
        var matrix = PsxGte.RotMatrix(AngleX, AngleY, AngleZ) with { TX = TX, TY = TY, TZ = TZ };
        var triangles = new List<Triangle>(2 * Rows * Columns);
        for (int triangle = 0; triangle < 2; triangle++)
            for (int row = 0; row < Rows; row++)
                for (int column = 0; column < Columns; column++)
                {
                    var vectors = new (int, int, int)[3]; var colours = new int[3];
                    for (int corner = 0; corner < 3; corner++)
                    {
                        int wave = Mode ? BattlingMath.Sin(Phase + Phases[triangle, row, column, corner]) : BattlingMath.Cos(Phases[triangle, row, column, corner]);
                        int product = wave * Amplitude; if (product < 0) product += 0xfff;
                        Corners[triangle, row, column, corner, 2] = (short)(product >> 14);
                        colours[corner] = Math.Clamp((product >> 19) + Brightness, 0, 0xff);
                        vectors[corner] = (Corners[triangle, row, column, corner, 0], Corners[triangle, row, column, corner, 1], Corners[triangle, row, column, corner, 2]);
                    }
                    int u = (column * 16) & 0x3f, v = row * 16;
                    (int, int)[] uv = triangle == 0 ? [(u, v), (u + 16, v), (u, v + 16)] : [(u + 16, v), (u + 16, v + 16), (u, v + 16)];
                    triangles.Add(new(triangle, row, column, vectors, colours, uv, 0x2c0 + column * 16));
                }
        return (matrix, triangles);
    }

    /// <summary>The screen copy's place in VRAM (801fca10) and the two places kept aside (800c3668 +4 / +8, 64 x 256).</summary>
    public const int CopyX = 0x2c0, CopyY = 0x100;
    public static readonly (int X, int Y)[] Kept = [(0x2c0, 0x100), (0x300, 0x100)];
}
