// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Battling;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The battle modules' drawings and the tasks' flat primitives on screen, in the order the kernel draws the tasks, each as screen polygons at its order-table
/// entry (<see cref="AddPolygon"/>). Module 2's wave (draw 801fc020) redraws the first part of the effect task's current frame
/// (the sprite object's built part, object +30: x +0, y +2, u +4, v +5, w +6, h +7) in strips of four lines from the bottom
/// up: strip n covers rows h + s4 .. + 4 of the part (s4 = y + h - 4, then 4 less per strip, while y &lt; s4) at the
/// sprite-local height y + h + s4 .. + 4 (801fc2c0..801fc324): its top corners x + shift and x + w + shift, its bottom
/// corners x + previous and x + w + previous, shift = rsin(phase) * amplitude &gt;&gt; 12 and previous the strip below's (at
/// first rsin(phase) * the unscaled amplitude); per strip the phase grows by the step (kept &lt;&lt; 8, itself growing by +48 /
/// 256) and the amplitude by +40 / 256. The corners are shifted up by the sprite's +40 bits 8..12 and stand in the sprite's
/// camera-facing frame (8001e148, scale +2c), projected by RotTransPers4 (8004a73c); every strip is filed at the sprite's
/// entry (801fc4ac..801fc4c4).
/// </summary>
public partial class DiscBattleView
{
    private readonly Dictionary<(Xeno.Disc.SpriteBank Bank, int Frame), ImageTexture?> _partTextures = new();

    /// <summary>The first part of a frame of a set as a texture, with its local place and size; null when the frame has none.</summary>
    private (ImageTexture Texture, int X, int Y, int Width, int Height)? FirstPart(int slot, Xeno.Disc.SpriteBank bank, int frame)
    {
        var drawing = bank.Frame(frame, bank.SheetPictures ? SheetOf(slot, bank) : null);
        if (drawing.Pieces.Count == 0) return null;
        var piece = drawing.Pieces[0];
        if (piece.Image.Width == 0 || piece.Image.Height == 0) return null;
        if (!_partTextures.TryGetValue((bank, frame), out var texture))
        {
            using var image = Image.CreateFromData(piece.Image.Width, piece.Image.Height, false, Image.Format.Rgba8, piece.Image.Pixels);
            _partTextures[(bank, frame)] = texture = ImageTexture.CreateFromImage(image);
        }
        return texture == null ? null : (texture, piece.X, piece.Y, piece.Image.Width, piece.Image.Height);
    }

    private static int Shift(int phase, int amplitude) { int v = BattlingMath.Sin(phase) * amplitude; if (v < 0) v += 0xfff; return v >> 12; }

    /// <summary>Once per battle frame: every module drawing's polygons, task by task, then the frame's polygons on screen.</summary>
    private readonly List<BattleEffectTask> _drawOrder = new();

    private void PresentModuleDrawings()
    {
        _screenPolygons.Clear(); _partPictures.Clear(); _frameSwatch = null;
        int waves = 0, stretches = 0, trails = 0, fragments = 0, flats = 0; _ribbonQuads = 0;
        var frame = FrameView();
        SpritePacketsDrawn.Clear(); HideEngineSprites();
        // The kernel's draw list (8001c9f8) from its head: the newest object first.
        _drawOrder.Clear(); _drawOrder.AddRange(Playback.Vm.Tasks);
        _drawOrder.Sort(static (a, b) => b.Serial.CompareTo(a.Serial));
        foreach (var task in _drawOrder)
        {
            if (task.Released) continue;
            if (SpriteRoutine(task) is var routine and not 0) { PresentSpritePieces(task, routine, frame); continue; }
            if (task.ModuleDrawing == null && PresentFlat(task, frame)) { flats++; continue; }
            switch (task.ModuleDrawing)
            {
                case BattleWaveDrawing wave: if (PresentWave(wave, frame)) waves++; break;
                case BattleStretchDrawing stretch: if (PresentStretch(stretch, frame)) stretches++; break;
                case BattleTrailDrawing trail: if (PresentTrail(trail, frame)) trails++; break;
                case BattleRibbonDrawing ribbon: PresentRibbon(ribbon, frame); break;
                case BattleShatterDrawing shatter: fragments += PresentShatter(shatter, frame); break;
            }
        }
        ShowScreenPolygons();
        if (stretches > 0 && StretchesDrawing == 0) GD.Print($"XENO_BATTLE_STRETCH stretches={stretches} polygons={_screenPolygons.Count} frame={Engine.GetProcessFrames()}");
        if (trails > 0 && TrailsDrawing == 0) GD.Print($"XENO_BATTLE_TRAIL trails={trails} polygons={_screenPolygons.Count} frame={Engine.GetProcessFrames()}");
        if (_ribbonQuads > 0 && RibbonQuadsDrawing == 0) GD.Print($"XENO_BATTLE_RIBBON quads={_ribbonQuads} frame={Engine.GetProcessFrames()}");
        if (fragments > 0 && ShatterFragmentsDrawing == 0) ReportShatter(fragments);
        PrimitivesDrawn = flats; WavesDrawing = waves; StretchesDrawing = stretches; TrailsDrawing = trails; RibbonQuadsDrawing = _ribbonQuads; ShatterFragmentsDrawing = fragments;
    }

    /// <summary>Module 2's wave of one task; false when nothing is drawn.</summary>
    private bool PresentWave(BattleWaveDrawing wave, in GteMatrix frame)
    {
        var sprite = wave.Sprite;
        if (sprite.Released || sprite.Frame == 0 || sprite.FrameSet is not { } bank) return false;
        int owner = Array.IndexOf(Playback.Sprites, Root(sprite)); if (owner < 0) return false;
        if (FirstPart(owner, bank, sprite.Frame) is not { } part) return false;
        int entry = ModuleEntry(sprite, frame);
        if (!BattleCamera.EntryDrawn(entry)) return false;
        int scaleShift = (int)((sprite.U32(0x40) >> 8) & 0x1f), scale = sprite.S16(0x2c);
        var centre = PsxGte.RotTrans(frame, sprite.S16(2), sprite.S16(6), sprite.S16(0xa));
        var at = CameraSpace with { TX = centre.X, TY = centre.Y, TZ = centre.Z };
        Vector2 Corner(int x, int y) { var p = FieldProjection.RotTransPers(at, ((short)((short)x << scaleShift) * scale >> 12, (short)((short)y << scaleShift) * scale >> 12, 0), BattleCamera.ScreenDistance, Camera.GeomOffsetX, Camera.GeomOffsetY); return new(p.X, p.Y); }
        int Depth(int x, int y) => PsxGte.RotTrans(at, (short)((short)x << scaleShift) * scale >> 12, (short)((short)y << scaleShift) * scale >> 12, 0).Z;
        var (tint, blend) = SpriteLookOf(sprite);
        int phase = wave.Phase, amplitude = wave.Amplitude << 8, step = wave.PhaseStep << 8;
        int previous = Shift(phase, wave.Amplitude);
        for (int s4 = part.Y + part.Height - 4; part.Y < s4; s4 -= 4)
        {
            int shift = Shift(phase, amplitude >> 8);
            int row = part.Height + s4, top = part.Y + part.Height + s4;
            // 801fc498..801fc4b0: a strip whose RotTransPers4 FLAG has bit 15 (its bottom corners' MAC0) is not filed.
            if (row >= 0 && row + 4 <= part.Height && !Camera.QuadDepthCueOverflow(Depth(part.X + previous, top + 4), Depth(part.X + part.Width + previous, top + 4)))
            {
                float v0 = row / (float)part.Height, v1 = (row + 4) / (float)part.Height;
                AddPolygon(entry, part.Texture, [Corner(part.X + shift, top), Corner(part.X + part.Width + shift, top), Corner(part.X + previous, top + 4), Corner(part.X + part.Width + previous, top + 4)],
                    [new(0, v0), new(1, v0), new(0, v1), new(1, v1)], Corners(tint), blend);
            }
            previous = shift;
            phase += step >> 8; step += wave.PhaseStepGrowth; amplitude += wave.AmplitudeStep;
        }
        return true;
    }

    /// <summary>Module 5's trail draw (801fc5c4, <see cref="BattleTrailDrawing"/>): the task's built parts 16 times side by side,
    /// projected through <see cref="BattleTrailDrawing.Matrix"/> (the task's object matrix at the trail's start), each part a
    /// POLY_FT4 with its texture page, CLUT, u/v and colour word, filed at its own entry; false when nothing is drawn.</summary>
    private bool PresentTrail(BattleTrailDrawing trail, in GteMatrix frame)
    {
        var sprite = trail.Task; int count = sprite.PartCount;
        if (sprite.Released || !sprite.PartsBuilt || count == 0) return false;
        var p = sprite.Parts; int shift = (int)((sprite.U32(0x40) >> 8) & 0x1f); short bias = (short)sprite.S16(0x30);
        var m = trail.Matrix(frame);
        foreach (int dx in trail.Offsets(BattleTrailDrawing.Width(p, count)))
            for (int n = 0; n < count; n++)
            {
                if (BattleTrailDrawing.PartCorners(p, n, dx, shift) is not { } v) continue;
                // RotTransPers4: v0, v1, v2, v3 to packet corners 0, 1, 3, 2.
                var z = new int[4]; var screen = new Vector2[4];
                for (int k = 0; k < 4; k++) { z[k] = PsxGte.RotTrans(m, v[k].X, v[k].Y, 0).Z; var s = Screen(m, v[k].X, v[k].Y, 0); screen[k] = new(s.X, s.Y); }
                int entry = BattleCamera.QuadEntry(BattleCamera.QuadOtz(z[0], z[1], z[2], z[3]), bias);
                // 801fc410..801fc42c: FLAG bit 15 or an entry outside 1..fffh files nothing.
                if (Camera.QuadDepthCueOverflow(z[2], z[3]) || !BattleCamera.EntryDrawn(entry)) continue;
                int at = n * Xeno.Disc.SpriteBank.PartSize;
                var picture = PartPicture(p[at + 4], p[at + 5], p[at + 6], p[at + 7], p[at + 0xa] | p[at + 0xb] << 8, p[at + 0xc] | p[at + 0xd] << 8);
                if (picture == null) continue;
                var (tint, blend) = PartLook(p, at);
                AddPolygon(entry, picture, [screen[0], screen[1], screen[3], screen[2]], WholeUv, Corners(tint), blend);
            }
        return true;
    }

    /// <summary>Module 4's stretch draw (801fc508): the sprite's built parts in the camera-facing frame at its place (8001e148:
    /// scaled by +2c), repeated along x (<see cref="BattleStretchDrawing.Copies"/>) at the offset's whole y (+3e), each part a
    /// POLY_FT4 (<see cref="BattleStretchDrawing.PartCorners"/>, axis-aligned in that frame) with its texture page, CLUT,
    /// u/v and colour word, all filed at the sprite's entry (nothing outside entries 1 .. fffh, 801fc674). Not drawn: a
    /// sprite in screen space (+3c bit 24: its own matrix, 80022038); false when nothing is drawn.</summary>
    private bool PresentStretch(BattleStretchDrawing stretch, in GteMatrix frame)
    {
        var sprite = stretch.Task; int count = sprite.PartCount;
        if (sprite.Released || !sprite.PartsBuilt || count == 0) return false;
        if ((sprite.U32(0x3c) & 0x01000000u) != 0) { Report("stretch-screen", $"stretch task={sprite.Name} reason=\"801fc508 draws a screen-space sprite (+3c bit 24) through its own matrix (80022038)\""); return false; }
        int entry = ModuleEntry(sprite, frame);
        if (!BattleCamera.EntryDrawn(entry)) return false;
        int shift = (int)((sprite.U32(0x40) >> 8) & 0x1f), scale = sprite.S16(0x2c);
        var centre = PsxGte.RotTrans(frame, sprite.S16(2), sprite.S16(6), sprite.S16(0xa));
        var at = new GteMatrix((short)scale, 0, 0, 0, (short)scale, 0, 0, 0, (short)scale, centre.X, centre.Y, centre.Z);
        var copies = stretch.Copies(sprite.Parts, count, (x, y) => Screen(at, x, y, 0).X);
        if (copies.Count >= 256) Report("stretch-copies", $"stretch task={sprite.Name} reason=\"801fc508 keeps copying while the projection allows (stopped at 256)\"");
        var p = sprite.Parts; int dy = (short)(stretch.Y >> 16);
        foreach (int dx in copies)
            for (int n = 0; n < count; n++)
            {
                var c = BattleStretchDrawing.PartCorners(p, n, dx, dy, shift);
                int at2 = n * Xeno.Disc.SpriteBank.PartSize;
                var picture = PartPicture(p[at2 + 4], p[at2 + 5], p[at2 + 6], p[at2 + 7], p[at2 + 0xa] | p[at2 + 0xb] << 8, p[at2 + 0xc] | p[at2 + 0xd] << 8);
                if (picture == null) continue;
                var (tint, blend) = PartLook(p, at2);
                AddPolygon(entry, picture, [Point(Screen(at, c[0].X, c[0].Y, 0)), Point(Screen(at, c[1].X, c[1].Y, 0)), Point(Screen(at, c[2].X, c[2].Y, 0)), Point(Screen(at, c[3].X, c[3].Y, 0))], WholeUv, Corners(tint), blend);
            }
        return true;
    }
    /// <summary>Module 4 stretches drawn by the last presentation.</summary>
    public int StretchesDrawing { get; private set; }

    /// <summary>Module 5 trails drawn by the last presentation.</summary>
    public int TrailsDrawing { get; private set; }
    private readonly Dictionary<(int, int, int, int, int, int), ImageTexture?> _partPictures = new();

    /// <summary>A part's texels as the GPU samples them: texture page (x (page &amp; f) * 64, y (page &amp; 10h) * 16, depth bits
    /// 7..8: 4-bit, 8-bit or direct), u .. u + w - 1, v .. v + h - 1 (wrapping in the page), CLUT (x (clut &amp; 3f) * 16, y
    /// clut &gt;&gt; 6); colour word 0 is transparent.</summary>
    private ImageTexture? PartPicture(int u, int v, int w, int h, int page, int clut)
    {
        if (_partPictures.TryGetValue((u, v, w, h, page, clut), out var known)) return known;
        var vram = Pictures.Words; int px = (page & 0xf) * 64, py = (page & 0x10) << 4, depth = (page >> 7) & 3, cx = (clut & 0x3f) * 16, cy = (clut >> 6) & 0x1ff;
        var pixels = new byte[w * h * 4];
        for (int row = 0; row < h; row++)
            for (int column = 0; column < w; column++)
            {
                int tu = (u + column) & 0xff, tv = (py + ((v + row) & 0xff)) & 0x1ff; ushort colour;
                if (depth == 0) colour = vram[(cx + ((vram[(px + tu / 4) & 0x3ff, tv] >> (tu % 4 * 4)) & 0xf)) & 0x3ff, cy];
                else if (depth == 1) colour = vram[(cx + ((vram[(px + tu / 2) & 0x3ff, tv] >> (tu % 2 * 8)) & 0xff)) & 0x3ff, cy];
                else colour = vram[(px + tu) & 0x3ff, tv];
                if (colour != 0) Xeno.Disc.PsxVram.Color(colour, pixels.AsSpan((row * w + column) * 4, 4));
            }
        ImageTexture? texture = null;
        if (w > 0 && h > 0) { using var image = Image.CreateFromData(w, h, false, Image.Format.Rgba8, pixels); texture = ImageTexture.CreateFromImage(image); }
        return _partPictures[(u, v, w, h, page, clut)] = texture;
    }

    /// <summary>A part's colour word +10..+13 and semi-transparency: texel x colour / 128 unless the raw bit (code bit 0);
    /// semi-transparent (code bit 1) at the page's rate (bits 5..6): 0 half, 1 add, 2 subtract, 3 add a quarter.</summary>
    private static (Color Tint, CanvasItemMaterial.BlendModeEnum Blend) PartLook(byte[] p, int at)
    {
        bool raw = (p[at + 0x13] & 1) != 0;
        float r = raw ? 1 : Math.Min(2f, p[at + 0x10] / 128f), g = raw ? 1 : Math.Min(2f, p[at + 0x11] / 128f), b = raw ? 1 : Math.Min(2f, p[at + 0x12] / 128f);
        if ((p[at + 0x13] & 2) == 0) return (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Mix);
        return ((p[at + 0xa] >> 5) & 3) switch
        {
            1 => (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Add),
            2 => (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Sub),
            3 => (new Color(r * .25f, g * .25f, b * .25f, 1), CanvasItemMaterial.BlendModeEnum.Add),
            _ => (new Color(r, g, b, .5f), CanvasItemMaterial.BlendModeEnum.Mix),
        };
    }

    /// <summary>The sprite's primitive look (<see cref="SpritePrimitiveLook"/>, 8001f6b0) as a screen quad's colour and blend.</summary>
    private static (Color Tint, CanvasItemMaterial.BlendModeEnum Blend) SpriteLookOf(BattleEffectTask sprite)
    {
        var look = SpritePrimitiveLook.Of(sprite);
        float r = look.Raw ? 1 : Math.Min(2f, look.Red / 128f), g = look.Raw ? 1 : Math.Min(2f, look.Green / 128f), b = look.Raw ? 1 : Math.Min(2f, look.Blue / 128f);
        return look.Rate switch
        {
            -1 => (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Mix),
            1 => (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Add),
            2 => (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Sub),
            3 => (new Color(r * .25f, g * .25f, b * .25f, 1), CanvasItemMaterial.BlendModeEnum.Add),
            _ => (new Color(r, g, b, .5f), CanvasItemMaterial.BlendModeEnum.Mix),
        };
    }
}
