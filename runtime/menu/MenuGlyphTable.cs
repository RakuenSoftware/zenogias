using System;
using System.Buffers.Binary;
using System.IO;

namespace Xeno.Menu;

/// <summary>One quad of a glyph-table entry (28 bytes): texel origin and size, screen offset, flags, colour depth, CLUT and
/// page origins in VRAM, flips.</summary>
public readonly record struct GlyphPiece(int U, int V, int Width, int Height, int X, int Y, int Flags, int Depth, int ClutX, int ClutY, int PageX, int PageY, bool FlipX, bool FlipY);

/// <summary>
/// The executable's glyph table format (u32 count, u16 offset per glyph, per glyph s16 quad count + u16 reserved, then 28-byte
/// quads), as the menu bundle (kernel directory 16 file -1 part 2), the merchant and the battle interface ship it. One
/// parser; <see cref="Emit"/> is the executable's glyph builder 8002675c and <see cref="Xeno.Disc.BattleInterfaceSource.Glyphs"/>
/// crops the same quads into pictures.
/// </summary>
public sealed class GlyphTable
{
    private readonly GlyphPiece[]?[] _glyphs;
    public int Count => _glyphs.Length;

    public GlyphTable(byte[] table)
    {
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(table);
        if (count is < 1 or > 1024 || table.Length < 4 + 2 * count || BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(4)) != 4 + 2 * count) throw new InvalidDataException("Invalid glyph table.");
        _glyphs = new GlyphPiece[]?[count];
        for (int id = 0; id < count; id++)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(4 + id * 2));
            if (offset < 4 + 2 * count || offset + 4 > table.Length) throw new InvalidDataException($"Glyph {id} offset {offset:#x} is invalid.");
            int polygons = BinaryPrimitives.ReadInt16LittleEndian(table.AsSpan(offset));
            if (polygons is < 0 or > 1024 || offset + 4 + 28 * polygons > table.Length) throw new InvalidDataException($"Glyph {id} is truncated.");
            var pieces = new GlyphPiece[polygons];
            for (int index = 0; index < polygons; index++)
            {
                int q = offset + 4 + 28 * index;
                short S(int at) => BinaryPrimitives.ReadInt16LittleEndian(table.AsSpan(q + at));
                int U(int at) => BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(q + at));
                pieces[index] = new(S(0), S(2), S(4), S(6), S(8), S(10), U(12), U(16), U(18), U(20), U(22), U(24), table[q + 26] != 0, table[q + 27] != 0);
            }
            _glyphs[id] = pieces;
        }
    }

    public ReadOnlySpan<GlyphPiece> this[int id] => (uint)id < (uint)_glyphs.Length && _glyphs[id] is { } pieces ? pieces : throw new InvalidDataException($"Glyph {id:#x} is not in the table.");

    /// <summary>80026338(table, glyph, &amp;count, &amp;depth, &amp;clut x, &amp;clut y, &amp;x, &amp;y): the glyph's quad count and its
    /// first quad's colour depth, CLUT origin and texel origin in VRAM words (page x &amp; ffc0h plus u / 4 for a depth other
    /// than 0, u / 16 for 4-bit; page y &amp; ff00h plus v).</summary>
    public (int Count, int Depth, int ClutX, int ClutY, int X, int Y) Source(int glyph)
    {
        var pieces = this[glyph]; var q = pieces[0];
        return (pieces.Length, q.Depth, q.ClutX, q.ClutY, (short)(q.PageX & 0xffc0) + (q.Depth != 0 ? (short)q.U >> 2 : (short)q.U >> 4), (short)(q.PageY & 0xff00) + (short)q.V);
    }

    /// <summary>
    /// 8002675c(table, glyph, buffer, half, x, y, scale): one raw-textured, opaque POLY_FT4 per quad. Offsets and sizes are
    /// scaled by <paramref name="scale"/>/4096, rounded toward zero (y and height are shifted logically, which keeps the same low halfword);
    /// texels stay unscaled. A flipped axis swaps the corners and starts its texels one before the quad's (a texel origin of 0
    /// becomes 0 with the size one less). Returns the quad count (the glyph's first halfword) through the appended packets.
    /// </summary>
    public int Emit(Action<MenuPacket> add, int glyph, int x, int y, int scale = 0x1000)
    {
        var pieces = this[glyph];
        foreach (var q in pieces)
        {
            int Scaled(int value) { long product = (long)value * scale; return (int)((product < 0 ? product + 0xfff : product) >> 12); }
            int dx = Scaled(q.X), width = Scaled(q.Width);
            int dy = Scaled(q.Y), height = Scaled(q.Height);
            int left = x + dx, top = y + dy;
            int u = q.U, v = q.V, w = q.Width, h = q.Height;
            int x0, x1, y0, y2;
            if (!q.FlipX) { x0 = left; x1 = width + left; }
            else { x0 = width + left; x1 = left; u -= 1; if ((short)u < 0) { u = 0; w -= 1; } }
            if (!q.FlipY) { y0 = top; y2 = height + top; }
            else { y0 = height + top; y2 = top; v -= 1; if ((short)v < 0) { v = 0; h -= 1; } }
            add(MenuPacket.TexturedQuad([(x0, y0), (x1, y0), (x0, y2), (x1, y2)], [(u, v), (u + w, v), (u, v + h), (u + w, v + h)],
                MenuPacket.Clut(q.ClutX, q.ClutY), MenuPacket.Page(q.Depth, 0, q.PageX, q.PageY), 0, semi: false, raw: true));
        }
        return pieces.Length;
    }
}
