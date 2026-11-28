// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Field;

/// <summary>
/// Picture opcodes: VRAM copies and fills, texture file uploads, palette rows, texture strips, the full-screen picture
/// and particle page, and the background words. Each writes <see cref="IFieldHost.Pictures"/> or makes the host's VRAM
/// calls (the one word store) as the retail handler in its comment does. In the fe table the retail handler sees the PC
/// on the second byte, so its operand offsets and advances are one less than here.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterPictures()
    {
        Register(0xe1, static vm => vm.CopyImage());                                                               // 80091bbc
        Register(0x177, static vm => vm.TextureFile());                                                            // 8008a2e8
        Register(0x1dd, static vm => vm.PaletteRows());                                                            // 800871b0
        Register(0x1df, static vm => vm.WideDisplay());                                                            // 80086e1c
        Register(0xda, static vm => vm.StartStrips());                                                             // 800921e8
        Register(0x140, static vm =>                                                                               // 80092148
        {
            int bank = vm.ImmediateOrVariable(2), index = vm.ImmediateOrVariable(4), velocity = vm.U16(6) & 0xff;
            var strips = vm.Host.Pictures.Strips;
            if ((uint)bank >= (uint)strips.Count) throw vm.Error($"fe 40 names strip animation {bank} of {strips.Count} (retail reads a stale 800affac entry)");
            if (index < 0) throw vm.Error($"fe 40 writes velocity {index} of strip animation {bank} (retail writes before its buffer)");
            if (index < strips[bank].Strips) strips[bank].Velocities[index] = (byte)velocity;
            vm.Advance(8);
        });
        Register(0x11b, static vm => { vm.Host.ShiftModelTexture(vm.Actor, (short)vm.S16(2), (short)vm.S16(4)); vm.Advance(6); }); // 8008b5d4
        Register(0x1d4, static vm => vm.ScreenSprites());                                                          // 80086fd0
        Register(0x1b1, static vm => vm.ObserverScreen());                                                         // 80087fd4                                                          // 80086fd0
        Register(0x19b, static vm => vm.ScreenPicture(1));                                                         // 8008ef5c
        Register(0x19c, static vm => vm.ScreenPicture(2));                                                         // 8008efa0
        Register(0x19d, static vm => vm.ScreenPicture(3));                                                         // 8008f070
        Register(0x1a3, static vm =>                                                                               // 800881e8
        {
            if (vm.U8(2) == 0) vm.Host.Pictures.SaveParticlePage(vm.Host); else vm.Host.Pictures.RestoreParticlePage(vm.Host);
            vm.Advance(3);
        });
        Register(0x180, static vm =>                                                                               // 80089fd0
        {
            var p = vm.Host.Pictures;
            p.PanoramaX = (ushort)vm.U16(2); p.PanoramaY = (ushort)vm.U16(4);
            p.PanoramaWidth = (ushort)vm.U16(6); if (p.PanoramaWidth == 0) p.PanoramaWidth = 1;
            p.PanoramaHeight = (ushort)vm.U16(8); p.Panorama88 = 0;
            p.PanoramaPalette = (ushort)vm.U16(10); p.PanoramaDepth = (ushort)vm.U16(12); p.PanoramaTurns = (ushort)vm.U16(14);
            vm.Host.BackgroundPictureChanged(FieldBackgroundChange.Panorama);
            vm.Advance(16);
        });
        Register(0x181, static vm =>                                                                               // 8008a08c
        {
            var p = vm.Host.Pictures; int flags = vm.U8(8);
            p.Anchor90 = vm.Operand(2, flags, 0x80); p.Anchor98 = vm.Operand(4, flags, 0x40); p.Anchor94 = vm.Operand(6, flags, 0x20);
            vm.Host.BackgroundPictureChanged(FieldBackgroundChange.Anchor);
            vm.Advance(9);
        });
        Register(0x182, static vm =>                                                                               // 8008a148
        {
            var p = vm.Host.Pictures;
            for (int band = 0; band < 3; band++)
                for (int channel = 0; channel < 3; channel++) p.Gradient[band * 4 + channel] = (byte)vm.ImmediateOrVariable(2 + (band * 3 + channel) * 2);
            p.GradientAc = (ushort)vm.ImmediateOrVariable(20); p.GradientAe = (ushort)vm.ImmediateOrVariable(22); p.GradientB0 = (ushort)vm.ImmediateOrVariable(24);
            p.GradientSet = 1;
            vm.Host.BackgroundPictureChanged(FieldBackgroundChange.Gradient);
            vm.Advance(26);
        });
    }

    /// <summary>
    /// e1 (80091bbc, 14 bytes): six operands, literal when bits 0x80..0x04 of byte +13 are set (8009cf78..8009d0cc). A
    /// source other than (0, 0) is MoveImage(sx, sy, w, h) to (dx, dy); source (0, 0) clears the rectangle given by the
    /// other four to black (ClearImage). Both through 80091adc's ring of 32 rectangles (800af5e8, counter 800af768),
    /// which only keeps the asynchronous GPU's arguments alive.
    /// </summary>
    private void CopyImage()
    {
        int flags = U8(13);
        int sx = Operand(1, flags, 0x80), sy = Operand(3, flags, 0x40);
        int a = Operand(5, flags, 0x20), b = Operand(7, flags, 0x10), c = Operand(9, flags, 0x08), d = Operand(11, flags, 0x04);
        if (sx != 0 || sy != 0) Host.MoveImage((short)sx, (short)sy, (short)a, (short)b, (short)c, (short)d);
        else Host.ClearImage((short)a, (short)b, (short)c, (short)d, 0, 0, 0);
        Advance(14);
    }

    /// <summary>
    /// fe 77 (8008a2e8): while the disc reader is busy (8008a558) the instruction waits. Phase 0 (3 bytes) reads
    /// directory-4 file 0x7fb + N, N being the file operand of the phase-1 instruction that follows (+6, literal by bit
    /// 0x80 of its flags byte +0xe). Phase 1 (12 bytes): file +3, x +5, y +7, CLUT row +9 (flags byte +11, bits
    /// 0x80..0x10); a CLUT operand 0xff keeps the TIM's own CLUT place, any other goes to (0, 0xe8 + C). Pixels at or
    /// past (0x2c0, 0x100) first save the particle page (800a915c); then 80070340 uploads the TIM. Phase 2 (and any
    /// other) frees the file (3 bytes). Every phase ends the frame.
    /// </summary>
    private void TextureFile()
    {
        if (Host.DiscBusy) { Yielded = true; return; }                                                              // 8008a304
        var pictures = Host.Pictures;
        switch (U8(2))
        {
            case 0:
                pictures.TextureFile = Host.ReadFieldFile(0x7fb + Operand(6, U8(14), 0x80));                       // 8008a364..8008a3a8
                Advance(3);
                break;
            case 1:
            {
                int flags = U8(11);
                int clut = Operand(9, flags, 0x10), x = Operand(5, flags, 0x40), y = Operand(7, flags, 0x20);
                int clutY = clut == 0xff ? -1 : clut + 0xe8;
                if (y >= 0x100 && x >= 0x2c0) pictures.SaveParticlePage(Host);                                       // 8008a430..8008a448
                var file = pictures.TextureFile ?? throw Error("fe 77 phase 1 uploads a texture file no phase 0 read (800b1f74 is stale)");
                Host.UploadTim(file, x, y, 0, clutY, 0, 0);                                                          // 8008a46c
                Advance(12);
                break;
            }
            default:
                pictures.TextureFile = null;                                                                         // 8008a494 (800320e8)
                Advance(3);
                break;
        }
        Yielded = true;
    }

    /// <summary>
    /// fe dd (800871b0): the run budget grows by 0x20 for modes 0 and 1. Mode 0 (7 bytes): StoreImage of the palette rows
    /// (0, A, 256, B) into a capture, a second buffer for the scaled rows; ends the frame. Mode 1 (7 bytes): captured row
    /// A scaled by min(B, 32)/32 (80026f44) into the second buffer, uploaded by the frame (800adbb4 -> 800757f8). Mode 2
    /// frees both and mode 3 does nothing (3 bytes, both end the frame); other modes only take the fe dispatcher's step. Retail
    /// allocates the scaled buffer uninitialised, so rows never scaled upload heap garbage; here they start as the
    /// captured rows (the upload leaves them as they were).
    /// </summary>
    private void PaletteRows()
    {
        var p = Host.Pictures;
        switch (U8(2))
        {
            case 0:
            {
                Budget += 0x20;
                int first = ImmediateOrVariable(3), rows = ImmediateOrVariable(5);
                p.PaletteX = 0; p.PaletteY = (short)first; p.PaletteWidth = 0x100; p.PaletteHeight = (short)rows;
                p.Capture = Host.StoreImage(0, (short)first, 0x100, (short)rows);
                p.Scaled = (ushort[])p.Capture.Clone();
                Yielded = true; Advance(7);
                break;
            }
            case 1:
            {
                Budget += 0x20;
                int row = ImmediateOrVariable(3), weight = ImmediateOrVariable(5);
                if (p.Capture is not { } capture || p.Scaled is not { } scaled) throw Error("fe dd mode 1 scales a palette row with no capture (800c3a48 is stale)");
                if (row < 0 || (row + 1) * 0x100 > capture.Length) throw Error($"fe dd mode 1 scales row {row} of a {capture.Length / 0x100}-row capture (retail writes past its buffer)");
                for (int index = 0; index < 0x100; index++) scaled[row * 0x100 + index] = FieldPictures.Scale(capture[row * 0x100 + index], weight);
                p.PaletteUpload = true;
                Advance(7);
                break;
            }
            case 2:
                // 800320e8 frees both; 800adbb4 stays, so a pending upload still writes the freed rows (the heap block is
                // unchanged until it is reused).
                p.Capture = null; if (!p.PaletteUpload) p.Scaled = null;
                Yielded = true; Advance(3);
                break;
            case 3:
                Yielded = true; Advance(3);
                break;
            default:
                Advance(1);                                                                                          // the fe dispatcher's step only
                break;
        }
    }

    /// <summary>
    /// da (800921e8, 17 bytes): unless 800adb8c is set or 0x20 animations run, a new strip animation: source rectangle
    /// x +1, y +3, width +5, height +7, strips +9, target +0xb / +0xd, every strip's velocity the low byte of +0xf; rows
    /// per strip = height / strips (80027d64), accumulators zero.
    /// </summary>
    private void StartStrips()
    {
        var p = Host.Pictures;
        if (!p.ScriptRerun && p.Strips.Count < 0x20)
        {
            int strips = U16(9);
            if ((short)strips == 0) throw Error("da with no strips: 80027d64 divides the height by 0 (break 7)");
            var strip = new TextureStrip
            {
                X = (short)S16(1), Y = (short)S16(3), Width = (short)S16(5), Height = (short)S16(7), Strips = (short)strips, TargetX = (short)S16(11), TargetY = (short)S16(13),
                Velocities = new byte[strips], Accumulators = new short[strips],
            };
            strip.Rows = (short)(strip.Height / (short)strips);
            Array.Fill(strip.Velocities, (byte)U16(15));
            p.Strips.Add(strip);
        }
        Advance(17);
    }

    /// <summary>fe 9b (mode 1), fe 9c (mode 2), fe 9d (mode 3): 800adb3c = the duration operand, 800adb38 = the mode; 4 bytes.</summary>
    /// <summary>
    /// fe df (80086e1c), 4 bytes, one 800acdec operand. Mode 0: ClearImage (0, 0, 0x500, 0x200) in black, DrawSync,
    /// SetDispMask(0) (the frame turns the display on again, 8007555c), both draw environments 640x224 at (0,0) and (0,256)
    /// and both display environments 640x224 at (0,256) and (0,0) (80043928 / 800439e0), screen ranges (0,10,256,216)
    /// (80086d8c). Mode 1 sets and mode 2 clears 800adb54 (the 640-wide picture columns); other modes only advance.
    /// </summary>
    private void WideDisplay()
    {
        var p = Host.Pictures;
        switch (ImmediateOrVariable(2))
        {
            case 0:
                Host.ClearImage(0, 0, 0x500, 0x200, 0, 0, 0);
                short[] draw = [0, 0, 640, 224, 0, 256, 640, 224], display = [0, 256, 640, 224, 0, 0, 640, 224], screen = [0, 10, 256, 216, 0, 10, 256, 216];
                draw.CopyTo(p.DrawAreas, 0); display.CopyTo(p.Displays, 0); screen.CopyTo(p.Screens, 0);
                break;
            case 1: p.WideColumns = true; break;
            case 2: p.WideColumns = false; break;
        }
        Advance(4);
    }

    private void ScreenPicture(int mode)
    {
        var p = Host.Pictures;
        p.ScreenTicks = ImmediateOrVariable(2); p.ScreenMode = mode;
        Advance(4);
    }

    /// <summary>
    /// fe b1 (80087fd4 -> 800a8ba4): 800a8314 reads directory-4 file 0xaa (800295d8, waited for by 80028a60) and uploads
    /// its TIM to (0x380, 0) with the CLUT at (0, 0xe8) (80070340), then the 109 observer tiles are built and 800af278 set;
    /// the frame counter 800aeb60 is left as it is; 2 bytes.
    /// </summary>
    private void ObserverScreen()
    {
        var p = Host.Pictures;
        Host.UploadTim(Host.ReadFieldFile(FieldObserverHud.File), FieldObserverHud.PageX, FieldObserverHud.PageY, FieldObserverHud.ClutX, FieldObserverHud.ClutY, 0, 0);
        p.Observer = FieldObserverHud.Build(Host.OverlayHalf);
        Advance(2);
    }

    /// <summary>
    /// fe d4 mode (80086fd0), mode at +1: 0 builds the sprite block (800aac08), 2 frees it (800aabd8; after DrawSync);
    /// 1 n x y kind (800acdec each, +2..+8) moves sprite n of this frame's buffer and links it (800aae4c): kind 0 draws
    /// it at (x - 4, y - 12), 1 at (x - 4, y - 4), any other at (x, y); 3 n r g b (800aadc8) sets its colour in both
    /// buffers. Modes 0 and 2 are 3 bytes, 1 and 3 11. Retail leaves the PC on any other mode (the actor runs it again
    /// every slice), checks no sprite number, and writes through the null or freed block; the runtime refuses those.
    /// </summary>
    private void ScreenSprites()
    {
        var p = Host.Pictures;
        int mode = U8(2);
        switch (mode)
        {
            case 0: p.BuildScreenSprites(); Advance(3); return;
            case 2: p.ScreenSpritesFreed = true; Advance(3); return;   // 800aabd8: DrawSync, then the free; 800afc68 keeps the pointer
            case 1 or 3:
            {
                int sprite = ImmediateOrVariable(3), a = ImmediateOrVariable(5), b = ImmediateOrVariable(7), c = ImmediateOrVariable(9);
                var sprites = p.ScreenSprites ?? throw Error($"fe d4 mode {mode}: no screen sprite block (800afc68 is null)");
                if (p.ScreenSpritesFreed) throw Error($"fe d4 mode {mode}: the screen sprite block was freed (retail writes the freed heap block)");
                if ((uint)sprite >= FieldPictures.ScreenSpriteCount) throw Error($"fe d4 mode {mode}: sprite {sprite} lies outside the {FieldPictures.ScreenSpriteCount} of the block");
                var record = sprites[sprite];
                if (mode == 3) { record.Red = (byte)a; record.Green = (byte)b; record.Blue = (byte)c; }
                else
                {
                    (int dx, int dy) = c switch { 0 => (-4, -12), 1 => (-4, -4), _ => (0, 0) };
                    record.X = (short)(a + dx); record.Y = (short)(b + dy);
                    p.ScreenSpritesDrawn.Add(sprite);
                }
                Advance(11); return;
            }
            default: throw Error($"fe d4: mode {mode} has no branch (80086fd0 leaves the PC, the instruction runs again)");
        }
    }
}
