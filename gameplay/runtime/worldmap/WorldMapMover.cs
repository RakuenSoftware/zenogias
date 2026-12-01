// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>
/// The world-map program's terrain mover (80095414 -> 800951a8 -> 80094a5c), the only path a story map of disc 1
/// takes: no placement enables landmark collision (80084d38, proven per map by the converter), so the landmark search
/// 80084d00 finds nothing and the step is decided by the terrain alone. Positions are 20.12 map units; a cell is
/// 0x80000. A step from P along V (4096 = one unit per unit of distance) over the distance D (20.12) either reaches its
/// destination (result 1, Out = destination) or is refused (result 0, Out = the slide vector the caller retries with).
/// A step never crosses more than one cell boundary per axis: every caller moves at most 0x68 units.
/// </summary>
public static class WorldMapMover
{
    private const int CellMask = unchecked((int)0xfff80000), Cell = 0x80000;

    /// <summary>80093354 (the one implementation): a place's x and z (20.12) kept inside the map, the record's chunks in x and z
    /// (8009d160, 8009d2b4) shifted left by 23.</summary>
    public static void Wrap(ref int x, ref int z, WorldMapPackage map)
    {
        var record = map.Program.MapRecords[map.Configuration];
        int width = record.ChunksX << 23, depth = record.ChunksZ << 23;
        if (x >= width) x -= width;
        if (x < 0) x += width;
        if (z >= depth) z -= depth;
        if (z < 0) z += depth;
    }

    private static bool Passable(WorldMapPackage map, int mover, ref int x, ref int z)
    {
        Wrap(ref x, ref z, map);
        return map.MayEnter(mover, map.TerrainType(x, z));
    }

    private static int Scale(int a, int b) => unchecked(a * b) >> 12;

    /// <summary>8009443c (+x), 800945c8 (-x), 80094750 (+z), 800948d8 (-z): the last point inside the old cell (B) and
    /// the first inside the new one (C) along the step. B refused -> 1 with the stop point B; C refused -> the axis to slide
    /// along (3 = z for an x boundary, 2 = x for a z boundary); else 0.</summary>
    private static int Cross(WorldMapPackage map, int mover, int px, int pz, int vx, int vz, int dx, int dz, int axis, ref int stopX, ref int stopZ)
    {
        int bx, bz, cx, cz;
        if (axis is 1 or 2)
        {
            int slope = unchecked(vz << 12) / vx;
            int offset = axis == 1 ? (dx & CellMask) - px : (px & CellMask) - px;
            int inside = axis == 1 ? offset - 1 : offset, outside = axis == 1 ? offset : offset - 1;
            bx = inside + px; bz = Scale(slope, inside) + pz; cx = outside + px; cz = Scale(slope, outside) + pz;
        }
        else
        {
            int slope = unchecked(vx << 12) / vz;
            int offset = axis == 4 ? (dz & CellMask) - pz : (pz & CellMask) - pz;
            int inside = axis == 4 ? offset - 1 : offset, outside = axis == 4 ? offset : offset - 1;
            bz = inside + pz; bx = Scale(slope, inside) + px; cz = outside + pz; cx = Scale(slope, outside) + px;
        }
        if (!Passable(map, mover, ref bx, ref bz)) { stopX = bx; stopZ = bz; return 1; }
        if (Passable(map, mover, ref cx, ref cz)) return 0;
        return axis is 1 or 2 ? 3 : 2;
    }

    /// <summary>GTE NCLIP (8004a70c) over (P - corner) and (D - corner), the third vertex at the corner: which side of the
    /// cell's corner the step passes.</summary>
    private static int Side(int px, int pz, int dx, int dz, int cornerX, int cornerZ)
    {
        int ax = (short)((px - cornerX) >> 12), az = (short)((pz - cornerZ) >> 12), bx = (short)((dx - cornerX) >> 12), bz = (short)((dz - cornerZ) >> 12);
        return unchecked(bx * az - ax * bz);
    }

    /// <summary>80094a5c: 0 the destination is reached; 1 refused at the stop point; 2 slide along x; 3 slide along z.</summary>
    public static int Edge(WorldMapPackage map, int mover, int px, int pz, int vx, int vz, int distance, out int stopX, out int stopZ)
        => Edge(map, mover, px, pz, vx, vz, distance, out stopX, out stopZ, out _);

    /// <summary>80094a5c, also giving the destination's cells (x &gt;&gt; 19, z &gt;&gt; 19 before the wrap) it leaves in the scratch pad at
    /// 1f8000a8 / 1f8000ac (80094af8 / 80094b00).</summary>
    public static int Edge(WorldMapPackage map, int mover, int px, int pz, int vx, int vz, int distance, out int stopX, out int stopZ, out (short X, short Z) cell)
    {
        int dx = unchecked(px + Scale(vx, distance)), dz = unchecked(pz + Scale(vz, distance));
        cell = ((short)(dx >> 19), (short)(dz >> 19));
        int fromX = px >> 19, fromZ = pz >> 19, toX = dx >> 19, toZ = dz >> 19;
        int direction = (toX < fromX ? 2 : fromX < toX ? 1 : 0) | (toZ < fromZ ? 8 : fromZ < toZ ? 4 : 0);
        int sx = 0, sz = 0, result = 0;
        // Jump table 80070c50: 1 +x, 2 -x, 4 +z, 8 -z, and the four diagonals, which take the boundary the step meets first.
        int First(int a, int b) { int value = Cross(map, mover, px, pz, vx, vz, dx, dz, a, ref sx, ref sz); return value != 0 || b == 0 ? value : Cross(map, mover, px, pz, vx, vz, dx, dz, b, ref sx, ref sz); }
        switch (direction)
        {
            case 1: case 2: case 4: case 8: result = First(direction, 0); break;
            case 5: { int side = Side(px, pz, dx, dz, (px & CellMask) + Cell, (pz & CellMask) + Cell); result = side < 0 ? First(1, 4) : side > 0 ? First(4, 1) : First(1, 0); break; }
            case 6: { int side = Side(px, pz, dx, dz, px & CellMask, (pz & CellMask) + Cell); result = side > 0 ? First(2, 4) : side < 0 ? First(4, 2) : First(2, 0); break; }
            case 9: { int side = Side(px, pz, dx, dz, (px & CellMask) + Cell, pz & CellMask); result = side > 0 ? First(1, 8) : side < 0 ? First(8, 1) : First(1, 0); break; }
            case 10: { int side = Side(px, pz, dx, dz, px & CellMask, pz & CellMask); result = side < 0 ? First(2, 8) : side > 0 ? First(8, 2) : First(2, 0); break; }
        }
        stopX = sx; stopZ = sz;
        if (result != 0) return result;
        // 80095124: the destination itself.
        if (Passable(map, mover, ref dx, ref dz)) return 0;
        stopX = dx; stopZ = dz; return 1;
    }

    /// <summary>80095414 for maps without landmark collision. Returns 1 with Out = the wrapped destination, or 0 with Out
    /// = the slide vector (800951a8: the stop point's split normal 8009b264 signed toward the step (80094088), the x or z
    /// axis signed by the step, or zero).</summary>
    public static int Move(WorldMapPackage map, int mover, int px, int pz, int vx, int vz, int distance, out int outX, out int outZ)
        => Move(map, mover, px, pz, vx, vz, distance, out outX, out outZ, out _);

    /// <summary>80095414, also giving the destination cells its edge test 80094a5c left at 1f8000a8 / 1f8000ac.</summary>
    public static int Move(WorldMapPackage map, int mover, int px, int pz, int vx, int vz, int distance, out int outX, out int outZ, out (short X, short Z) cell)
    {
        // 800955f4: the mover searches the landmark meshes (80084d00) of placements with the collision flag; that walk-on-mesh
        // path (0x80095748) is not converted.
        if (map.CollisionPlacements.Length > 0) throw new NotSupportedException($"World-map {map.Configuration} placement {map.CollisionPlacements[0]} enables landmark collision (+0x0c); the mover's walk-on-mesh path 0x80095748 is not converted.");
        int edge = Edge(map, mover, px, pz, vx, vz, distance, out int stopX, out int stopZ, out cell);
        switch (edge)
        {
            case 0:
                outX = unchecked(px + Scale(vx, distance)); outZ = unchecked(pz + Scale(vz, distance)); Wrap(ref outX, ref outZ, map); return 1;
            case 1:
            {
                var (nx, nz) = map.SlideNormal(stopX, stopZ); int dot = unchecked(vx * nx + vz * nz);
                if (dot == 0) { outX = outZ = 0; return 0; }
                outX = dot < 0 ? -nx : nx; outZ = dot < 0 ? -nz : nz; return 0;
            }
            case 2: outX = vx >= 0 ? 0x1000 : -0x1000; outZ = 0; return 0;
            case 3: outX = 0; outZ = vz >= 0 ? 0x1000 : -0x1000; return 0;
            default: throw new InvalidOperationException($"The terrain edge test returned {edge}.");
        }
    }

    /// <summary>The callers' retry (8008f038..8008f0a0, 8008cab4..8008cb1c): a refused step is tried once more along its
    /// slide vector, which becomes the velocity; a second refusal clears the velocity. Returns true when the mover
    /// accepted a destination (Out).</summary>
    public static bool Step(WorldMapPackage map, int mover, int px, int pz, ref int vx, ref int vz, int distance, out int outX, out int outZ)
        => Step(map, mover, px, pz, ref vx, ref vz, distance, out outX, out outZ, out _);

    /// <summary>The retry, also giving the last edge test's destination cells (1f8000a8 / 1f8000ac).</summary>
    public static bool Step(WorldMapPackage map, int mover, int px, int pz, ref int vx, ref int vz, int distance, out int outX, out int outZ, out (short X, short Z) cell)
    {
        if (Move(map, mover, px, pz, vx, vz, distance, out outX, out outZ, out cell) == 1) return true;
        vx = outX; vz = outZ;
        if (Move(map, mover, px, pz, vx, vz, distance, out outX, out outZ, out cell) == 1) return true;
        vx = vz = 0; return false;
    }

    /// <summary>80095cd4, the flying mover (the Yggdrasil's phase 2, 8008ec6c): the destination place + velocity * distance &gt;&gt; 12 on
    /// all three axes, wrapped (80093354); its height kept between the floor (the ground at the destination - 0x20000, at most
    /// 0x20000; 80095dfc..80095e48) and the ceiling -0x280000 (80095e4c..80095e70, only while the floor is below it); then the
    /// landmark search 80084d00 (refused where a placement enables collision, as <see cref="Move"/>) and the terrain edge test
    /// 800951a8 over x and z with the mover row. Returns true with Out = the destination when the edge test accepts it; a refusal
    /// (its slide vector) returns false.</summary>
    public static bool Fly(WorldMapPackage map, int mover, int px, int py, int pz, int vx, int vy, int vz, int distance, out int outX, out int outY, out int outZ, out (short X, short Z) cell)
    {
        outX = unchecked(px + Scale(vx, distance)); outY = unchecked(py + Scale(vy, distance)); outZ = unchecked(pz + Scale(vz, distance));
        Wrap(ref outX, ref outZ, map);
        int floor = unchecked(map.GroundHeight(outX, outZ) - 0x20000);
        if (floor > 0x20000) floor = 0x20000;
        if (floor < outY || floor < -0x280000) outY = floor;
        if (floor > -0x280000 && outY < -0x280000) outY = -0x280000;
        if (map.CollisionPlacements.Length > 0) throw new NotSupportedException($"World-map {map.Configuration} placement {map.CollisionPlacements[0]} enables landmark collision (+0x0c); the flying mover's landmark path 80085418 is not converted.");
        return Edge(map, mover, px, pz, vx, vz, distance, out _, out _, out cell) == 0;
    }
}
