// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Godot;
using Xeno.Battle;

namespace Xeno;

/// <summary>
/// The pictures and looks a sprite object's quads (<see cref="SpritePiecePacket"/>, 8001e3d8) are drawn with, for the field's
/// and the battle's screen polygons alike: a texture page through a CLUT as a live picture of the VRAM owner (256 x 256
/// texels read as the GPU reads them, wrapping at 1024 words; texel or palette word 0 transparent), and the packet's colour
/// (texel x colour / 128, or raw texels) and semi-transparency: a semi-transparent quad draws its texels without the STP bit
/// opaque and blends those with it at the page's rate (0 averages: one layer with those texels at half alpha; 1 adds, 2
/// subtracts, 3 adds a quarter: a second layer of only those texels).
/// </summary>
public sealed class SpritePiecePictures(XenoVramPictures vram)
{
    private readonly Dictionary<(int Page, int Clut, int Kind), ImageTexture> _pages = new();

    /// <summary>Page <paramref name="page"/> through <paramref name="clut"/>; <paramref name="kind"/> 0 every texel, 1 only
    /// texels without STP, 2 only those with it, 3 every texel with the STP ones at half alpha (an average over the frame).</summary>
    public ImageTexture Page(int page, int clut, int kind)
    {
        page &= 0x19f; if ((page >> 7 & 3) == 2) clut = 0;
        if (_pages.TryGetValue((page, clut, kind), out var known)) return known;
        byte[] Render()
        {
            var pixels = new byte[256 * 256 * 4]; var words = vram.Words.Words;
            int depth = page >> 7 & 3, tx = (page & 15) * 64, ty = (page >> 4 & 1) * 256, cx = (clut & 63) * 16, cy = clut >> 6 & 0x1ff;
            for (int v = 0; v < 256; v++)
                for (int u = 0; u < 256; u++)
                {
                    int row = (ty + v) & 511;
                    ushort word = depth == 2 ? words[row * 1024 + ((tx + u) & 1023)]
                        : words[cy * 1024 + ((cx + (words[row * 1024 + ((tx + u / (depth == 0 ? 4 : 2)) & 1023)] >> (depth == 0 ? (u & 3) * 4 : (u & 1) * 8) & (depth == 0 ? 15 : 255))) & 1023)];
                    var target = pixels.AsSpan((v * 256 + u) * 4, 4);
                    Xeno.Disc.PsxVram.Color(word, target, kind == 3);
                    if (kind is 1 or 2 && ((word & 0x8000) != 0) != (kind == 2)) target[3] = 0;
                }
            return pixels;
        }
        var texture = ImageTexture.CreateFromImage(Image.CreateFromData(256, 256, false, Image.Format.Rgba8, Render()));
        var area = Xeno.Disc.VramPictureSet.PageWords(page, 0, 0, 256, 256);
        var reads = new List<Rect2I> { new(area.X, area.Y, Math.Min(area.Width, XenoVramPictures.Width - area.X), area.Height) };
        if ((page >> 7 & 3) < 2) reads.Add(new Rect2I(cx(clut), clut >> 6 & 0x1ff, Math.Min((page >> 7 & 3) == 0 ? 16 : 256, XenoVramPictures.Width - cx(clut)), 1));
        vram.Bind($"sprite-page-{page:x3}-{clut:x4}-{kind}", texture, reads.ToArray(), Render, Image.Format.Rgba8, false);
        return _pages[(page, clut, kind)] = texture;
        static int cx(int c) => (c & 63) * 16;
    }

    /// <summary>The packet's corners in the 320 x 224 frame (packet order 0, 1, 2, 3).</summary>
    public static Vector2[] Corners(in SpritePiecePacket p) => [new(p.X0, p.Y0), new(p.X1, p.Y1), new(p.X2, p.Y2), new(p.X3, p.Y3)];
    /// <summary>The packet's texels on its page (0..1).</summary>
    public static Vector2[] Texels(in SpritePiecePacket p) => [new(p.U0 / 256f, p.V0 / 256f), new(p.U1 / 256f, p.V1 / 256f), new(p.U2 / 256f, p.V2 / 256f), new(p.U3 / 256f, p.V3 / 256f)];

    /// <summary>What the GPU draws of the packet: one opaque layer, or for a semi-transparent packet its opaque texels and its
    /// blended ones.</summary>
    public void Layers(in SpritePiecePacket packet, List<(ImageTexture Texture, Color Colour, CanvasItemMaterial.BlendModeEnum Blend)> into)
    {
        into.Clear();
        var p = packet;
        Color Colour(float scale, float alpha) => p.Raw ? new Color(scale, scale, scale, alpha)
            : new Color((p.Colour & 0xff) / 128f * scale, (p.Colour >> 8 & 0xff) / 128f * scale, (p.Colour >> 16 & 0xff) / 128f * scale, alpha);
        if (!p.SemiTransparent) { into.Add((Page(p.Page, p.Clut, 0), Colour(1, 1), CanvasItemMaterial.BlendModeEnum.Mix)); return; }
        // Rate 0 averages: one layer, the STP texels at half alpha over the frame, the others opaque.
        if (p.Rate == 0) { into.Add((Page(p.Page, p.Clut, 3), Colour(1, 1), CanvasItemMaterial.BlendModeEnum.Mix)); return; }
        into.Add((Page(p.Page, p.Clut, 1), Colour(1, 1), CanvasItemMaterial.BlendModeEnum.Mix));
        var (blend, gain, alpha) = XenoFieldHost.SemiTransparency(p.Rate, "8001e3d8");
        into.Add((Page(p.Page, p.Clut, 2), Colour(gain, alpha), blend));
    }
}
