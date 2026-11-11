using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Battling;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The battle modules' drawings on screen. Module 2's wave (draw 801fc020) redraws the first part of the effect task's
/// current frame (the sprite object's built part, object +30: x +0, y +2, w +6, h +7) in strips of four lines from the bottom
/// up: strip n covers rows h + s4 (s4 = y + h - 4, then 4 less per strip, while y &lt; s4) at the sprite-local height
/// y + h + s4, its top edge shifted along x by rsin(phase) * amplitude &gt;&gt; 12 and its bottom edge by the previous strip's shift;
/// per strip the phase grows by the step (kept &lt;&lt; 8, itself growing by +48 / 256) and the amplitude by +40 / 256. The
/// part's local coordinates are scaled up by the sprite's +40 bits 8..12 and stand in the sprite's camera-facing frame
/// (8001e148, scale +2c), projected as the GPU's quads (8004a73c). A screen quad is axis-aligned: each strip is drawn at the
/// mean of its two edges' shifts.
/// </summary>
public partial class DiscBattleView
{
    private const string WaveQuads = "battle-effect-waves";
    private readonly List<FieldScene.ScreenQuad> _waveQuads = new();
    private bool _wavesShown;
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

    private void PresentModuleDrawings()
    {
        _waveQuads.Clear(); _partPictures.Clear(); int waves = 0;
        var frame = FrameView();
        foreach (var task in Playback.Vm.Tasks)
        {
            if (task.Released || task.ModuleDrawing is not BattleWaveDrawing wave) continue;
            var sprite = wave.Sprite;
            if (sprite.Released || sprite.Frame == 0 || sprite.FrameSet is not { } bank) continue;
            int owner = Array.IndexOf(Playback.Sprites, Root(sprite)); if (owner < 0) continue;
            if (FirstPart(owner, bank, sprite.Frame) is not { } part) continue;
            int scaleShift = (int)((sprite.U32(0x40) >> 8) & 0x1f), scale = sprite.S16(0x2c);
            var centre = PsxGte.RotTrans(frame, sprite.S16(2), sprite.S16(6), sprite.S16(0xa));
            var at = CameraSpace with { TX = centre.X, TY = centre.Y, TZ = centre.Z };
            (int X, int Y) Point(int x, int y) => FieldProjection.RotTransPers(at, ((x << scaleShift) * scale >> 12, (y << scaleShift) * scale >> 12, 0), BattleCamera.ScreenDistance, Camera.GeomOffsetX, Camera.GeomOffsetY);
            int phase = wave.Phase, amplitude = wave.Amplitude << 8, step = wave.PhaseStep << 8;
            int previous = Shift(phase, wave.Amplitude);
            for (int s4 = part.Y + part.Height - 4; part.Y < s4; s4 -= 4)
            {
                int shift = Shift(phase, amplitude >> 8);
                int row = part.Height + s4, top = part.Y + part.Height + s4, mean = (shift + previous) / 2;
                if (row >= 0 && row + 4 <= part.Height)
                {
                    var a = Point(part.X + mean, top); var b = Point(part.X + part.Width + mean, top + 4);
                    int left = Math.Min(a.X, b.X), upper = Math.Min(a.Y, b.Y), width = Math.Abs(b.X - a.X), height = Math.Abs(b.Y - a.Y);
                    if (width > 0 && height > 0)
                    {
                        var strip = new AtlasTexture { Atlas = part.Texture, Region = new Rect2(0, row, part.Width, 4) };
                        var (tint, blend) = SpriteLookOf(sprite);
                        _waveQuads.Add(new(strip, new Vector2(left, upper), new Vector2(width, height), tint, Blend: blend));
                    }
                }
                previous = shift;
                phase += step >> 8; step += wave.PhaseStepGrowth; amplitude += wave.AmplitudeStep;
            }
            waves++;
        }
        WavesDrawing = waves;
        PresentStretches(frame);
        PresentTrails(frame);
        if (_waveQuads.Count > 0)
        {
            if (Field.ShowScreenQuads(WaveQuads, _waveQuads, Vector2.Zero) != Error.Ok) throw new InvalidOperationException("The battle module waves cannot be drawn as screen quads.");
            _wavesShown = true;
        }
        else if (_wavesShown) { Field.HideScreenQuads(WaveQuads); _wavesShown = false; }
    }

    /// <summary>Module 5's trail draw (801fc5c4): the task stands at the trail's start (+48..+50) and its built parts (object
    /// +30) are drawn 16 times side by side, the parts' bounding width W apart (801fc000), from x (Length &gt;&gt; 16) % W - W
    /// (801fc684..801fc6cc), each part through 801fc110: corners (x, y) .. (x + w, y + h) (swapped by the part's mirror and
    /// flip bits) plus the offset, shifted by +40 bits 8..12; a part whose right edge lies left of the sprite's x 0 is not
    /// drawn and one crossing it starts at 0 with its whole texture (u .. u + w - 1, v .. v + h - 1); each POLY_FT4 takes the
    /// part's colour word, texture page and CLUT. Projected in the camera-facing frame at the start (as the waves).</summary>
    private void PresentTrails(GteMatrix frame)
    {
        int trails = 0;
        foreach (var task in Playback.Vm.Tasks)
        {
            if (task.Released || task.ModuleDrawing is not BattleTrailDrawing trail) continue;
            var sprite = trail.Task; int count = sprite.PartCount;
            if (sprite.Released || !sprite.PartsBuilt || count == 0) continue;
            int minX = 0x400, maxX = -0x400;
            for (int n = 0; n < count; n++) { int at = n * Xeno.Disc.SpriteBank.PartSize; int x = (short)(sprite.Parts[at] | sprite.Parts[at + 1] << 8); minX = Math.Min(minX, x); maxX = Math.Max(maxX, x + sprite.Parts[at + 6]); }
            int width = maxX - minX; if (width <= 0) continue;
            int shift = (int)((sprite.U32(0x40) >> 8) & 0x1f);
            var centre = PsxGte.RotTrans(frame, trail.StartX >> 16, trail.StartY >> 16, trail.StartZ >> 16);
            var at3 = CameraSpace with { TX = centre.X, TY = centre.Y, TZ = centre.Z };
            int offset = (short)(trail.Length >> 16) % width - width;
            for (int copy = 0; copy < 16; copy++, offset += width)
                for (int n = 0; n < count; n++)
                {
                    int at = n * Xeno.Disc.SpriteBank.PartSize; var p = sprite.Parts;
                    int x = (short)(p[at] | p[at + 1] << 8), y = (short)(p[at + 2] | p[at + 3] << 8), w = p[at + 6], h = p[at + 7];
                    uint flags = BitConverter.ToUInt32(p, at + 0x14);
                    int left = (flags & 0x10) != 0 ? x + w : x, right = (flags & 0x10) != 0 ? x : x + w;
                    int top = (flags & 0x20) != 0 ? y + h : y, bottom = (flags & 0x20) != 0 ? y : y + h;
                    left = (short)(left + offset) << shift; right = (short)(right + offset) << shift; top <<= shift; bottom <<= shift;
                    if ((short)right < 0) continue;
                    if ((short)left < 0) left = 0;
                    var a = Screen(at3, left, top, 0); var b = Screen(at3, right, bottom, 0);
                    int sx = Math.Min(a.X, b.X), sy = Math.Min(a.Y, b.Y), sw = Math.Abs(b.X - a.X), sh = Math.Abs(b.Y - a.Y);
                    if (sw == 0 || sh == 0) continue;
                    var picture = PartPicture(p[at + 4], p[at + 5], w, h, p[at + 0xa] | p[at + 0xb] << 8, p[at + 0xc] | p[at + 0xd] << 8);
                    if (picture == null) continue;
                    _waveQuads.Add(new(picture, new Vector2(sx, sy), new Vector2(sw, sh), PartTint(p, at), FlipX: (a.X > b.X), FlipY: (a.Y > b.Y), Blend: PartBlend(p, at)));
                }
            trails++;
        }
        if (trails > 0 && TrailsDrawing == 0) GD.Print($"XENO_BATTLE_TRAIL trails={trails} quads={_waveQuads.Count} frame={Engine.GetProcessFrames()}");
        TrailsDrawing = trails;
        if (_waveQuads.Count > 0)
        {
            if (Field.ShowScreenQuads(WaveQuads, _waveQuads, Vector2.Zero) != Error.Ok) throw new InvalidOperationException("The battle module drawings cannot be drawn as screen quads.");
            _wavesShown = true;
        }
    }
    /// <summary>Module 4's stretch draw (801fc508): the sprite's built parts in the camera-facing frame at its place (8001e148:
    /// scaled by +2c), repeated along x (<see cref="BattleStretchDrawing.Copies"/>) at the offset's whole y (+3e), each part a
    /// POLY_FT4 (<see cref="BattleStretchDrawing.PartCorners"/>, axis-aligned in that frame) with its texture page, CLUT,
    /// u/v and colour word. Not drawn: a sprite in screen space (+3c bit 24: its own matrix, 80022038); the OT depth gate
    /// (depth - 1 below fffh) is not modelled.</summary>
    private void PresentStretches(GteMatrix frame)
    {
        int stretches = 0;
        foreach (var task in Playback.Vm.Tasks)
        {
            if (task.Released || task.ModuleDrawing is not BattleStretchDrawing stretch) continue;
            var sprite = stretch.Task; int count = sprite.PartCount;
            if (sprite.Released || !sprite.PartsBuilt || count == 0) continue;
            if ((sprite.U32(0x3c) & 0x01000000u) != 0) { Report("stretch-screen", $"stretch task={sprite.Name} reason=\"801fc508 draws a screen-space sprite (+3c bit 24) through its own matrix (80022038)\""); continue; }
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
                    var a = Screen(at, c[0].X, c[0].Y, 0); var b = Screen(at, c[3].X, c[3].Y, 0);
                    int sx = Math.Min(a.X, b.X), sy = Math.Min(a.Y, b.Y), sw = Math.Abs(b.X - a.X), sh = Math.Abs(b.Y - a.Y);
                    if (sw == 0 || sh == 0) continue;
                    int at2 = n * Xeno.Disc.SpriteBank.PartSize;
                    var picture = PartPicture(p[at2 + 4], p[at2 + 5], p[at2 + 6], p[at2 + 7], p[at2 + 0xa] | p[at2 + 0xb] << 8, p[at2 + 0xc] | p[at2 + 0xd] << 8);
                    if (picture == null) continue;
                    _waveQuads.Add(new(picture, new Vector2(sx, sy), new Vector2(sw, sh), PartTint(p, at2), FlipX: a.X > b.X, FlipY: a.Y > b.Y, Blend: PartBlend(p, at2)));
                }
            stretches++;
        }
        if (stretches > 0 && StretchesDrawing == 0) GD.Print($"XENO_BATTLE_STRETCH stretches={stretches} quads={_waveQuads.Count} frame={Engine.GetProcessFrames()}");
        StretchesDrawing = stretches;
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

    /// <summary>A part's colour word +10..+13: texel x colour / 128 unless the raw bit (code bit 0).</summary>
    private static Color PartTint(byte[] p, int at) => (p[at + 0x13] & 1) != 0 ? Colors.White : new Color(Math.Min(2f, p[at + 0x10] / 128f), Math.Min(2f, p[at + 0x11] / 128f), Math.Min(2f, p[at + 0x12] / 128f), (p[at + 0x13] & 2) != 0 && ((p[at + 0xa] >> 5) & 3) == 0 ? .5f : 1);
    /// <summary>Semi-transparent (code bit 1) with the page's rate (bits 5..6): 0 half, 1 add, 2 subtract, 3 add a quarter.</summary>
    private static CanvasItemMaterial.BlendModeEnum PartBlend(byte[] p, int at) => (p[at + 0x13] & 2) == 0 ? CanvasItemMaterial.BlendModeEnum.Mix : ((p[at + 0xa] >> 5) & 3) switch { 1 or 3 => CanvasItemMaterial.BlendModeEnum.Add, 2 => CanvasItemMaterial.BlendModeEnum.Sub, _ => CanvasItemMaterial.BlendModeEnum.Mix };

    /// <summary>The sprite's primitive colour and blend (8001f6b0: texel × colour / 128 unless raw; semi-transparency rate).</summary>
    private static (Color Tint, CanvasItemMaterial.BlendModeEnum Blend) SpriteLookOf(BattleEffectTask sprite)
    {
        bool raw = (sprite.U8(0x2b) & 1) != 0;
        float r = raw ? 1 : Math.Min(2f, sprite.U8(0x28) / 128f), g = raw ? 1 : Math.Min(2f, sprite.U8(0x29) / 128f), b = raw ? 1 : Math.Min(2f, sprite.U8(0x2a) / 128f);
        if ((sprite.U8(0x2b) & 2) == 0) return (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Mix);
        int bits = (int)((sprite.U32(0x3c) >> 5) & 7), rate = bits == 0 ? 0 : bits - 1;
        return rate switch
        {
            1 => (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Add),
            2 => (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Sub),
            3 => (new Color(r * .25f, g * .25f, b * .25f, 1), CanvasItemMaterial.BlendModeEnum.Add),
            _ => (new Color(r, g, b, .5f), CanvasItemMaterial.BlendModeEnum.Mix),
        };
    }
}
