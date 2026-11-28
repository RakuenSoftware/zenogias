// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno.Tests;

/// <summary>Native-format DR_MOVE packet ownership, not evidence of a current campaign menu caller.</summary>
public partial class MenuCopyLifetimeViewContracts : Node
{
    public override async void _Ready()
    {
        int exit = 1;
        try
        {
            var root = new Control(); root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); AddChild(root);
            var canvas = MenuFramePresenter.Canvas(); root.AddChild(canvas);
            var vram = new PsxVram(); for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) vram.Words[y * PsxVram.Width + x] = 31;
            using var presenter = new MenuFramePresenter { Vram = vram };
            var copy = new MenuPacket([0x80000000, 0, 16u | 16u << 16, 8u | 8u << 16]);
            var cached = MenuPacket.TexturedQuad([(40, 16), (48, 16), (40, 24), (48, 24)], [(0, 0), (8, 0), (0, 8), (8, 8)], 0, 0x100, 0, false, true);
            Texture2D? previous = null, cache = null;
            for (int frame = 0; frame < 256; frame++)
            {
                var polygons = presenter.Polygons([copy, cached]); var current = polygons[0].Texture!;
                if (previous != null && GodotObject.IsInstanceValid(previous)) throw new Exception("Previous DR_MOVE texture was not retired");
                if (cache != null && !ReferenceEquals(cache, polygons[1].Texture)) throw new Exception("Transient retirement invalidated cached geometry");
                previous = current; cache = polygons[1].Texture;
                if (canvas.Show(polygons, MenuFramePresenter.Frame) != Error.Ok) throw new Exception("Canvas rejected copy");
                if (frame % 16 == 0) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }
            for (int fence = 0; fence < 2; fence++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage(); var size = image.GetSize();
            foreach (int x in new[] { 20, 44 })
            {
                var colour = image.GetPixel((int)(x * size.X / 320f), (int)(20 * size.Y / 224f));
                if (colour.R < .9f || colour.G > .1f || colour.B > .1f) throw new Exception("Copy/cached pixels changed");
            }
            canvas.Show([], MenuFramePresenter.Frame); presenter.Invalidate();
            if (GodotObject.IsInstanceValid(previous) || GodotObject.IsInstanceValid(cache)) throw new Exception("Presenter disposal left owned textures alive");
            for (int fence = 0; fence < 4; fence++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GD.Print("MENU_COPY_LIFETIME_PASS packets=256 prior_copy_retired=1 cached_preserved=1 pixels=2 disposal=1 analysis_only=1"); exit = 0;
        }
        catch (Exception e) { GD.PrintErr("MENU_COPY_LIFETIME_ERROR " + e); }
        GetTree().Quit(exit);
    }
}
