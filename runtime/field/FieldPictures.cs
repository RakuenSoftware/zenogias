// SPDX-License-Identifier: AGPL-3.0-only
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

    // ---- fe d4 screen sprites (80086fd0: 800aac08 build, 800aae4c draw, 800aadc8 colour, 800aabd8 free) ----------------

    /// <summary>One SPRT of the block 800afc68 (0x840 bytes): +0x318 + 0x28 * n holds two 0x14-byte SPRTs, one per draw
    /// buffer, each after its DR_MODE (+0x18 * n, texture page (960, 256) 4-bit). Retail draws the record of the frame's draw
    /// buffer, whose x / y the draw call writes; colour, texels and size are written to both.</summary>
    public sealed class ScreenSprite
    {
        /// <summary>SPRT +8 / +0xa: the screen position.</summary>
        public short X, Y;
        /// <summary>SPRT +4..+6: the colour (0x80 the texel as it is).</summary>
        public byte Red, Green, Blue;
        /// <summary>SPRT +0xc / +0xd: the texel corner in the page; +0xe the CLUT word; +0x10 / +0x12 the size.</summary>
        public byte U, V;
        public ushort Clut;
        public short Width, Height;
    }
    public const int ScreenSpriteCount = 33;
    /// <summary>The page (VRAM words 960, 256; 4-bit texels) of the DR_MODEs 800aac80 / 800aacb4 and the CLUT 80043a58(0x100, 0xf7).</summary>
    public const int ScreenSpritePageX = 960, ScreenSpritePageY = 256;
    public const ushort ScreenSpriteClut = 0xf7 << 6 | 0x100 >> 4;
    /// <summary>800afc68: the block, null until mode 0. Mode 2 frees it and leaves the pointer (<see cref="ScreenSpritesFreed"/>).</summary>
    public ScreenSprite[]? ScreenSprites;
    /// <summary>The block was freed (800aabd8 -> 800320e8) and not built again; nothing of it is drawn.</summary>
    public bool ScreenSpritesFreed;
    /// <summary>The sprites mode 1 linked into this frame's ordering table (slot 0x2035 of 800c426c), in call order. Each
    /// link puts the sprite at the head of the slot, so retail draws the list last to first.</summary>
    public readonly List<int> ScreenSpritesDrawn = new();

    /// <summary>800aac08: 33 sprites at (160, 112) in neutral colour; sprite 0 is 16x16 texels at (0xe0, 0x70), the others
    /// 8x8 at (0xe0, 0x60).</summary>
    public void BuildScreenSprites()
    {
        var sprites = new ScreenSprite[ScreenSpriteCount];
        for (int index = 0; index < sprites.Length; index++)
        {
            short size = (short)(index == 0 ? 0x10 : 8);
            sprites[index] = new ScreenSprite { X = 0xa0, Y = 0x70, Red = 0x80, Green = 0x80, Blue = 0x80, U = 0xe0, V = (byte)(index == 0 ? 0x70 : 0x60), Clut = ScreenSpriteClut, Width = size, Height = size };
        }
        ScreenSprites = sprites; ScreenSpritesFreed = false;
    }

    /// <summary>The frame's ordering tables are cleared at the buffer swap (80073f50): no sprite is linked yet.</summary>
    public void BeginFrame() => ScreenSpritesDrawn.Clear();

    // ---- fe b1 observer screen (80087fd4 -> 800a8ba4; frame 800a84c0) ------------------------------------------------

    /// <summary>800af278 set: the observer tiles (null while 800af278 is clear).</summary>
    public FieldObserverHud? Observer;
    /// <summary>800aeb60: the observer frames drawn. Overlay data (0 in the field overlay's file); no setup resets it.</summary>
    public int ObserverCounter;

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
    /// The picture part of the field frame's draw: the observer tiles' frame (80075648 -> 800a84c0), every strip animation
    /// steps (800757f0 -> 800920d8 -> 80027eac), then a pending palette upload is written over the captured rectangle (800757f8).
    /// </summary>
    public void Frame(IFieldHost host)
    {
        Observer?.Frame(ref ObserverCounter, host.Camera.DrawnViewHeading, host.Camera.EyeDrawn, host.Camera.TargetDrawn, host.Ratan2);   // 80075648 -> 800a84c0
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
