using System;
using System.Collections.Generic;
using Godot;
using Wol.Engine.Ui;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// Shows a menu frame (the menu program's packets in DrawOTag order) through the engine's <see cref="ScreenPolygonCanvas"/>
/// over the PlayStation's 320 x 224 frame, as the GPU draws each packet:
/// <list type="bullet">
/// <item>DR_MODE (E1h) sets the draw mode: its blend rate applies to the untextured packets after it.</item>
/// <item>POLY_FT4 samples its texel rectangle of the VRAM through its page and CLUT (word 0 transparent); the rectangle is
/// decoded once per (page, CLUT, rectangle, semi-transparency) and the corners keep their own texels (flipped quads stay
/// flipped, no culling: the GPU fills either winding). The canvas (<see cref="Canvas"/>) samples each of the frame's pixels
/// once at its integer corner, as the GPU does at 320 x 224, so a scaled or squashed quad reads the texels retail reads. Raw texture: white; otherwise texel × colour/128. Semi-transparent: the page's blend rate for texels with the
/// STP bit (rate 0: half over half, 1: add, 2: subtract, 3: add a quarter).</item>
/// <item>POLY_GT4 as POLY_FT4 with one colour per corner (texel × the corner's colour / 128).</item>
/// <item>POLY_F4 / POLY_G4: the colour(s), semi-transparent through the current draw mode's blend rate.</item>
/// <item>LINE_F2 / flat poly-lines: each segment a one-pixel band from its first to its last pixel.</item>
/// </list>
/// </summary>
public sealed class MenuFramePresenter : IDisposable
{
    public static readonly Vector2 Frame = new(320, 224);
    private readonly Dictionary<string, ImageTexture> _textures = new(StringComparer.Ordinal);
    public PsxVram? Vram { get; set; }

    /// <summary>A polygon canvas over a menu's whole frame that samples as the GPU does (one sample per frame pixel).</summary>
    public static ScreenPolygonCanvas Canvas()
    {
        var canvas = new ScreenPolygonCanvas { SamplesVirtualPixels = true }; canvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return canvas;
    }

    public List<CanvasPolygon> Polygons(IEnumerable<MenuPacket> packets)
    {
        var polygons = new List<CanvasPolygon>(); int mode = 0;
        foreach (var packet in packets)
        {
            var w = packet.Words; int at = 0;
            while (at < w.Length)
            {
                int code = (int)(w[at] >> 24);
                if (code is 0xe1) { mode = (int)(w[at] & 0x7ff); at++; continue; }
                if (code is >= 0xe2 and <= 0xe6 || w[at] == 0) { at++; continue; }
                Vector2 P(int i) => new((short)(w[i] & 0xffff), (short)(w[i] >> 16));
                if (code is >= 0x2c and <= 0x2f or >= 0x3c and <= 0x3f)
                {
                    // POLY_FT4 (words: colour, then xy / uv+clut, xy / uv+page, xy / uv, xy / uv) or POLY_GT4 (each corner
                    // its own colour word before its xy): texel × the corner's colour / 128 (raw: white).
                    bool shaded = code >= 0x3c, semi = (code & 2) != 0, raw = (code & 1) != 0; int stride = shaded ? 3 : 2;
                    int Xy(int corner) => at + 1 + corner * stride; int Uv(int corner) => Xy(corner) + 1;
                    int clut = (int)(w[Uv(0)] >> 16), page = (int)(w[Uv(1)] >> 16 & 0xffff);
                    Span<int> us = [(int)(w[Uv(0)] & 0xff), (int)(w[Uv(1)] & 0xff), (int)(w[Uv(2)] & 0xff), (int)(w[Uv(3)] & 0xff)];
                    Span<int> vs = [(int)(w[Uv(0)] >> 8 & 0xff), (int)(w[Uv(1)] >> 8 & 0xff), (int)(w[Uv(2)] >> 8 & 0xff), (int)(w[Uv(3)] >> 8 & 0xff)];
                    int u0 = Math.Min(Math.Min(us[0], us[1]), Math.Min(us[2], us[3])), u1 = Math.Max(Math.Max(us[0], us[1]), Math.Max(us[2], us[3]));
                    int v0 = Math.Min(Math.Min(vs[0], vs[1]), Math.Min(vs[2], vs[3])), v1 = Math.Max(Math.Max(vs[0], vs[1]), Math.Max(vs[2], vs[3]));
                    // The texels from the smallest to the largest coordinate, both included: a flipped quad reads its
                    // largest coordinate at its first pixel (u = n reads texel n), a quad the right way round stops a texel
                    // short of its last coordinate. Coordinates are in texel units over this rectangle.
                    int width = Math.Min(u1 - u0 + 1, 256 - u0), height = Math.Min(v1 - v0 + 1, 256 - v0);
                    int blend = page >> 5 & 3;
                    var texture = Texture(page, clut, u0, v0, width, height, semi && blend == 0);
                    var tints = new Color[4];
                    for (int i = 0; i < 4; i++)
                    {
                        var tint = raw ? Colors.White : Shade(shaded ? w[at + i * 3] : w[at]);
                        if (semi && blend == 3) tint = new Color(tint.R * .25f, tint.G * .25f, tint.B * .25f, tint.A);
                        tints[i] = tint;
                    }
                    var corners = new[] { P(Xy(0)), P(Xy(1)), P(Xy(2)), P(Xy(3)) };
                    var uv = new Vector2[4];
                    for (int i = 0; i < 4; i++) uv[i] = new((us[i] - u0) / (float)width, (vs[i] - v0) / (float)height);
                    polygons.Add(new(texture, corners, uv, tints, semi ? Blend(blend) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += shaded ? 12 : 9;
                }
                else if (code is >= 0x28 and <= 0x2b)
                {
                    var colour = Flat(w[at], (code & 2) != 0, mode);
                    polygons.Add(new(null, [P(at + 1), P(at + 2), P(at + 3), P(at + 4)], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], [colour, colour, colour, colour], (code & 2) != 0 ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += 5;
                }
                else if (code is >= 0x38 and <= 0x3b)
                {
                    bool semi = (code & 2) != 0;
                    polygons.Add(new(null, [P(at + 1), P(at + 3), P(at + 5), P(at + 7)], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero],
                        [Flat(w[at], semi, mode), Flat(w[at + 2], semi, mode), Flat(w[at + 4], semi, mode), Flat(w[at + 6], semi, mode)], semi ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += 8;
                }
                else if (code is >= 0x40 and <= 0x43 or >= 0x48 and <= 0x4b)
                {
                    // LINE_F2 / a flat poly-line: each segment covers the pixels from its first to its last vertex, both
                    // included; drawn as a one-pixel-wide quad along it.
                    bool semi = (code & 2) != 0, poly = code >= 0x48; var colour = Flat(w[at], semi, mode);
                    int end = poly ? at + 1 : at + 3; if (poly) while (end < w.Length && (w[end] & 0xf000f000) != 0x50005000) end++;
                    for (int i = at + 1; i + 1 < end; i++) polygons.Add(Segment(P(i), P(i + 1), colour, semi ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at = poly ? end + 1 : at + 3;
                }
                else throw new InvalidOperationException($"The menu presenter has no drawing for GPU command {code:x2}.");
            }
        }
        return polygons;
    }

    /// <summary>A segment's pixels as a quad: the pixel squares of both ends and the band between them.</summary>
    private static CanvasPolygon Segment(Vector2 from, Vector2 to, Color colour, CanvasItemMaterial.BlendModeEnum blend)
    {
        var direction = to - from; bool steep = Math.Abs(direction.Y) > Math.Abs(direction.X);
        Vector2 a = from, b = to;
        if (steep ? a.Y > b.Y : a.X > b.X) (a, b) = (b, a);
        // Along the major axis the band runs to the far edge of the last pixel; across it, one pixel wide.
        var along = steep ? new Vector2(0, 1) : new Vector2(1, 0); var across = steep ? new Vector2(1, 0) : new Vector2(0, 1);
        var corners = new[] { a, b + along, a + across, b + along + across };
        return new(null, corners, [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], [colour, colour, colour, colour], blend);
    }

    private static CanvasItemMaterial.BlendModeEnum Blend(int rate) => rate switch { 2 => CanvasItemMaterial.BlendModeEnum.Sub, 1 or 3 => CanvasItemMaterial.BlendModeEnum.Add, _ => CanvasItemMaterial.BlendModeEnum.Mix };
    private static Color Shade(uint word) => new(Math.Min(2f, (word & 0xff) / 128f), Math.Min(2f, (word >> 8 & 0xff) / 128f), Math.Min(2f, (word >> 16 & 0xff) / 128f));
    /// <summary>An untextured colour; semi-transparent rate 0 is half the colour over half the frame, rate 3 a quarter added.</summary>
    private static Color Flat(uint word, bool semi, int mode)
    {
        var colour = new Color((word & 0xff) / 255f, (word >> 8 & 0xff) / 255f, (word >> 16 & 0xff) / 255f);
        if (!semi) return colour;
        return (mode >> 5 & 3) switch { 0 => new Color(colour.R, colour.G, colour.B, .5f), 3 => new Color(colour.R * .25f, colour.G * .25f, colour.B * .25f), _ => colour };
    }

    private ImageTexture Texture(int page, int clut, int u, int v, int width, int height, bool semi)
    {
        string key = $"{page:x4}-{clut:x4}-{u}-{v}-{width}-{height}-{(semi ? 1 : 0)}";
        if (_textures.TryGetValue(key, out var texture)) return texture;
        var vram = Vram ?? throw new InvalidOperationException("The menu presenter has no VRAM.");
        var picture = vram.DecodePage(page & 0x1ff, clut, u, v, width, height, semi);
        texture = FieldDiscDocument.Texture(picture); _textures[key] = texture; return texture;
    }

    /// <summary>Forget the decoded pictures (the VRAM changed under them).</summary>
    public void Invalidate() { foreach (var texture in _textures.Values) texture.Dispose(); _textures.Clear(); }
    public void Dispose() => Invalidate();
}
