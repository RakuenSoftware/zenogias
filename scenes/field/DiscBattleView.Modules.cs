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
        _waveQuads.Clear(); int waves = 0;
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
        if (_waveQuads.Count > 0)
        {
            if (Field.ShowScreenQuads(WaveQuads, _waveQuads, Vector2.Zero) != Error.Ok) throw new InvalidOperationException("The battle module waves cannot be drawn as screen quads.");
            _wavesShown = true;
        }
        else if (_wavesShown) { Field.HideScreenQuads(WaveQuads); _wavesShown = false; }
    }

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
