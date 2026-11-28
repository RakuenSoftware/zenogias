// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.Ui;

namespace Xeno.Tests;

/// <summary>
/// Rendered check of the menu canvas's sampling against the PlayStation GPU: quads with a texture whose texel (u, v) has its
/// own colour, drawn 1:1, flipped in x and y, squashed (16 rows into 4) and stretched (8 texels over 24 pixels), through the
/// menus' canvas (<see cref="MenuFramePresenter.Canvas"/>). Each frame pixel must show, in every screen pixel of its block,
/// the texel the GPU reads there: pixel (x, y) is drawn when its integer point is inside a triangle (0-1-2, 1-2-3; top-left
/// rule), and reads the texel its affine coordinate truncates to; pixels a sloped edge crosses included (the canvas draws
/// whole virtual pixels by the same rule; --plain, the canvas without it, skips them). A stack of fourteen alternating mix /
/// subtract runs must show the colour the list makes in its order (each run's canvas item keeps its place: ScreenPolygonCanvas
/// draw indices). Texel colours are saturated so the check holds in any colour space. Prints CANVAS_SAMPLING_PASS / _FAIL.
/// </summary>
public partial class ValidateCanvasSampling : Node
{
    private readonly record struct Quad(Vector2I[] Corners, Vector2I[] Texels);

    public override async void _Ready()
    {
        try
        {
            var root = new Control(); root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); AddChild(root);
            var black = new ColorRect { Color = Colors.Black }; black.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); root.AddChild(black);
            var canvas = MenuFramePresenter.Canvas(); root.AddChild(canvas);
            bool plain = Array.IndexOf(OS.GetCmdlineUserArgs(), "--plain") >= 0;
            if (plain) canvas.SamplesVirtualPixels = false;
            using var image = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8);
            for (int v = 0; v < 16; v++) for (int u = 0; u < 16; u++) image.SetPixel(u, v, Colour(u, v));
            var texture = ImageTexture.CreateFromImage(image);
            Vector2I[] T(params int[] p) { var r = new Vector2I[p.Length / 2]; for (int i = 0; i < r.Length; i++) r[i] = new(p[2 * i], p[2 * i + 1]); return r; }
            var quads = new List<Quad>
            {
                new(T(8, 8, 24, 8, 8, 24, 24, 24), T(0, 0, 16, 0, 0, 16, 16, 16)),           // 1:1 (texels 0..15)
                new(T(56, 24, 40, 24, 56, 8, 40, 8), T(0, 0, 15, 0, 0, 15, 15, 15)),          // flipped in x and y (15..0 read 15..1)
                new(T(72, 12, 88, 12, 72, 8, 88, 8), T(0, 0, 16, 0, 0, 15, 16, 15)),          // squashed and flipped in y (rotated past 90 degrees)
                new(T(104, 8, 128, 8, 104, 32, 128, 32), T(0, 0, 8, 0, 0, 8, 8, 8)),          // stretched 3x
                new(T(140, 8, 160, 10, 138, 30, 158, 26), T(0, 0, 16, 0, 0, 16, 16, 16)),     // a skewed quad
            };
            var polygons = new List<CanvasPolygon>();
            foreach (var q in quads)
            {
                int u0 = int.MaxValue, v0 = int.MaxValue, u1 = 0, v1 = 0;
                foreach (var t in q.Texels) { u0 = Math.Min(u0, t.X); v0 = Math.Min(v0, t.Y); u1 = Math.Max(u1, t.X); v1 = Math.Max(v1, t.Y); }
                // As the presenter: the texture is the whole 16x16 page here, coordinates in texel units over it.
                var uv = new Vector2[4]; var corners = new Vector2[4];
                for (int i = 0; i < 4; i++) { uv[i] = new Vector2(q.Texels[i].X / 16f, q.Texels[i].Y / 16f); corners[i] = q.Corners[i]; }
                polygons.Add(new(texture, corners, uv, [Colors.White, Colors.White, Colors.White, Colors.White]));
            }
            // Runs of blends drawn in list order (a window's subtracted fill under its text): fourteen alternating mix and
            // subtract runs stacked on one 16 x 16 block at (200, 100); the block must show the colour the list makes in order.
            Color[] stack = [new(1, 0, 0), new(1, 0, 0), new(0, 1, 0), new(0, 1, 1), new(1, 1, 0), new(1, 0, 0), new(0, 0, 1), new(0, 0, 0), new(1, 1, 1), new(0, 1, 1), new(1, 0, 1), new(0, 0, 1), new(0, 1, 1), new(0, 0, 1)];
            var expectedStack = Colors.Black;
            for (int k = 0; k < stack.Length; k++)
            {
                var blend = k % 2 == 0 ? CanvasItemMaterial.BlendModeEnum.Mix : CanvasItemMaterial.BlendModeEnum.Sub;
                expectedStack = blend == CanvasItemMaterial.BlendModeEnum.Mix ? stack[k] : new Color(Math.Max(0, expectedStack.R - stack[k].R), Math.Max(0, expectedStack.G - stack[k].G), Math.Max(0, expectedStack.B - stack[k].B));
                polygons.Add(new(null, [new(200, 100), new(216, 100), new(200, 116), new(216, 116)], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], [stack[k], stack[k], stack[k], stack[k]], blend));
            }
            if (canvas.Show(polygons, MenuFramePresenter.Frame) != Error.Ok) throw new Exception("The canvas refused the quads.");
            for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var shot = GetViewport().GetTexture().GetImage();
            bool linear = GetViewport().UseHdr2D; Color Read(int px, int py) { var c = shot.GetPixel(px, py); return linear ? c.LinearToSrgb() : c; }
            var size = shot.GetSize(); float sx = size.X / MenuFramePresenter.Frame.X, sy = size.Y / MenuFramePresenter.Frame.Y;
            IEnumerable<string> Block(int x, int y) { for (int k = 0; k < 3; k++) { var c = Read((int)(x * sx + k * sx / 3), (int)(y * sy + k * sy / 3)); yield return $"{c.R8},{c.G8},{c.B8}"; } }
            if (OS.GetCmdlineUserArgs() is { Length: > 0 } args && Array.Find(args, a => a.StartsWith("--capture=")) is { } capture) shot.SavePng(capture["--capture=".Length..]);
            int pixels = 0, wrong = 0, edges = 0; var notes = new List<string>();
            for (int y = 0; y < 40; y++)
                for (int x = 0; x < 170; x++)
                {
                    Color? expected = null;
                    foreach (var q in quads) if (Texel(q, x, y) is { } t) expected = Colour(t.X & 15, t.Y & 15);
                    var want = expected ?? Colors.Black;
                    // Every screen pixel whose centre falls in the frame pixel's block.
                    bool bad = false;
                    for (int py = (int)Math.Ceiling(y * sy - .5f); py + .5f < (y + 1) * sy; py++)
                        for (int px = (int)Math.Ceiling(x * sx - .5f); px + .5f < (x + 1) * sx; px++)
                        {
                            var got = Read(px, py);
                            if (Math.Abs(got.R - want.R) > .1f || Math.Abs(got.G - want.G) > .1f || Math.Abs(got.B - want.B) > .1f) bad = true;
                        }
                    // A frame pixel a sloped edge crosses (a quad's diagonal too, each side reading its own plane): the GPU
                    // draws it whole or not at all by its integer point. The canvas drawing whole virtual pixels must match it
                    // there as everywhere (checked and counted); with --plain the canvas covers the part inside the edge, so
                    // such pixels are counted, not failed.
                    int Covered(double px, double py) { int found = -1; for (int k = 0; k < quads.Count; k++) if (Triangle(quads[k], px, py) is int t and >= 0) found = k * 2 + t; return found; }
                    int covered = Covered(x, y);
                    if (Covered(x + .999, y) != covered || Covered(x, y + .999) != covered || Covered(x + .999, y + .999) != covered || Covered(x + .5, y + .5) != covered) { edges++; if (plain && bad) continue; }
                    pixels++; if (bad) { wrong++; if (notes.Count < 12) notes.Add($"({x},{y}) want {want.R8},{want.G8},{want.B8} got {string.Join("/", Block(x, y))}"); }
                }
            var stacked = Read((int)(208 * sx), (int)(108 * sy));
            if (Math.Abs(stacked.R - expectedStack.R) > .1f || Math.Abs(stacked.G - expectedStack.G) > .1f || Math.Abs(stacked.B - expectedStack.B) > .1f) { wrong++; notes.Add($"blend runs: want {expectedStack.R8},{expectedStack.G8},{expectedStack.B8} got {stacked.R8},{stacked.G8},{stacked.B8} (runs {canvas.Runs})"); }
            GD.Print(wrong == 0 ? $"CANVAS_SAMPLING_PASS blend_runs={canvas.Runs} pixels={pixels} quads={quads.Count} scale={sx}x{sy} sloped_edge_pixels={edges} {(plain ? "edges_skipped" : "edges_checked")}" : $"CANVAS_SAMPLING_FAIL wrong={wrong}/{pixels} scale={sx}x{sy} {string.Join(" ", notes)}");
        }
        catch (Exception e) { GD.PrintErr($"CANVAS_SAMPLING_FAIL {e}"); }
        GetTree().Quit();
    }

    /// <summary>A texel's colour: one of seven fully saturated colours (unchanged by colour-space conversion), neighbours in u
    /// and v differ.</summary>
    private static Color Colour(int u, int v) { int k = (u + 3 * v) % 7 + 1; return new Color(k & 1, k >> 1 & 1, k >> 2 & 1); }

    /// <summary>The texel the GPU reads at frame pixel (x, y) of a quad, or null when it does not draw there.</summary>
    private static Vector2I? Texel(Quad q, double x, double y) => Sample(q, x, y).Texel;
    private static int Triangle(Quad q, double x, double y) => Sample(q, x, y).Triangle;

    private static (Vector2I? Texel, int Triangle) Sample(Quad q, double x, double y)
    {
        int index = -1;
        foreach (var (a, b, c) in new[] { (0, 1, 2), (1, 2, 3) })
        {
            index++;
            Vector2I p0 = q.Corners[a], p1 = q.Corners[b], p2 = q.Corners[c];
            long area = (long)(p1.X - p0.X) * (p2.Y - p0.Y) - (long)(p2.X - p0.X) * (p1.Y - p0.Y);
            if (area == 0) continue;
            int sign = area > 0 ? 1 : -1;
            double E(Vector2I s, Vector2I e) => sign * ((e.X - s.X) * (y - s.Y) - (e.Y - s.Y) * (x - s.X));
            bool TopLeft(Vector2I s, Vector2I e) { int dy = (e.Y - s.Y) * sign, dx = (e.X - s.X) * sign; return dy < 0 || (dy == 0 && dx > 0); }
            double e0 = E(p1, p2), e1 = E(p2, p0), e2 = E(p0, p1);
            if (e0 < 0 || e1 < 0 || e2 < 0 || (e0 == 0 && !TopLeft(p1, p2)) || (e1 == 0 && !TopLeft(p2, p0)) || (e2 == 0 && !TopLeft(p0, p1))) continue;
            double w0 = e0 / (double)(area * sign), w1 = e1 / (double)(area * sign), w2 = e2 / (double)(area * sign);
            Vector2I t0 = q.Texels[a], t1 = q.Texels[b], t2 = q.Texels[c];
            return (new((int)Math.Floor(w0 * t0.X + w1 * t1.X + w2 * t2.X + 1e-6), (int)Math.Floor(w0 * t0.Y + w1 * t1.Y + w2 * t2.Y + 1e-6)), index);
        }
        return (null, -1);
    }
}
