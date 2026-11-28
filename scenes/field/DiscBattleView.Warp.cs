// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Xeno.Battle;
using Xeno.Field;
using Wol.Engine.Ui;

namespace Xeno;

/// <summary>
/// The screen warp's frames (c3 54, module 6) while it holds the battle frame: its own order table alone on the screen, on a
/// layer above everything (the battle's interface included), over its black clear: each POLY_GT3 of
/// <see cref="BattleScreenWarp.Draw"/> projected with H 200h and offset (a0h, 70h), sorted into the 1000h-entry table by
/// otz &gt;&gt; 6 (ClearOTagR: the far entries drawn first, within an entry the last added first), textured from the frame copy in
/// the battle's VRAM (2c0h, 100h; 15-bit, every word's bit 15 set, so every texel blends), its corner colours / 128,
/// semi-transparent at rate 0 (half the texel over half the black). The two frames after the loop show the last warp
/// frame; the third the cleared (black) screen.
/// </summary>
public partial class DiscBattleView
{
    private ScreenPolygonCanvas? _warpLayer;
    private ImageTexture? _warpTexture;
    private List<CanvasPolygon>? _warpShown;
    /// <summary>Warp frames drawn (reports).</summary>
    public int WarpFramesDrawn { get; private set; }

    /// <summary>One held battle frame: the warp's tick (BattleEffectVm.HoldFrame) and its drawing.</summary>
    private void HoldWarpFrame()
    {
        var vm = Playback.Vm; var warp = vm.ScreenWarp!;
        bool looping = warp.FramesLeft > 0;
        vm.HoldFrame();
        if (_warpLayer == null)
        {
            if (Field.DialogueLayer == null) Field.CreateScreenLayer();
            _warpLayer = new ScreenPolygonCanvas(); _warpLayer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            Field.DialogueLayer!.AddChild(_warpLayer);
        }
        Field.DialogueLayer!.MoveChild(_warpLayer, -1); _warpLayer.Visible = true;
        var black = new CanvasPolygon(null, [new(0, 0), new(320, 0), new(0, 224), new(320, 224)], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], [Colors.Black, Colors.Black, Colors.Black, Colors.Black]);
        if (looping)
        {
            if (WarpFramesDrawn == 0) GD.Print($"XENO_BATTLE_WARP start frame={Engine.GetProcessFrames()}");
            _warpShown = [black, .. WarpPolygons(warp)]; WarpFramesDrawn++;
        }
        else if (vm.ScreenWarp == null) _warpShown = [black];
        if (_warpLayer.Show(_warpShown ?? [black], new Vector2(320, 224)) != Error.Ok) throw new InvalidOperationException("The engine screen canvas refused the warp polygons.");
        if (Pictures.Flush() != Error.Ok) throw new InvalidOperationException("The battle's VRAM pictures cannot be decoded again.");
    }

    /// <summary>The warp layer leaves the screen when the battle frame goes on.</summary>
    private void EndWarp()
    {
        if (_warpLayer is { Visible: true }) { _warpLayer.Visible = false; _warpShown = null; GD.Print($"XENO_BATTLE_WARP end frames={WarpFramesDrawn}"); }
    }

    private List<CanvasPolygon> WarpPolygons(BattleScreenWarp warp)
    {
        // The frame copy: VRAM (2c0h, 100h, 320, 224), 15-bit words as the GPU samples them (a zero word transparent).
        var vram = Pictures.Words; var pixels = new byte[320 * 224 * 4];
        for (int row = 0; row < 224; row++)
            for (int column = 0; column < 320; column++)
            {
                ushort word = vram[BattleScreenWarp.CopyX + column, BattleScreenWarp.CopyY + row];
                if (word != 0) Xeno.Disc.PsxVram.Color(word, pixels.AsSpan((row * 320 + column) * 4, 4));
            }
        using var image = Image.CreateFromData(320, 224, false, Image.Format.Rgba8, pixels);
        if (_warpTexture == null) _warpTexture = ImageTexture.CreateFromImage(image); else _warpTexture.Update(image);
        var (matrix, triangles) = warp.Draw();
        var sorted = new List<(int Entry, int Order, CanvasPolygon Polygon)>(triangles.Count);
        for (int n = 0; n < triangles.Count; n++)
        {
            var t = triangles[n]; var corners = new Vector2[3]; var uv = new Vector2[3]; var colours = new Color[3];
            for (int k = 0; k < 3; k++)
            {
                var (x, y, z) = t.Vectors[k];
                var p = FieldProjection.RotTransPers(matrix, (x, y, z), 0x200, 0xa0, 0x70); corners[k] = new(p.X, p.Y);
                int pageBase = t.PageX & 0x3c0;
                uv[k] = new((pageBase + t.Uv[k].U - BattleScreenWarp.CopyX) / 320f, t.Uv[k].V / 224f);
                colours[k] = new(t.Colours[k] / 128f, t.Colours[k] / 128f, t.Colours[k] / 128f, .5f);
            }
            // RotTransPers3 hands back the third corner's SZ / 4; the draw files the triangle at that &gt;&gt; 6.
            int sz = Math.Clamp(PsxGte.RotTrans(matrix, t.Vectors[2].X, t.Vectors[2].Y, t.Vectors[2].Z).Z, 0, 0xffff);
            sorted.Add(((sz >> 2) >> 6, n, new(_warpTexture, corners, uv, colours)));
        }
        sorted.Sort((a, b) => a.Entry != b.Entry ? b.Entry.CompareTo(a.Entry) : b.Order.CompareTo(a.Order));
        return sorted.ConvertAll(s => s.Polygon);
    }
}
