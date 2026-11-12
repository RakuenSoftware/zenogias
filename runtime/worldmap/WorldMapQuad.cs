namespace Xeno;

/// <summary>One textured four-point primitive (POLY_FT4, code 0x2c / 0x2e) a map draw links into the ordering table: its screen
/// corners (GTE screen pixels about the offset (0xa0, centre y)), the depth it is linked at (the ordering-table slot is
/// <c>Depth &gt;&gt; 4</c>), the colour (0x80 leaves the texels), the draw word (texture page, abr bits 5..6), the CLUT word
/// (x / 16 | y &lt;&lt; 6), the four texels and whether the code's semi-transparency bit is set. Primitives are given in the order
/// the GPU draws them (far slot first; within a slot the one linked last first).</summary>
public readonly record struct WorldMapQuad(int Depth, short X0, short Y0, short X1, short Y1, short X2, short Y2, short X3, short Y3,
    byte R, byte G, byte B, ushort Page, ushort Clut, ushort Uv0, ushort Uv1, ushort Uv2, ushort Uv3, bool SemiTransparent)
{
    /// <summary>Primitives in link order put in the GPU's order: the ordering table from its far slot (Depth &gt;&gt; 4) to its
    /// near one, within a slot the one linked last first.</summary>
    public static System.Collections.Generic.List<WorldMapQuad> InDrawOrder(System.Collections.Generic.IReadOnlyList<WorldMapQuad> linked)
    {
        var order = new System.Collections.Generic.List<(WorldMapQuad Quad, int Index)>(linked.Count);
        for (int index = 0; index < linked.Count; index++) order.Add((linked[index], index));
        order.Sort((a, b) => a.Quad.Depth >> 4 != b.Quad.Depth >> 4 ? (b.Quad.Depth >> 4).CompareTo(a.Quad.Depth >> 4) : b.Index.CompareTo(a.Index));
        return order.ConvertAll(item => item.Quad);
    }
}
