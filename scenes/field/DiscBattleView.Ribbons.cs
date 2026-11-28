// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The ribbon a sprite draws behind or in front of it (ec 01; draw 800b56e4): its five drawn points (+78) through the
/// spline walk 800c08cc (BattleSpline) in the owner's frame (8001e148: the owner's place in the camera-facing frame, as
/// the module waves draw), each pair projected (8004a67c) and drawn as 800b51b0's POLY_FT4 (BattleRibbonDrawing.Quad):
/// raw-textured from the swatch f9 3d captured, texel column n &amp; 7 of the 4-bit page at (3f0h, 1f0h) through the CLUT at
/// (3f0h, 1eeh) (index 0 transparent), filed at the owner's +2e plus 2 (behind) or minus 2 (in front) by its layer byte
/// (<see cref="BattleRibbonDrawing.Entry"/>; not drawn outside entries 1 .. fffh).
/// </summary>
public partial class DiscBattleView
{
    private int[]? _splineWeights;
    private ImageTexture? _swatchTexture;
    /// <summary>Ribbon quads drawn by the last presentation.</summary>
    public int RibbonQuadsDrawing { get; private set; }
    private int _ribbonQuads;

    /// <summary>The 8 x 8 texels at (3f0h, 1f0h) (4-bit, two words per row of eight) through the CLUT at (3f0h, 1eeh).</summary>
    private ImageTexture Swatch()
    {
        var vram = Pictures.Words; var pixels = new byte[8 * 8 * 4];
        for (int row = 0; row < 8; row++)
            for (int column = 0; column < 8; column++)
            {
                int index = (vram[0x3f0 + column / 4, 0x1f0 + row] >> (column % 4 * 4)) & 0xf;
                ushort colour = vram[0x3f0 + index, 0x1ee];
                if (colour == 0) continue;
                Xeno.Disc.PsxVram.Color(colour, pixels.AsSpan((row * 8 + column) * 4, 4));
            }
        using var image = Image.CreateFromData(8, 8, false, Image.Format.Rgba8, pixels);
        if (_swatchTexture == null) _swatchTexture = ImageTexture.CreateFromImage(image); else _swatchTexture.Update(image);
        return _swatchTexture;
    }

    private ImageTexture? _frameSwatch;

    /// <summary>One ribbon's quads (800b56e4 for the task drawing <paramref name="ribbon"/>).</summary>
    private void PresentRibbon(BattleRibbonDrawing ribbon, in GteMatrix frame)
    {
        var owner = ribbon.Owner; if (owner.Released) return;
        _splineWeights ??= new Xeno.Disc.BattleOverlayTables(GetNode<TitleLoop>("/root/TitleLoop").Disc).SplineWeights();
        var swatch = _frameSwatch ??= Swatch();
        var arctangent = Playback.Vm.Arctangent!;
        // 800b5588: the owner's +2e as its draw left it (800d3334).
        int ownerEntry = SpriteEntryOf(owner, frame);
        var centre = PsxGte.RotTrans(frame, owner.S16(2), owner.S16(6), owner.S16(0xa));
        var at = CameraSpace with { TX = centre.X, TY = centre.Y, TZ = centre.Z };
        var points = new (short X, short Y, short Z)[5];
        for (int k = 0; k < 5; k++) points[k] = ((short)ribbon.Drawn[k].X, (short)ribbon.Drawn[k].Y, 0);
        ((int, int), (int, int))? previous = null; int n = 0;
        foreach (var (from, to) in BattleSpline.Segments(_splineWeights, points))
        {
            if (from == to) continue;
            int entry = BattleRibbonDrawing.Entry(ownerEntry, ribbon.OperandByte(n >> 3));
            if (!BattleCamera.EntryDrawn(entry)) continue;
            var a = Screen(at, (short)from.X, (short)from.Y, (short)from.Z); var b = Screen(at, (short)to.X, (short)to.Y, (short)to.Z);
            var q = BattleRibbonDrawing.Quad(arctangent, a, b, ribbon.Width, previous);
            var t = BattleRibbonDrawing.Texture(n, ribbon.SemiTransparency);
            Vector2 Uv(int u, int v) => new((u - 0xc0) / 8f, (v - 0xf0) / 8f);
            AddPolygon(entry, swatch, [Point(q.C0), Point(q.C1), Point(q.C2), Point(q.C3)], [Uv(t.U0, t.V0), Uv(t.U1, t.V0), Uv(t.U0, t.V1), Uv(t.U1, t.V1)], Corners(Colors.White), CanvasItemMaterial.BlendModeEnum.Mix);
            _ribbonQuads++;
            previous = (q.C2, q.C3); n++;
        }
    }
}
