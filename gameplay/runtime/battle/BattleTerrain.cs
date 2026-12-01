// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;

namespace Xeno.Battle;

/// <summary>
/// The battle arena's ground (arena configuration +50c vertices, +510 count and 14-byte triangles; held by the battle at
/// 800d3344 / 800d39cc / 800d3348) and the ground lookup the battle sprites use every frame (800ba8f4): a walk from the
/// sprite's last triangle (800a5914 -> 800a5d54, inside test 800a5a48), a full scan when that fails (800a579c), and the
/// plane height (800a5870 -> 800a5be8: VectorNormal 80048d7c of two edges, OuterProduct12 8004a480, solved for y).
/// </summary>
public sealed class BattleTerrain
{
    private readonly short[] _vertices;          // x, y, z per vertex
    private readonly short[] _triangles;         // a, b, c, ab, bc, ca per triangle
    private readonly byte[] _materials, _stamps;
    /// <summary>800d2f64: the visit stamp of the current walk.</summary>
    private byte _stamp;
    public int Count => _materials.Length;

    public BattleTerrain(byte[] configuration)
    {
        int verticesAt = BinaryPrimitives.ReadInt32LittleEndian(configuration.AsSpan(0x50c)), trianglesAt = BinaryPrimitives.ReadInt32LittleEndian(configuration.AsSpan(0x510));
        if (verticesAt == 0 && trianglesAt == 0) { _vertices = []; _triangles = []; _materials = []; _stamps = []; return; }
        if (!(0x514 <= verticesAt && verticesAt < trianglesAt && trianglesAt <= configuration.Length - 4)) throw new InvalidDataException($"Battle terrain offsets {verticesAt:#x}/{trianglesAt:#x} are invalid.");
        int vertexCount = (trianglesAt - verticesAt) / 8, count = BinaryPrimitives.ReadInt32LittleEndian(configuration.AsSpan(trianglesAt));
        if (count <= 0 || trianglesAt + 4 + count * 14 > configuration.Length) throw new InvalidDataException($"Battle terrain has {count} triangles.");
        _vertices = new short[vertexCount * 3];
        for (int index = 0; index < vertexCount; index++) for (int axis = 0; axis < 3; axis++) _vertices[index * 3 + axis] = BinaryPrimitives.ReadInt16LittleEndian(configuration.AsSpan(verticesAt + index * 8 + axis * 2));
        _triangles = new short[count * 6]; _materials = new byte[count]; _stamps = new byte[count];
        for (int index = 0; index < count; index++)
        {
            int at = trianglesAt + 4 + index * 14;
            for (int k = 0; k < 6; k++) _triangles[index * 6 + k] = BinaryPrimitives.ReadInt16LittleEndian(configuration.AsSpan(at + k * 2));
            _materials[index] = configuration[at + 12]; _stamps[index] = configuration[at + 13];
        }
    }

    private (int X, int Y, int Z) Vertex(int triangle, int corner) { int v = _triangles[triangle * 6 + corner]; return (_vertices[v * 3], _vertices[v * 3 + 1], _vertices[v * 3 + 2]); }

    /// <summary>800ba8f4: the ground under (x, y, z) from the hint triangle; returns (triangle or -1, ground y). Without a
    /// triangle the height stays the given y.</summary>
    public (int Triangle, int Height) Ground(int x, int y, int z, int hint)
    {
        int triangle = Find(x, z, hint, 4);
        if (triangle < 0) triangle = Scan(x, z);
        if (triangle < 0 || Count == 0) return (triangle, y);
        return (triangle, Height(triangle, x, y, z));
    }

    /// <summary>800a5914: the triangle containing (x, z) found by walking at most <paramref name="depth"/> neighbours from the
    /// hint; the stamp advances after each walk (all stamps clear when it wraps to 0, then it is 1).</summary>
    public int Find(int x, int z, int hint, int depth)
    {
        if (Count == 0 || hint >= Count) return -1;
        int found = -1;
        for (int attempt = 0; attempt < depth; attempt++) { found = Walk(x, z, hint, depth); if (found >= 0) break; }
        _stamp++;
        if (_stamp == 0) { _stamp = 1; Array.Clear(_stamps); }
        return found;
    }

    /// <summary>800a5d54.</summary>
    private int Walk(int x, int z, int triangle, int depth)
    {
        if (triangle < 0) return -1;
        if (_stamps[triangle] != _stamp)
        {
            _stamps[triangle] = _stamp;
            if (Inside(triangle, x, z)) return triangle;
        }
        if (depth <= 0) return -1;
        for (int edge = 3; edge < 6; edge++) { int found = Walk(x, z, _triangles[triangle * 6 + edge], depth - 1); if (found >= 0) return found; }
        return -1;
    }

    /// <summary>800a579c: the first triangle containing (x, z).</summary>
    public int Scan(int x, int z) { for (int triangle = 0; triangle < Count; triangle++) if (Inside(triangle, x, z)) return triangle; return -1; }

    /// <summary>800a5a48: OuterProduct0 (8004a4d8) of each edge and the point (x, z only, components as s16); the y term
    /// D3*IR1 - D1*IR3 must not be negative for all three edges.</summary>
    private bool Inside(int triangle, int x, int z)
    {
        var (ax, _, az) = Vertex(triangle, 0); var (bx, _, bz) = Vertex(triangle, 1); var (cx, _, cz) = Vertex(triangle, 2);
        static int Edge(int fromX, int fromZ, int toX, int toZ, int px, int pz) => unchecked((int)((long)(short)(toZ - fromZ) * (short)(px - fromX) - (long)(short)(toX - fromX) * (short)(pz - fromZ)));
        if (Edge(ax, az, bx, bz, x, z) < 0) return false;
        if (Edge(bx, bz, cx, cz, x, z) < 0) return false;
        return Edge(cx, cz, ax, az, x, z) >= 0;
    }

    /// <summary>800a5be8: the plane height at (x, z): n1 = VectorNormal(b - a), n2 = VectorNormal(c - a), N = OP12(n1, n2);
    /// y = a.y + (-(x - a.x) * N.x - (z - a.z) * N.z) / N.y (0 when N.y is 0).</summary>
    /// <summary>800a5870(point, triangle): without a terrain or triangle the point keeps <paramref name="y"/>.</summary>
    public int PlaneHeight(int triangle, int x, int y, int z) => Count == 0 || triangle < 0 ? y : Height(triangle, x, y, z);

    private int Height(int triangle, int x, int y, int z)
    {
        var a = Vertex(triangle, 0); var b = Vertex(triangle, 1); var c = Vertex(triangle, 2);
        var n1 = VectorNormal(b.X - a.X, b.Y - a.Y, b.Z - a.Z); var n2 = VectorNormal(c.X - a.X, c.Y - a.Y, c.Z - a.Z);
        // OuterProduct12: D = n1 (s16), IR = n2 (s16); MAC = (D x IR) >> 12.
        int d1 = (short)n1.X, d2 = (short)n1.Y, d3 = (short)n1.Z, i1 = (short)n2.X, i2 = (short)n2.Y, i3 = (short)n2.Z;
        long nx = ((long)d2 * i3 - (long)d3 * i2) >> 12, ny = ((long)d3 * i1 - (long)d1 * i3) >> 12, nz = ((long)d1 * i2 - (long)d2 * i1) >> 12;
        if ((int)ny == 0) return 0;
        int numerator = unchecked(-((x - a.X) * (int)nx) - (z - a.Z) * (int)nz);
        return (short)(a.Y + numerator / (int)ny);
    }

    /// <summary>Kernel VectorNormal 80048d7c (body 80048dd8): the s16 components squared and summed, normalised through the
    /// inverse-root table as VectorNormalS does, stored as words.</summary>
    internal static (int X, int Y, int Z) VectorNormal(int x, int y, int z)
    {
        int sx = (short)x, sy = (short)y, sz = (short)z;
        int sum = checked(sx * sx + sy * sy + sz * sz);
        if (sum == 0) return (0, 0, 0);
        int even = BitOperations.LeadingZeroCount((uint)sum) & ~1, mantissa = even >= 24 ? sum << (even - 24) : sum >> (24 - even);
        int factor = Xeno.Battling.BattlingMath.InverseRootTable[mantissa - 64], shift = (31 - even) >> 1;
        return (sx * factor >> shift, sy * factor >> shift, sz * factor >> shift);
    }
}
