// SPDX-License-Identifier: AGPL-3.0-only
using System.Collections.Generic;

namespace Xeno;

/// <summary>The GPU's order of primitives linked into one ordering table (<see cref="WorldMapQuad"/>).</summary>
public static class WorldMapQuadOrder
{
    /// <summary>Primitives given in link order, put in the order the GPU draws them: the table from its far end (the highest
    /// slot, depth &gt;&gt; 4) to its near end, and within a slot the one linked last first (each link puts the primitive in front
    /// of the slot's list).</summary>
    public static void DrawOrder(List<WorldMapQuad> linked)
    {
        var indexed = new List<(WorldMapQuad Quad, int Index)>(linked.Count);
        for (int index = 0; index < linked.Count; index++) indexed.Add((linked[index], index));
        indexed.Sort((a, b) => a.Quad.Depth >> 4 != b.Quad.Depth >> 4 ? (b.Quad.Depth >> 4).CompareTo(a.Quad.Depth >> 4) : b.Index.CompareTo(a.Index));
        linked.Clear(); foreach (var (quad, _) in indexed) linked.Add(quad);
    }
}
