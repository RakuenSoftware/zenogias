// SPDX-License-Identifier: AGPL-3.0-only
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
/// <item>POLY_F3 / POLY_F4 / POLY_G4: the colour(s), semi-transparent through the current draw mode's blend rate.</item>
/// <item>LINE_F2 / flat poly-lines: each segment a one-pixel band from its first to its last pixel.</item>
/// <item>SPRT (64h..67h; 74h..77h 8 x 8 and 7Ch..7Fh 16 x 16) samples through the draw mode's page and texture window (E2h: texel = (t &amp; ~(mask*8)) |
/// ((offset &amp; mask)*8) per axis) at its CLUT; semi-transparent texels (STP bit) blend at the page's rate, the others
/// are drawn opaque. TILE (60h..63h): a rectangle of its colour, semi-transparent through the draw mode's rate.</item>
/// </list>
/// </summary>
public sealed class MenuFramePresenter : IDisposable
{
    public static readonly Vector2 Frame = new(320, 224);
    private readonly Dictionary<string, ImageTexture> _textures = new(StringComparer.Ordinal);
    /// <summary>Direct-copy pictures belong to this frame; reusable page pictures remain in the cache.</summary>
    private readonly List<ImageTexture> _copies = new();
    /// <summary>The VRAM words each decoded picture read (its texel rectangle and CLUT row), for <see cref="Invalidate(int, int, int, int)"/>.</summary>
    private readonly Dictionary<string, (Rect2I Texels, Rect2I Colours)> _reads = new(StringComparer.Ordinal);
    public PsxVram? Vram { get; set; }
    /// <summary>The top-left of the frame's draw area in VRAM (a VRAM copy's destination is drawn relative to it).</summary>
    public Vector2I DrawArea { get; set; }

    /// <summary>A polygon canvas over a menu's whole frame that samples as the GPU does (one sample per frame pixel).</summary>
    public static ScreenPolygonCanvas Canvas()
    {
        var canvas = new ScreenPolygonCanvas { SamplesVirtualPixels = true }; canvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return canvas;
    }

    public List<CanvasPolygon> Polygons(IEnumerable<MenuPacket> packets)
    {
        foreach (var copy in _copies) copy.Dispose(); _copies.Clear();
        var polygons = new List<CanvasPolygon>(); int mode = 0; uint window = 0;
        foreach (var packet in packets)
        {
            var w = packet.Words; int at = 0;
            while (at < w.Length)
            {
                int code = (int)(w[at] >> 24);
                if (code is 0xe1) { mode = (int)(w[at] & 0x7ff); at++; continue; }
                if (code is 0xe2) { window = w[at] & 0xfffff; at++; continue; }
                if (code is >= 0xe2 and <= 0xe6 || w[at] == 0 || code == 0x01) { at++; continue; }
                if (code == 0x80)
                {
                    // VRAM-to-VRAM copy (DR_MOVE): the source rectangle's 15-bit words drawn opaque at the destination, relative
                    // to the frame's draw area.
                    int sx = (int)(w[at + 1] & 0xffff), sy = (int)(w[at + 1] >> 16), dx = (int)(w[at + 2] & 0xffff) - DrawArea.X, dy = (int)(w[at + 2] >> 16) - DrawArea.Y;
                    int cw = (int)(w[at + 3] & 0xffff), ch = (int)(w[at + 3] >> 16);
                    if (Vram != null && cw > 0 && ch > 0)
                    {
                        var picture = Vram.DecodeDirect(sx, sy, cw, ch);
                        using var image = Image.CreateFromData(cw, ch, false, Image.Format.Rgba8, picture.Pixels);
                        var texture = ImageTexture.CreateFromImage(image); _copies.Add(texture);
                        var o = new Vector2(dx, dy);
                        polygons.Add(new(texture, [o, o + new Vector2(cw, 0), o + new Vector2(0, ch), o + new Vector2(cw, ch)], [Vector2.Zero, Vector2.Right, Vector2.Down, Vector2.One], [Colors.White, Colors.White, Colors.White, Colors.White]));
                    }
                    at += 4; continue;
                }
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
                    // A page at the right edge of VRAM: a quad the right way round whose last coordinate is the edge (the
                    // battle ring's glyphs on page 8fh reach u 128) never reads that column, which lies past VRAM.
                    int perWord = (page >> 7 & 3) switch { 0 => 4, 1 => 2, _ => 1 };
                    if ((page & 15) * 64 + (u0 + width - 1) / perWord >= 1024 && width > 1) width--;
                    int blend = page >> 5 & 3;
                    // Semi-transparency applies to the texels with the STP bit; at rates 1..3 the others are drawn opaque, so
                    // the quad is drawn twice: its opaque texels, then its STP texels at the page's rate.
                    bool split = semi && blend != 0;
                    var texture = split ? Sprite(page, 0, clut, u0, v0, width, height, true) : Texture(page, clut, u0, v0, width, height, semi && blend == 0);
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
                    if (split) polygons.Add(new(Sprite(page, 0, clut, u0, v0, width, height, false), corners, uv, raw ? tints : Unblended(tints, blend)));
                    polygons.Add(new(texture, corners, uv, tints, semi ? Blend(blend) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += shaded ? 12 : 9;
                }
                else if (code is >= 0x20 and <= 0x23)
                {
                    // POLY_F3: the colour over one triangle (its last corner repeated as the quad's fourth).
                    var colour = Flat(w[at], (code & 2) != 0, mode);
                    polygons.Add(new(null, [P(at + 1), P(at + 2), P(at + 3), P(at + 3)], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], [colour, colour, colour, colour], (code & 2) != 0 ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += 4;
                }
                else if (code is >= 0x28 and <= 0x2b)
                {
                    var colour = Flat(w[at], (code & 2) != 0, mode);
                    polygons.Add(new(null, [P(at + 1), P(at + 2), P(at + 3), P(at + 4)], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], [colour, colour, colour, colour], (code & 2) != 0 ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += 5;
                }
                else if (code is >= 0x20 and <= 0x23)
                {
                    // POLY_F3: colour, then three xy words.
                    var colour = Flat(w[at], (code & 2) != 0, mode);
                    polygons.Add(new(null, [P(at + 1), P(at + 2), P(at + 3)], [Vector2.Zero, Vector2.Zero, Vector2.Zero], [colour, colour, colour], (code & 2) != 0 ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += 4;
                }
                else if (code is >= 0x30 and <= 0x33)
                {
                    // POLY_G3: each corner's colour word before its xy.
                    bool semi = (code & 2) != 0;
                    polygons.Add(new(null, [P(at + 1), P(at + 3), P(at + 5)], [Vector2.Zero, Vector2.Zero, Vector2.Zero],
                        [Flat(w[at], semi, mode), Flat(w[at + 2], semi, mode), Flat(w[at + 4], semi, mode)], semi ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += 6;
                }
                else if (code is >= 0x38 and <= 0x3b)
                {
                    bool semi = (code & 2) != 0;
                    polygons.Add(new(null, [P(at + 1), P(at + 3), P(at + 5), P(at + 7)], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero],
                        [Flat(w[at], semi, mode), Flat(w[at + 2], semi, mode), Flat(w[at + 4], semi, mode), Flat(w[at + 6], semi, mode)], semi ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += 8;
                }
                else if (code is >= 0x40 and <= 0x47 or >= 0x48 and <= 0x4f)
                {
                    // LINE_F2 / a flat poly-line: each segment covers the pixels from its first to its last vertex, both
                    // included; drawn as a one-pixel-wide quad along it.
                    bool semi = (code & 2) != 0, poly = code >= 0x48; var colour = Flat(w[at], semi, mode);
                    int end = poly ? at + 1 : at + 3; if (poly) while (end < w.Length && (w[end] & 0xf000f000) != 0x50005000) end++;
                    for (int i = at + 1; i + 1 < end; i++) polygons.Add(Segment(P(i), P(i + 1), colour, semi ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at = poly ? end + 1 : at + 3;
                }
                else if (code is >= 0x64 and <= 0x67 or >= 0x74 and <= 0x77 or >= 0x7c and <= 0x7f)
                {
                    // SPRT of a given size, or of the fixed sizes 8 x 8 (74h..77h) and 16 x 16 (7Ch..7Fh) without the size word.
                    bool semi = (code & 2) != 0, raw = (code & 1) != 0, fixedSize = code >= 0x74;
                    var origin = P(at + 1); int width = fixedSize ? (code >= 0x7c ? 16 : 8) : (int)(w[at + 3] & 0xffff), height = fixedSize ? width : (int)(w[at + 3] >> 16);
                    int u = (int)(w[at + 2] & 0xff), v = (int)(w[at + 2] >> 8 & 0xff), clut = (int)(w[at + 2] >> 16);
                    if (width > 0 && height > 0)
                    {
                        var tint = raw ? Colors.White : Shade(w[at]); int blend = mode >> 5 & 3;
                        var corners = new[] { origin, origin + new Vector2(width, 0), origin + new Vector2(0, height), origin + new Vector2(width, height) };
                        Vector2[] uv = [Vector2.Zero, Vector2.Right, Vector2.Down, Vector2.One];
                        if (!semi) polygons.Add(new(Sprite(mode, window, clut, u, v, width, height, null), corners, uv, [tint, tint, tint, tint]));
                        else
                        {
                            var applied = blend switch { 3 => new Color(tint.R * .25f, tint.G * .25f, tint.B * .25f, tint.A), 0 => new Color(tint.R, tint.G, tint.B, .5f), _ => tint };
                            polygons.Add(new(Sprite(mode, window, clut, u, v, width, height, false), corners, uv, [tint, tint, tint, tint]));
                            polygons.Add(new(Sprite(mode, window, clut, u, v, width, height, true), corners, uv, [applied, applied, applied, applied], Blend(blend)));
                        }
                    }
                    at += fixedSize ? 3 : 4;
                }
                else if (code is >= 0x60 and <= 0x63)
                {
                    bool semi = (code & 2) != 0; var origin = P(at + 1); int width = (int)(w[at + 2] & 0xffff), height = (int)(w[at + 2] >> 16);
                    var colour = Flat(w[at], semi, mode);
                    if (width > 0 && height > 0)
                        polygons.Add(new(null, [origin, origin + new Vector2(width, 0), origin + new Vector2(0, height), origin + new Vector2(width, height)], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], [colour, colour, colour, colour], semi ? Blend(mode >> 5 & 3) : CanvasItemMaterial.BlendModeEnum.Mix));
                    at += 3;
                }
                else throw new InvalidOperationException($"The menu presenter has no drawing for GPU command {code:x2}.");
            }
        }
        return polygons;
    }

    /// <summary>A segment's pixels as a quad: the pixel squares of both ends and the band between them.</summary>
    /// <summary>The colours of a quad's opaque texels: rate 3 quartered its colours for the blended ones only.</summary>
    private static Color[] Unblended(Color[] tints, int blend)
    {
        if (blend != 3) return tints;
        var opaque = new Color[4];
        for (int i = 0; i < 4; i++) opaque[i] = new Color(tints[i].R * 4, tints[i].G * 4, tints[i].B * 4, tints[i].A);
        return opaque;
    }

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
        int depth = page >> 7 & 3, perWord = depth switch { 0 => 4, 1 => 2, _ => 1 }, pageX = (page & 0xf) * 64, pageY = (page >> 4 & 1) * 256;
        _reads[key] = (new Rect2I(pageX + u / perWord, pageY + v, (u + width - 1) / perWord - u / perWord + 1, height),
            depth < 2 ? new Rect2I((clut & 0x3f) * 16, clut >> 6 & 0x3ff, depth == 0 ? 16 : 256, 1) : default);
        texture = FieldDiscDocument.Texture(picture); _textures[key] = texture; return texture;
    }

    /// <summary>
    /// A sprite's picture: each of its width x height texels (u + i, v + j) through the texture window, sampled from the
    /// page and CLUT; <paramref name="stp"/> keeps only the texels with (true) or without (false) the STP bit, null all of them
    /// (word 0 stays transparent either way).
    /// </summary>
    private ImageTexture Sprite(int mode, uint window, int clut, int u, int v, int width, int height, bool? stp)
    {
        string key = $"s{mode & 0x1ff:x3}-{window:x5}-{clut:x4}-{u}-{v}-{width}-{height}-{(stp == null ? 2 : stp.Value ? 1 : 0)}";
        if (_textures.TryGetValue(key, out var texture)) return texture;
        var vram = Vram ?? throw new InvalidOperationException("The menu presenter has no VRAM.");
        int maskX = (int)(window & 0x1f) * 8, maskY = (int)(window >> 5 & 0x1f) * 8, offsetX = (int)(window >> 10 & 0x1f) * 8, offsetY = (int)(window >> 15 & 0x1f) * 8;
        int depth = mode >> 7 & 3, perWord = depth switch { 0 => 4, 1 => 2, _ => 1 }, bits = 16 / perWord;
        int pageX = (mode & 0xf) * 64, pageY = (mode >> 4 & 1) * 256 + (mode >> 11 & 1) * 512, clutX = (clut & 0x3f) * 16, clutY = clut >> 6 & 0x1ff;
        var picture = new Xeno.Disc.RgbaImage(width, height);
        for (int j = 0; j < height; j++)
            for (int i = 0; i < width; i++)
            {
                int tu = (u + i) & 0xff, tv = (v + j) & 0xff;
                tu = tu & ~maskX | offsetX & maskX; tv = tv & ~maskY | offsetY & maskY;
                int word = vram[(pageX + tu / perWord) & 0x3ff, (pageY + tv) & 0x1ff];
                int colour = perWord == 1 ? word : vram[(clutX + (word >> tu % perWord * bits & (1 << bits) - 1)) & 0x3ff, clutY];
                if (colour == 0 || stp is { } kept && ((colour & 0x8000) != 0) != kept) continue;
                Xeno.Disc.PsxVram.Color((ushort)colour, picture.Pixels.AsSpan((j * width + i) * 4, 4));
                picture.Pixels[(j * width + i) * 4 + 3] = 255;
            }
        // The texture window can fold the rectangle anywhere in the page: the whole page's words are its reads.
        _reads[key] = (pageX + 256 / perWord > PsxVram.Width ? new Rect2I(0, pageY, PsxVram.Width, 256) : new Rect2I(pageX, pageY, 256 / perWord, 256), perWord == 1 ? default : new Rect2I(clutX, clutY, perWord == 4 ? 16 : 256, 1));
        texture = FieldDiscDocument.Texture(picture); _textures[key] = texture; return texture;
    }

    /// <summary>Forget the decoded pictures (the VRAM changed under them).</summary>
    public void Invalidate()
    {
        foreach (var copy in _copies) copy.Dispose(); _copies.Clear();
        foreach (var texture in _textures.Values) texture.Dispose(); _textures.Clear(); _reads.Clear();
    }

    /// <summary>Forget only the decoded pictures that read a word of the written rectangle (a VRAM upload); the others still
    /// show what the VRAM holds.</summary>
    public void Invalidate(int x, int y, int width, int height)
    {
        var written = new Rect2I(x, y, width, height); List<string>? stale = null;
        foreach (var (key, (texels, colours)) in _reads)
            if (texels.Intersects(written) || colours.Size.X > 0 && colours.Intersects(written)) (stale ??= new()).Add(key);
        if (stale == null) return;
        foreach (string key in stale) { _textures[key].Dispose(); _textures.Remove(key); _reads.Remove(key); }
    }
    public void Dispose() => Invalidate();
}
