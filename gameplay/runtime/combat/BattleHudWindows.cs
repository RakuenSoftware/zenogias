// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Menu;

namespace Xeno.Combat;

/// <summary>
/// The battle's window frame as 8008f6e4(window, x, y, w, h) builds it into the window's record ([800d2e38 + 4 * window],
/// 5a8h bytes, its pieces set up by 80077454 from the sources 80077990 left at work + a24ch..a2a8h) and 80073fb8 links it
/// while work2 + b0h + window is set:
/// <list type="bullet">
/// <item>8008dc34: the corners, glyphs 4ah, 4ch, 4fh, 51h (f0h, f2h, f5h, f7h while the HUD mode 800c3e4c is 0) through
/// 80076a10 at (x, y), (x + w - 8, y), (x, y + h - 8), (x + w - 8, y + h - 8) into the record's chain (count +5a0h), each made
/// semi-transparent and shaded at 80h by 80076b00 (blend bit 40h of the page while the window blend 800595a0 is set).</item>
/// <item>8008de04 / 8008e430: the top and bottom edges, two quads each of half = (w - 16) / 2 from x + 8, 16 high about
/// y and y + h; texels from the sources of glyphs 4bh (top) and 50h (bottom) as 80077db4 overrides them (x 3c0h / 3c8h,
/// y 34h): u 2 * (x &amp; 3fh) .. + 7 (bottom - 8 .. - 1), v y .. y + 10h.</item>
/// <item>8008ea70 / 8008f0a8: the left and right edges, two quads each of half = (h - 16) / 2 from y + 8, 16 wide about x
/// and x + w; texels from glyphs 4dh / 4eh: u 2 * (x &amp; 3fh) + eh .. + 1eh, v y .. y + 7.</item>
/// <item>80077364 (the edges' page and CLUT, from each edge's glyph source), 80077454: the fill (POLY_G4, semi-transparent,
/// the window colour 800594d4 at every corner) and the draw mode (page GetTPage(0, 800595a0, x, y) of glyph 4bh's
/// overridden source, texture window (0, 0, 100h, 100h)).</item>
/// </list>
/// 80073fb8 links the chain, then the edge quads +280h, +2d0h (left), +320h, +370h (right), +140h, +190h (top), +1e0h,
/// +230h (bottom), the fill +3c0h and the draw mode +408h.
/// </summary>
public sealed class BattleWindowFrame
{
    /// <summary>800594d4 / 800595a0 as New Game sets them (8001bb74..8001bb98): the windows' colour and blend.</summary>
    public const int NewGameColour = 0x88 | 0x76 << 8 | 0x54 << 16, NewGameBlend = 2;
    private readonly GlyphTable _glyphs;
    private readonly int _colour, _blend;
    private readonly List<MenuPacket> _scratch = new(4);

    public BattleWindowFrame(GlyphTable glyphs, int colour = NewGameColour, int blend = NewGameBlend) { _glyphs = glyphs; _colour = colour; _blend = blend; }

    private readonly record struct Edge(int Glyph, int X, int Y, int U0, int U1, int V0, int V1);

    /// <summary>The edge sources: glyph 4bh's and 50h's texel origins as 80077990 overrides them (80077db4..80077df4: x 3c0h and
    /// 3c8h, y 34h), 4dh's and 4eh's as 80026338 reads them.</summary>
    private Edge Source(int glyph, int u0, int u1, int v0, int v1, int? x = null, int? y = null)
    {
        var source = _glyphs.Source(glyph);
        return new(glyph, x ?? source.X, y ?? source.Y, u0, u1, v0, v1);
    }

    /// <summary>The window's packets in 80073fb8's link order.</summary>
    public IReadOnlyList<MenuPacket> Build(int x, int y, int width, int height, int hudMode)
    {
        var packets = new List<MenuPacket>(16);
        // 8008dc34: the corners through 80076a10, then 80076b00.
        int[] corners = hudMode != 0 ? [0x4a, 0x4c, 0x4f, 0x51] : [0xf0, 0xf2, 0xf5, 0xf7];
        (int X, int Y)[] places = [(x, y), (x + width - 8, y), (x, y + height - 8), (x + width - 8, y + height - 8)];
        for (int i = 0; i < 4; i++)
        {
            _scratch.Clear(); _glyphs.Emit(_scratch.Add, corners[i], (short)places[i].X, (short)places[i].Y);
            foreach (var packet in _scratch) packets.Add(Styled(packet));
        }
        int halfWidth = (width - 16) / 2, halfHeight = (height - 16) / 2;
        var top = Source(0x4b, 0, 7, 0, 0x10, 0x3c0, 0x34);
        var bottom = Source(0x50, -8, -1, 0, 0x10, 0x3c8, 0x34);
        var left = Source(0x4d, 0xe, 0x1e, 0, 7);
        var right = Source(0x4e, 0xe, 0x1e, 0, 7);
        // +280h / +2d0h left, +320h / +370h right, +140h / +190h top, +1e0h / +230h bottom.
        for (int half = 0; half < 2; half++) packets.Add(Quad(left, x - 8, y + 8 + half * halfHeight, x + 8, y + 8 + (half + 1) * halfHeight));
        for (int half = 0; half < 2; half++) packets.Add(Quad(right, x + width - 8, y + 8 + half * halfHeight, x + width + 8, y + 8 + (half + 1) * halfHeight));
        for (int half = 0; half < 2; half++) packets.Add(Quad(top, x + 8 + half * halfWidth, y - 8, x + 8 + (half + 1) * halfWidth, y + 8));
        for (int half = 0; half < 2; half++) packets.Add(Quad(bottom, x + 8 + half * halfWidth, y + height - 8, x + 8 + (half + 1) * halfWidth, y + height + 8));
        packets.Add(MenuPacket.ShadedQuad([(x, y), (x + width, y), (x, y + height), (x + width, y + height)], [_colour, _colour, _colour, _colour], semi: true));
        packets.Add(MenuPacket.DrawMode(MenuPacket.Page(0, _blend, 0x3c0, 0x34), false, false, 0));
        return packets;
    }

    /// <summary>80076b00: semi-transparent and shaded (80076ac8), colour 80h, the page's blend bit 40h while the window blend is
    /// set.</summary>
    private MenuPacket Styled(MenuPacket packet)
    {
        var words = (uint[])packet.Words.Clone();
        words[0] = (words[0] & 0xfc000000u | 0x02000000u) & ~0x01000000u | 0x808080u;
        words[4] = _blend != 0 ? words[4] | 0x40u << 16 : words[4] & ~(0x40u << 16);
        return new MenuPacket(words);
    }

    /// <summary>One edge quad: the edge glyph's page (GetTPage(depth, 0, source)) and CLUT, texels from the source as its builder
    /// computes them (u bytes 2 * (x &amp; 3fh) + offset, v bytes y + offset), styled as 80076b00 does.</summary>
    private MenuPacket Quad(in Edge edge, int x0, int y0, int x1, int y1)
    {
        var source = _glyphs.Source(edge.Glyph);
        int u = 2 * (edge.X & 0x3f);
        byte u0 = (byte)(u + edge.U0), u1 = (byte)(u + edge.U1), v0 = (byte)(edge.Y + edge.V0), v1 = (byte)(edge.Y + edge.V1);
        int page = MenuPacket.Page(source.Depth, 0, edge.X, edge.Y);
        var packet = MenuPacket.TexturedQuad([(x0, y0), (x1, y0), (x0, y1), (x1, y1)], [(u0, v0), (u1, v0), (u0, v1), (u1, v1)],
            MenuPacket.Clut(source.ClutX, source.ClutY), page, 0x808080, semi: true, raw: false);
        return Styled(packet);
    }
}
