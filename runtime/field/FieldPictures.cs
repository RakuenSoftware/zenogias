using System;
using System.Collections.Generic;

namespace Xeno.Field;

/// <summary>One texture strip animation of da (800921e8 -> 80027d64): a 0x18-byte record at 800afeac + 4*n, its
/// per-strip velocity bytes (800aff2c + 4*n) and its strip count (800affac + 2*n).</summary>
public sealed class TextureStrip
{
    /// <summary>Record +0 / +2 / +4 / +6: the source rectangle in VRAM words; +8: rows per strip (height / strips);
    /// +0xa: strips; +0xc / +0xe: where the scrolled rows go.</summary>
    public short X, Y, Width, Height, Rows, Strips, TargetX, TargetY;
    /// <summary>Record +0x10: one signed velocity byte per strip (fe 40 writes them); +0x14: one 16-bit accumulator per strip.</summary>
    public byte[] Velocities = [];
    public short[] Accumulators = [];
}

/// <summary>
/// The field's picture words: what the VRAM, palette, strip, screen-picture and background opcodes write and the frame
/// loop reads, in retail units. Owned by the running field (<c>XenoFieldState</c>); the VRAM itself is the host's one
/// word store (<see cref="IFieldHost.MoveImage"/> and the other VRAM calls).
/// </summary>
public sealed class FieldPictures
{
    // ---- fe dd palette rows (800871b0) and the frame upload (800757f8) ----------------------------------------------

    /// <summary>800afc58: the captured rectangle (0, first row, 256, rows).</summary>
    public short PaletteX, PaletteY, PaletteWidth, PaletteHeight;
    /// <summary>800c3a48: the captured words (StoreImage); 800af87c: the scaled words the frame uploads.</summary>
    public ushort[]? Capture, Scaled;
    /// <summary>800adbb4: the frame loop uploads <see cref="Scaled"/> over the captured rectangle (800757f8) and clears it.</summary>
    public bool PaletteUpload;

    // ---- da / fe 40 texture strips (800921e8, 80092148) and their frame step (800920d8) -------------------------------

    /// <summary>800afea8: the strip animations, at most 0x20 (da ignores more).</summary>
    public readonly List<TextureStrip> Strips = new();
    /// <summary>800adb8c: set while 800a2488 runs the field's scripts again (da then sets nothing up). That rerun is not
    /// modelled yet, so the word stays clear.</summary>
    public bool ScriptRerun;

    // ---- display environments (80071fb0 field init, fe df 80086e1c) ------------------------------------------------

    /// <summary>The clip rectangles (x, y, width, height) of the two draw environments 800b249c / 800ba590 (SetDefDrawEnv
    /// 80043928). The field starts with 320x224 at (0,0) and (0,256) (80071fb0); fe df mode 0 makes them 640 wide.</summary>
    public readonly short[] DrawAreas = [0, 0, 320, 224, 0, 256, 320, 224];
    /// <summary>The display rectangles of the two display environments 800b2554 / 800ba648 (SetDefDispEnv 800439e0).</summary>
    public readonly short[] Displays = [0, 256, 320, 224, 0, 0, 320, 224];
    /// <summary>Their screen ranges (+8): 80086d8c sets (0, 10, 256, 216) on both.</summary>
    public readonly short[] Screens = [0, 0, 0, 0, 0, 0, 0, 0];
    /// <summary>800adb54 (fe df modes 1 / 2): while set, the frame draws the five 128x224 8-bit sprites prepared by
    /// 800abd18 (pages (640 + 64i, 0), CLUT (0, 0xe8), screen x = 128i) over the field (800abec8 from the frame 80075660).</summary>
    public bool WideColumns;
    /// <summary>The width of the displayed frame in pixels (display environment 0's width).</summary>
    public int DisplayWidth => Displays[2];

    // ---- fe 77 texture file (8008a2e8) -----------------------------------------------------------------------------

    /// <summary>800b1f74: the directory-4 file the phase-0 instruction read (80028470(4) / 800295d8), freed by phase 2.</summary>
    public byte[]? TextureFile;

    // ---- full-screen picture (fe 9b / fe 9c / fe 9d, 800a5924) and the particle page (fe a3, 800a915c / 800a91f0) ----

    /// <summary>800adb38: the screen picture mode (1 frame dissolve, 2 fade out, 3 fade in); 800a5924 serves and clears it.</summary>
    public int ScreenMode;
    /// <summary>800adb3c: the screen picture's duration in frames.</summary>
    public int ScreenTicks;
    /// <summary>800adb34: the particle page under the picture's last column is saved; 800afc70: its words.</summary>
    public bool ParticlePageSaved;
    public ushort[]? ParticlePage;

    // ---- fe 80 / fe 81 / fe 82 background (800b0080..800b00b2) ------------------------------------------------------

    /// <summary>800b0080..800b008e (fe 80): panorama x, y, width (0 stored as 1), height, +8 cleared, palette row,
    /// depth, turns.</summary>
    public ushort PanoramaX, PanoramaY, PanoramaWidth, PanoramaHeight, Panorama88, PanoramaPalette, PanoramaDepth, PanoramaTurns;
    /// <summary>800b0090 / 800b0098 / 800b0094 (fe 81).</summary>
    public int Anchor90, Anchor98, Anchor94;
    /// <summary>800b00a0..800b00aa (fe 82): top, middle and bottom colour bytes (each red, green, blue, pad).</summary>
    public readonly byte[] Gradient = new byte[12];
    /// <summary>800b00ac / 800b00ae / 800b00b0 (fe 82); 800b00b2 set to 1.</summary>
    public ushort GradientAc, GradientAe, GradientB0, GradientSet;

    /// <summary>The particle page rectangle 800a915c saves (960, 256, 64, 256).</summary>
    public const int ParticleX = 960, ParticleY = 256, ParticleWidth = 64, ParticleHeight = 256;

    /// <summary>800a915c: once, StoreImage of the particle page under the picture's last column.</summary>
    public void SaveParticlePage(IFieldHost host)
    {
        if (ParticlePageSaved) return;
        ParticlePageSaved = true;
        ParticlePage = host.StoreImage(ParticleX, ParticleY, ParticleWidth, ParticleHeight);
    }

    /// <summary>800a91f0: the saved particle page uploaded again and freed.</summary>
    public void RestoreParticlePage(IFieldHost host)
    {
        if (!ParticlePageSaved) return;
        ParticlePageSaved = false;
        host.LoadImage(ParticleX, ParticleY, ParticleWidth, ParticleHeight, ParticlePage ?? throw new InvalidOperationException("800adb34 is set without saved particle page words."));
        ParticlePage = null;
    }

    /// <summary>
    /// 80026f44(0x100, weight, scaled row, captured row): each word's 5-bit channels times weight/32 through GTE GPF
    /// (IR0 = min(weight, 0x20) &lt;&lt; 7, sf = 1, IR saturated to s16), masked back into place; a non-zero word that
    /// comes out zero becomes 1; bit 15 kept.
    /// </summary>
    public static ushort Scale(ushort word, int weight)
    {
        int ir0 = (weight < 0x20 ? weight : 0x20) << 7;
        static int Gpf(int channel, int ir0) => Math.Clamp((int)(((long)channel * (short)ir0) >> 12), -0x8000, 0x7fff);
        int red = Gpf(word & 0x1f, ir0) & 0x1f, green = Gpf(word & 0x3e0, ir0) & 0x3e0, blue = Gpf(word & 0x7c00, ir0) & 0x7c00;
        int colour = red | green | blue;
        if (word != 0 && colour == 0) colour = 1;
        return (ushort)((word & 0x8000) | colour);
    }

    /// <summary>
    /// The picture part of the field frame's draw (800757f0 -> 800920d8, then 800757f8): every strip animation steps
    /// (80027eac), then a pending palette upload is written over the captured rectangle.
    /// </summary>
    public void Frame(IFieldHost host)
    {
        foreach (var strip in Strips) Step(strip, host);
        if (PaletteUpload)
        {
            host.LoadImage(PaletteX, PaletteY, PaletteWidth, PaletteHeight, Scaled ?? throw new InvalidOperationException("800adbb4 is set without scaled palette words."));
            PaletteUpload = false;
            if (Capture == null) Scaled = null;                                                                 // freed by fe dd mode 2
        }
    }

    /// <summary>
    /// 80027eac: each strip adds its signed velocity to its accumulator; the row block (x, y + i*rows, width, rows) is
    /// turned by (accumulator &gt;&gt; 4) mod width words: MoveImage of its first s words to the target's end and of the
    /// rest to the target's start (each skipped by MoveImage when its width is 0).
    /// </summary>
    public static void Step(TextureStrip strip, IFieldHost host)
    {
        int width = (ushort)strip.Width;
        if (width == 0) throw new InvalidOperationException("Texture strip of width 0: 80027eac divides by it (break 7).");
        int sourceY = (ushort)strip.Y, targetY = (ushort)strip.TargetY;
        for (int index = 0; index < strip.Strips; index++)
        {
            strip.Accumulators[index] = (short)(strip.Accumulators[index] + (sbyte)strip.Velocities[index]);
            int shift = (ushort)(strip.Accumulators[index] >> 4) % width;
            host.MoveImage(strip.X, (short)sourceY, (short)shift, strip.Rows, (ushort)(strip.TargetX + width - shift), (ushort)targetY);
            host.MoveImage((short)(strip.X + shift), (short)sourceY, (short)(width - shift), strip.Rows, (ushort)strip.TargetX, (ushort)targetY);
            sourceY = (ushort)(sourceY + strip.Rows); targetY += strip.Rows;
        }
    }
}
