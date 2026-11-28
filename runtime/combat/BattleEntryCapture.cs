// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Battling;
using Xeno.Disc;

namespace Xeno.Combat;

/// <summary>
/// The standard battle entry's piece buffer at the battle's start (Encounter and Scripted entries): 800b73ec takes a
/// mode-1 block of 10f7ch bytes and 800b7424 lays out its 560 pieces (2 sets x 14 rows x 20 columns of 7ch bytes from
/// +3ch), drawing seven rand() (8003fa38) per piece. The block comes from the top of the free heap that the screen
/// capture 800b78a4 (30000h bytes: StoreImage(0, 0, 320, 224), every halfword of the first 14000h ORed with 8000h,
/// LoadImage to 2c0,100, freed) left, so it starts 1f084h into that capture whatever the absolute addresses. The battle
/// loader's bank unpack buffers (80032e88, mode 1) are taken right under it (801e54e0..801e5640), so a 690h / 1f40h copy
/// of a shorter bank reads on into the 8-byte heap header and then this block (retail sandbox:
/// hitcue388-work/sbx/probe_loader_banks.py on 247.15 and 268.14). The routine itself is <see cref="BattleEntryTransition"/>'s
/// standard mode, which steps these pieces from here; the loader reads them as initialized (frame 0).
/// <para>The bytes 800b7424 leaves unwritten are the captured field screen. A PS1 holds the field picture there; this
/// model holds the deterministic stand-in the sandbox shows, black with the mask bit (8000h per halfword), so the same
/// state results headless and rendered and no presentation data reaches the battle logic.</para>
/// </summary>
public sealed class BattleEntryCapture
{
    public const int BufferSize = 0x10f7c, FirstPiece = 0x3c, PieceSize = 0x7c, Columns = 20, Rows = 14, Sets = 2, Pieces = Sets * Rows * Columns;
    /// <summary>The block's start in the freed capture (30000h - 10f7ch, both taken from the same top).</summary>
    public const int CaptureOffset = 0x30000 - BufferSize;
    /// <summary>The captured picture's bytes (320 x 224 halfwords); the stand-in models these alone.</summary>
    public const int CapturedBytes = 320 * 224 * 2;
    /// <summary>800c35c4: the launch vector ApplyMatrixLV turns (x, y from the overlay's data; z = the piece's speed).</summary>
    public const uint LaunchVector = 0x800c35c4;

    /// <summary>One piece as 800b7424 writes it (the angles +0..+4 are written 0).</summary>
    public readonly record struct Piece(short SpinX, short SpinY, short SpinZ, int X, int Y, int Z, int Delay, int VelocityX, int VelocityY, int VelocityZ, int Gravity);

    private readonly Piece[] _pieces;
    private BattleEntryCapture(Piece[] pieces) { _pieces = pieces; }
    public Piece this[int index] => _pieces[index];

    /// <summary>The routine 800b7424 over the campaign's one generator, in its draw order.</summary>
    public static BattleEntryCapture Initialize(Func<int> random, BattlingArctangent arctangent, int launchX, int launchY)
    {
        var pieces = new Piece[Pieces];
        // 800b7458..800b7460: SquareRoot0(9500h) << 10, the reach the tilt divides by.
        int reach = BattlingMath.SquareRoot0(0x9500) << 10;
        int index = 0;
        for (int set = 0; set < Sets; set++)
            for (int row = 0; row < Rows; row++)
                for (int column = 0; column < Columns; column++, index++)
                {
                    // 800b74f0 / 800b7510: x = (column * 16 - 9bh / 95h) << 5; y = row * 200h - d60h / - ca0h; z = 4000h.
                    int x = (column * 16 - (set == 0 ? 0x9b : 0x95)) << 5, y = row * 0x200 + (set == 0 ? -0xd60 : -0xca0), z = 0x4000;
                    // 800b7528..800b7590: the launch speed 800c35cc = (-500 - rand % 1000) << 16.
                    int speed = (-500 - random() % 1000) << 16;
                    // 800b758c..800b75f0: Square0 (8004a414) of x and y, SquareRoot0 of their sum; the delay = root >> 10.
                    int distance = BattlingMath.SquareRoot0(unchecked((short)x * (short)x + (short)y * (short)y));
                    int delay = distance >> 10;
                    // 800b75ec..800b7630: heading = ratan2(y, x) + 600h + rand % 1024.
                    int heading = arctangent.Atan2(y, x) + 0x600 + random() % 1024;
                    // 800b7614..800b7650: tilt = (distance << 11) / reach - 20h + rand % 64.
                    int tilt = (distance << 11) / reach - 0x20 + random() % 64;
                    // 800b7654..800b7680: RotMatrix (0, tilt, heading) (8004abbc), ApplyMatrixLV (8004947c) to 800c35c4.
                    var matrix = new BattlingMatrix(); BattlingMath.RotMatrixZyx(0, (short)tilt, (short)heading, ref matrix);
                    BattlingMath.Apply(matrix, new BattlingVector(launchX, launchY, speed), out var velocity);
                    // 800b7684..800b76ec: gravity 70800h - (rand % 1600 << 8); the spins (800b76f0..800b7718).
                    int gravity = 0x70800 - (random() % 1600 << 8);
                    short spinX = (short)((random() & 0xff) - 0x7f), spinY = (short)((random() & 0xff) - 0x7f), spinZ = (short)((random() & 0x1ff) - 0xff);
                    pieces[index] = new(spinX, spinY, spinZ, x, y, z, delay, velocity.X, velocity.Y, velocity.Z, gravity);
                }
        return new(pieces);
    }

    /// <summary>The routine with the disc's tables: the ratan2 octant (executable 80057030) and the launch vector's x, y
    /// (overlay data 800c35c4 / 800c35c8).</summary>
    public static BattleEntryCapture Initialize(XenoDisc disc, Func<int> random)
    {
        var overlay = new BattleOverlayTables(disc);
        return Initialize(random, BattlingArctangent.FromExecutable(disc.Executable()), (int)overlay.Word(LaunchVector), (int)overlay.Word(LaunchVector + 4));
    }

    /// <summary>The battle start's entry step on the logic side (800b8098's standard routine sets its pieces up before the
    /// loader, 800b73ec): the campaign's <see cref="XenoWorld.EntryCapture"/> for an Encounter or Scripted entry, drawing
    /// its rand(); the other entries draw none and leave none. The same with or without a frame to draw.</summary>
    public static void Begin(XenoWorld world, XenoDisc disc, BattleEntryMode mode) =>
        world.EntryCapture = mode is BattleEntryMode.Encounter or BattleEntryMode.Scripted ? Initialize(disc, world.NextRandom) : null;

    /// <summary>The byte at <paramref name="offset"/> of the block as the loader finds it, or null where neither the routine
    /// nor the capture stand-in decides it (the block's self pointers +4 / +20h, an absolute heap address; past the
    /// captured picture).</summary>
    public byte? Byte(int offset)
    {
        if ((uint)offset >= BufferSize) return null;
        if (offset < FirstPiece)
        {
            // 800b7404..800b7454: +4 and +20h = the block's own address, +38h = 0.
            if (offset is >= 4 and < 8 or >= 0x20 and < 0x24) return null;
            if (offset is >= 0x38 and < 0x3c) return 0;
            return Captured(offset);
        }
        int piece = (offset - FirstPiece) / PieceSize, at = (offset - FirstPiece) % PieceSize;
        var p = _pieces[piece];
        int column = piece % Columns, row = piece / Columns % Rows, set = piece / (Columns * Rows);
        switch (at)
        {
            case < 6: return 0;                                                       // 800b74d4..800b74dc: angles 0
            case >= 8 and < 0xe: return Half(at - 8, p.SpinX, p.SpinY, p.SpinZ);
            case >= 0x10 and < 0x1c: return Word(at - 0x10, p.X, p.Y, p.Z);
            case >= 0x24 and < 0x64: return Primitive((at - 0x24) % 0x20, column, row, set) ?? Captured(offset);
            case >= 0x64 and < 0x68: return Word(at - 0x64, p.Delay, 0, 0);
            case >= 0x68 and < 0x74: return Word(at - 0x68, p.VelocityX, p.VelocityY, p.VelocityZ);
            case >= 0x78: return Word(at - 0x78, p.Gravity, 0, 0);
            default: return Captured(offset);
        }
    }

    /// <summary>The written bytes of the piece's two POLY_FT3 (800b771c..800b77c8): SetPolyFT3 (80043c60: length 7, code
    /// 24h), SetSemiTrans off (80043c24, code &amp;= fdh twice), colour ff ff ff, the texture page GetTPage(2, 1, 2c0h +
    /// column * 16, 100h) (80043a1c) and the corners' u, v; null where the routine leaves the capture's bytes.</summary>
    private static byte? Primitive(int at, int column, int row, int set)
    {
        int u = column * 16 & 0x3f, right = u + 0x10, top = row * 16 & 0xff, bottom = row * 16 + 0x10 & 0xff;
        int page = 2 << 7 | 1 << 5 | (0x100 & 0x100) >> 4 | (0x2c0 + column * 16 & 0x3ff) >> 6 | (0x100 & 0x200) << 2;
        return at switch
        {
            3 => 7,
            4 or 5 or 6 => 0xff,
            7 => 0x24,
            0xc => (byte)(set == 0 ? u : right),
            0xd => (byte)top,
            0x14 => (byte)right,
            0x15 => (byte)(set == 0 ? top : bottom),
            0x16 => (byte)page,
            0x17 => (byte)(page >> 8),
            0x1c => (byte)u,
            0x1d => (byte)bottom,
            _ => null,
        };
    }

    private static byte Half(int at, short a, short b, short c) { int value = (at >> 1) switch { 0 => a, 1 => b, _ => c }; return (byte)(value >> (at & 1) * 8); }
    private static byte Word(int at, int a, int b, int c) { int value = (at >> 2) switch { 0 => a, 1 => b, _ => c }; return (byte)(value >> (at & 3) * 8); }

    /// <summary>The capture stand-in: black with the mask bit (8000h), the low byte 0 and the high byte 80h; null past the
    /// captured picture (the rest of the 30000h block is earlier heap contents).</summary>
    private static byte? Captured(int offset)
    {
        int at = CaptureOffset + offset;
        return at < CapturedBytes ? (byte)((at & 1) != 0 ? 0x80 : 0) : null;
    }
}
