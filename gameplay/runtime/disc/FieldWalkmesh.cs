// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;

namespace Xeno.Disc;

/// <summary>One walkmesh triangle (14 bytes): vertex indices, the neighbour across each edge (-1 none), material, flags.</summary>
public readonly record struct WalkmeshTriangle(short A, short B, short C, short AB, short BC, short CA, byte Material, byte Flags, uint MaterialFlags)
{
    /// <summary>Material bit 0x800000: a body on layer 0 stops at the triangle (8007c9ec).</summary>
    public bool Walkable => (MaterialFlags & 0x800000) == 0;
    /// <summary>Bits 5-7: movement classes the triangle blocks.</summary>
    public int BlockedClasses => (int)(MaterialFlags >> 5 & 7);
    /// <summary>Bits 3-4: jump classes the triangle blocks.</summary>
    public int JumpBlockedClasses => (int)(MaterialFlags >> 3 & 3);
    /// <summary>Bit 0x400000: steep (jump uphill, slide at 12 units a frame, 80082620).</summary>
    public bool Steep => (MaterialFlags & 0x400000) != 0;
    /// <summary>Bit 0x20000: slip (slide at 6 units a frame, 80082620).</summary>
    public bool Slip => (MaterialFlags & 0x20000) != 0;
    /// <summary>Bits 0x8000 (grounded) / 0x4000 (airborne): the triangle pushes a body (800826cc -> 8007b614).</summary>
    public bool Pushes => (MaterialFlags & 0xc000) != 0;
    /// <summary>Push speed index (bits 9-10): 4 &lt;&lt; index source units per 30 Hz frame (800adfc4).</summary>
    public int PushSpeed => 4 << (int)(MaterialFlags >> 9 & 3);
    /// <summary>Push direction (bits 11-13): 12-bit heading (index * 0x200 + 0xc00) &amp; 0xfff (800adfa8).</summary>
    public int PushHeading => (int)(((MaterialFlags >> 11 & 7) * 0x200 + 0xc00) & 0xfff);
}

public sealed class WalkmeshLayer
{
    public required WalkmeshTriangle[] Triangles { get; init; }
    /// <summary>Source (x, y, z) per vertex, retail units (64 = one engine unit), y down.</summary>
    public required short[] Vertices { get; init; }
    public int VertexCount => Vertices.Length / 3;

    /// <summary>8007b07c's plane normal of a triangle (what 8007b1c4 hands back and 800815f0 / 8009e574 keep in script entity
    /// +0x50..+0x58): OuterProduct12 (8004a480) of VectorNormal (80048d7c) of B - A and of C - A.</summary>
    public (int X, int Y, int Z) Normal(int triangle) { var t = Triangles[triangle]; return PlaneNormal(Vertices, t.A, t.B, t.C); }

    /// <summary>8007b07c's plane normal of the triangle (a, b, c) of a vertex array (s16 x, y, z per vertex):
    /// OuterProduct12 (8004a480) of VectorNormal (80048d7c) of B - A and of C - A. One implementation for the walk layers and
    /// the model surfaces (80083288).</summary>
    public static (int X, int Y, int Z) PlaneNormal(short[] vertices, int a, int b, int c)
    {
        Xeno.Battling.BattlingVector Edge(int to)
        {
            Xeno.Battling.BattlingMath.Normalize(vertices[to * 3] - vertices[a * 3], vertices[to * 3 + 1] - vertices[a * 3 + 1], vertices[to * 3 + 2] - vertices[a * 3 + 2], out var n);
            return new(n.X, n.Y, n.Z);
        }
        var normal = Xeno.Battling.BattlingMath.OuterProduct12(Edge(b), Edge(c));
        return (normal.X, normal.Y, normal.Z);
    }

    /// <summary>A vertex's x and z packed as the walkmesh routines hand them to NCLIP: (x &lt;&lt; 16) + z (a negative z
    /// borrows from x's half).</summary>
    public int Packed(int vertex) => Pack(Vertices[vertex * 3], Vertices[vertex * 3 + 2]);
    public static int Pack(int x, int z) => unchecked((x << 16) + z);

    /// <summary>
    /// 8007b1c4(x, z, layer, &amp;point, &amp;normal): the first triangle whose three NCLIPs (A, B, P), (B, C, P), (C, A, P) of
    /// the packed points are not negative; <paramref name="height"/> is 8007b07c's height there. -1 when there is none
    /// (retail then returns 0 with the point and normal zeroed).
    /// </summary>
    public int Surface(int x, int z, out int height)
    {
        int point = Pack(x, z);
        for (int index = 0; index < Triangles.Length; index++)
        {
            var t = Triangles[index]; int a = Packed(t.A), b = Packed(t.B), c = Packed(t.C);
            if (Xeno.Battling.BattlingMath.NormalClip(a, b, point) < 0 || Xeno.Battling.BattlingMath.NormalClip(b, c, point) < 0 || Xeno.Battling.BattlingMath.NormalClip(c, a, point) < 0) continue;
            height = Height(index, x, z); return index;
        }
        height = 0; return -1;
    }

    /// <summary>8007b07c: the height of the triangle's plane at (x, z) (s16 x and z): with the plane normal n
    /// (<see cref="Normal"/>), A.y + (-(n.x * (x - A.x)) - n.z * (z - A.z)) / n.y in 32-bit products and a truncating
    /// division, kept to 16 bits; 0 when n.y is 0.</summary>
    public int Height(int triangle, int x, int z) { var t = Triangles[triangle]; return PlaneHeight(Vertices, t.A, t.B, t.C, x, z); }

    /// <summary>8007b07c on the triangle (a, b, c) of a vertex array: the plane's height at (x, z) (<see cref="Height"/>).</summary>
    public static int PlaneHeight(short[] vertices, int a, int b, int c, int x, int z)
    {
        var n = PlaneNormal(vertices, a, b, c);
        if (n.Y == 0) return 0;
        int ax = vertices[a * 3], ay = vertices[a * 3 + 1], az = vertices[a * 3 + 2];
        int sum = unchecked(-(n.X * ((short)x - ax)) - n.Z * ((short)z - az));
        return (short)(ay + (sum == int.MinValue && n.Y == -1 ? sum : sum / n.Y));
    }
}

/// <summary>
/// Field archive section 1 (read at 80071198..80071280): u32 layer count (at most 4), u32 triangle bytes per layer,
/// u32 material table offset at +20, then (triangles, vertices) offset pairs at +24. Vertices are 8 bytes (3 x s16, pad);
/// the table holds as many as the triangles index. One reader for every field.
/// </summary>
public sealed class FieldWalkmesh
{
    public const int MaxLayers = 4, TriangleSize = 14, VertexSize = 8;
    public WalkmeshLayer[] Layers { get; }
    public uint[] Materials { get; }

    public FieldWalkmesh(byte[] data)
    {
        if (data.Length < 24) throw new InvalidDataException("Walkmesh: header shorter than 24 bytes.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count is < 0 or > MaxLayers) throw new InvalidDataException($"Walkmesh: {count} layers (at most {MaxLayers}).");
        int materials = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(20));
        if (materials < 0 || materials > data.Length) throw new InvalidDataException($"Walkmesh: material table at {materials:#x} is outside the section.");
        Layers = new WalkmeshLayer[count];
        int highestMaterial = -1;
        for (int layer = 0; layer < count; layer++)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4 + layer * 4));
            if (24 + layer * 8 + 8 > data.Length) throw new InvalidDataException($"Walkmesh: layer {layer} offsets are outside the section.");
            int triangles = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(24 + layer * 8)), vertices = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(28 + layer * 8));
            if (size < 0 || triangles < 0 || triangles + size / TriangleSize * TriangleSize > data.Length) throw new InvalidDataException($"Walkmesh: layer {layer} triangles ({size} bytes at {triangles:#x}) leave the section.");
            var faces = new WalkmeshTriangle[size / TriangleSize]; int maximum = -1;
            for (int index = 0; index < faces.Length; index++)
            {
                int row = triangles + index * TriangleSize;
                short S(int at) => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(row + at));
                byte material = data[row + 12];
                int materialAt = materials + material * 4;
                if (materialAt + 4 > data.Length) throw new InvalidDataException($"Walkmesh: layer {layer} triangle {index} material {material} is outside the section.");
                faces[index] = new(S(0), S(2), S(4), S(6), S(8), S(10), material, data[row + 13], BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(materialAt)));
                if (faces[index].A < 0 || faces[index].B < 0 || faces[index].C < 0) throw new InvalidDataException($"Walkmesh: layer {layer} triangle {index} has a negative vertex index.");
                foreach (short neighbour in new[] { faces[index].AB, faces[index].BC, faces[index].CA })
                    if (neighbour < -1 || neighbour >= faces.Length) throw new InvalidDataException($"Walkmesh: layer {layer} triangle {index} neighbour {neighbour} is outside the layer's {faces.Length} triangles.");
                maximum = Math.Max(maximum, Math.Max(faces[index].A, Math.Max(faces[index].B, faces[index].C)));
                highestMaterial = Math.Max(highestMaterial, material);
            }
            if (vertices < 0 || vertices + (maximum + 1) * VertexSize > data.Length) throw new InvalidDataException($"Walkmesh: layer {layer} vertex table ({maximum + 1} vertices at {vertices:#x}) leaves the section.");
            var points = new short[(maximum + 1) * 3];
            for (int index = 0; index <= maximum; index++)
                for (int axis = 0; axis < 3; axis++) points[index * 3 + axis] = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(vertices + index * VertexSize + axis * 2));
            Layers[layer] = new() { Triangles = faces, Vertices = points };
        }
        // The table runs from +20's offset to the section's end (0x400 bytes, 256 words, in all but 14 archives, which keep
        // 0x280): retail indexes it by a byte (80080968, the 80 writer 800924d4) without a bound, so every word in it is
        // addressable, whether a triangle uses it or not.
        Materials = new uint[Math.Max(highestMaterial + 1, Math.Min(256, (data.Length - materials) / 4))];
        for (int index = 0; index < Materials.Length; index++) Materials[index] = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(materials + index * 4));
    }
}
