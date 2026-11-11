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
/// (3f0h, 1eeh) (index 0 transparent). The quads are drawn on the screen polygon layer above the scene: their OT depth
/// (owner +2e -/+ 2) is not sorted against the 3D scene.
/// </summary>
public partial class DiscBattleView
{
    private BattleScreenPolygonLayer? _polygonLayer;
    /// <summary>The screen polygons of this frame (ribbons, then the shatter's fragments), shown by <see cref="ShowScreenPolygons"/>.</summary>
    private readonly List<BattleScreenPolygonLayer.Polygon> _screenPolygons = new();
    private int[]? _splineWeights;
    private ImageTexture? _swatchTexture;
    /// <summary>Ribbon quads drawn by the last presentation.</summary>
    public int RibbonQuadsDrawing { get; private set; }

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

    private void PresentRibbons()
    {
        int quads = 0;
        var frame = FrameView(); Texture2D? swatch = null;
        var arctangent = Playback.Vm.Arctangent!;
        foreach (var task in Playback.Vm.Tasks)
        {
            if (task.Released || task.ModuleDrawing is not BattleRibbonDrawing ribbon) continue;
            var owner = ribbon.Owner; if (owner.Released) continue;
            _splineWeights ??= new Xeno.Disc.BattleOverlayTables(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1)).SplineWeights();
            swatch ??= Swatch();
            var centre = PsxGte.RotTrans(frame, owner.S16(2), owner.S16(6), owner.S16(0xa));
            var at = CameraSpace with { TX = centre.X, TY = centre.Y, TZ = centre.Z };
            var points = new (short X, short Y, short Z)[5];
            for (int k = 0; k < 5; k++) points[k] = ((short)ribbon.Drawn[k].X, (short)ribbon.Drawn[k].Y, 0);
            ((int, int), (int, int))? previous = null; int n = 0;
            foreach (var (from, to) in BattleSpline.Segments(_splineWeights, points))
            {
                if (from == to) continue;
                var a = Screen(at, (short)from.X, (short)from.Y, (short)from.Z); var b = Screen(at, (short)to.X, (short)to.Y, (short)to.Z);
                var q = BattleRibbonDrawing.Quad(arctangent, a, b, ribbon.Width, previous);
                var t = BattleRibbonDrawing.Texture(n, ribbon.SemiTransparency);
                Vector2 V((int X, int Y) p) => new(p.X, p.Y);
                Vector2 Uv(int u, int v) => new((u - 0xc0) / 8f, (v - 0xf0) / 8f);
                _screenPolygons.Add(new(swatch, [V(q.C0), V(q.C1), V(q.C2), V(q.C3)], [Uv(t.U0, t.V0), Uv(t.U1, t.V0), Uv(t.U0, t.V1), Uv(t.U1, t.V1)], [Colors.White, Colors.White, Colors.White, Colors.White]));
                quads++;
                previous = (q.C2, q.C3); n++;
            }
        }
        if (quads > 0 && RibbonQuadsDrawing == 0) GD.Print($"XENO_BATTLE_RIBBON quads={quads} frame={Engine.GetProcessFrames()}");
        RibbonQuadsDrawing = quads;
    }

    /// <summary>The frame's screen polygons on their layer (created on the dialogue layer's bottom when first needed).</summary>
    private void ShowScreenPolygons()
    {
        if (_screenPolygons.Count == 0 && _polygonLayer == null) return;
        if (_polygonLayer == null)
        {
            if (Field.DialogueLayer == null) Field.CreateScreenLayer();
            _polygonLayer = new BattleScreenPolygonLayer(); _polygonLayer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            Field.DialogueLayer!.AddChild(_polygonLayer); Field.DialogueLayer.MoveChild(_polygonLayer, 0);
        }
        _polygonLayer.Show(_screenPolygons);
    }
}
