// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>One drawn primitive of a field model block, as the kernel's mesh records build it.</summary>
public readonly record struct FieldPrimitive(
    int MeshType, int Corners, bool Textured, bool SemiTransparent, bool Gouraud, bool RawTexture, bool Environment,
    ushort I0, ushort I1, ushort I2, ushort I3, byte U0, byte V0, byte U1, byte V1, byte U2, byte V2, byte U3, byte V3,
    int TexturePage, int Clut, uint Command)
{
    /// <summary>Original packet primitive index, when this record came from a TMD; otherwise no packet-colour source.</summary>
    public int PacketIndex { get; init; } = -1;
    public ushort Index(int corner) => corner switch { 0 => I0, 1 => I1, 2 => I2, _ => I3 };
    public (byte U, byte V) Uv(int corner) => corner switch { 0 => (U0, V0), 1 => (U1, V1), 2 => (U2, V2), _ => (U3, V3) };
}

/// <summary>A morph target: (vertex, x, y, z) displacements in source units.</summary>
public sealed record FieldMorph(int[] VertexIndices, short[] Offsets);

public sealed class FieldModelBlock
{
    public required ushort Flags { get; init; }
    /// <summary>Source (x, y, z) per vertex, y down, 64 units per engine unit.</summary>
    public required short[] Vertices { get; init; }
    /// <summary>Per-vertex normals (x, y, z, 4096 = 1) when the block stores them apart from its vertices; else empty.</summary>
    public required short[] Normals { get; init; }
    public required bool SeparateNormals { get; init; }
    public required FieldMorph[] Morphs { get; init; }
    public required FieldPrimitive[] Primitives { get; init; }
    /// <summary>Header +0x20 / +0x28 (x, y, z s16 each): the block's least and greatest corner, as the column setup
    /// 800aa9dc reads them for the object pass's screen test 800aaa74.</summary>
    public (short X, short Y, short Z) BoundMin { get; init; }
    public (short X, short Y, short Z) BoundMax { get; init; }
    public int VertexCount => Vertices.Length / 3;
}

public sealed class FieldModel
{
    public required FieldModelBlock[] Blocks { get; init; }
}

/// <summary>
/// Xenogears' field/sprite model format (archive section 2; drawn by 8002c3e8). A model holds u32 block count, then
/// 0x38-byte block headers from +0x10: flags, vertex count, primitive count, mesh count (u16), then vertex, normal,
/// mesh and command offsets and a morph table offset at +0x1c (u32, relative to the model). Mesh records are
/// (type u8, pad, count u16); the type indexes the kernel's 17 forty-byte records at 8004fe50 (8002c7d0, 8002ca58).
/// Every primitive takes 8 index bytes; ordinary records also read one command word (GPU code in bits 24-31, state
/// words c4 = draw-mode page and c8 = CLUT apart), textured ones their UVs after it. Record 0x10 is environment-mapped:
/// 8002dafc builds POLY_FT3 code 0x25 on page 0x8a with CLUT 0x7800 and never reads a command word.
/// One decoder for every field model and every standalone sprite-model block.
/// </summary>
public static class FieldModelDecoder
{
    public const int MaxMeshType = 0x10, EnvironmentMesh = 0x10, BlockHeader = 0x38;

    /// <summary>Section 2: u32 count, u32 offsets; model i spans to model i+1 (or the section end).</summary>
    public static FieldModel[] DecodeSet(byte[] section)
    {
        if (section.Length < 4) throw new InvalidDataException("Model section has no count.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(section);
        if (count < 0 || 4 + count * 4 > section.Length) throw new InvalidDataException($"Model section count {count} does not fit {section.Length} bytes.");
        var offsets = new int[count + 1];
        for (int index = 0; index < count; index++) offsets[index] = BinaryPrimitives.ReadInt32LittleEndian(section.AsSpan(4 + index * 4));
        offsets[count] = section.Length;
        var models = new FieldModel[count];
        for (int index = 0; index < count; index++)
        {
            if (offsets[index] < 4 + count * 4 || offsets[index + 1] < offsets[index] || offsets[index + 1] > section.Length) throw new InvalidDataException($"Model {index} spans {offsets[index]:#x}..{offsets[index + 1]:#x}, outside its section.");
            try { models[index] = Decode(section[offsets[index]..offsets[index + 1]]); }
            catch (InvalidDataException error) { throw new InvalidDataException($"Model {index}: {error.Message}", error); }
        }
        return models;
    }

    /// <summary>A model (u32 block count, headers from +0x10), or with <paramref name="singleBlock"/> one block at +0.</summary>
    public static FieldModel Decode(byte[] data, bool singleBlock = false)
    {
        if (data.Length < 4) throw new InvalidDataException("Model has no block count.");
        int count = singleBlock ? 1 : BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count < 0 || (singleBlock ? BlockHeader : 0x10 + count * BlockHeader) > data.Length) throw new InvalidDataException($"Model block count {count} does not fit {data.Length} bytes.");
        var blocks = new FieldModelBlock[count];
        for (int index = 0; index < count; index++)
        {
            try { blocks[index] = DecodeBlock(data, singleBlock ? 0 : 0x10 + index * BlockHeader); }
            catch (InvalidDataException error) { throw new InvalidDataException($"block {index}: {error.Message}", error); }
        }
        return new() { Blocks = blocks };
    }

    private static FieldModelBlock DecodeBlock(byte[] data, int header)
    {
        ushort U16(int at) => at + 2 <= data.Length && at >= 0 ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at)) : throw new InvalidDataException($"read at {at:#x} leaves the {data.Length}-byte model.");
        uint U32(int at) => at + 4 <= data.Length && at >= 0 ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at)) : throw new InvalidDataException($"read at {at:#x} leaves the {data.Length}-byte model.");
        short S16(int at) => unchecked((short)U16(at));
        ushort flags = U16(header); int vertexCount = U16(header + 2), primitiveCount = U16(header + 4), meshCount = U16(header + 6);
        int verticesAt = (int)U32(header + 8), normalsAt = (int)U32(header + 12), meshAt = (int)U32(header + 16), commandsAt = (int)U32(header + 20), morphsAt = (int)U32(header + 0x1c);
        var vertices = new short[vertexCount * 3];
        for (int index = 0; index < vertexCount; index++) for (int axis = 0; axis < 3; axis++) vertices[index * 3 + axis] = S16(verticesAt + index * 8 + axis * 2);
        var morphs = new List<FieldMorph>();
        if (morphsAt != 0)
        {
            int shapes = (int)U32(morphsAt);
            if (shapes > 64) throw new InvalidDataException($"morph table lists {shapes} shapes.");
            for (int shape = 0; shape < shapes; shape++)
            {
                int amount = (int)U32(morphsAt + 4 + shape * 12), at = (int)U32(morphsAt + 8 + shape * 12);
                if (amount > 65535) throw new InvalidDataException($"morph {shape} lists {amount} vertices.");
                var targets = new int[amount]; var offsets = new short[amount * 3];
                for (int entry = 0; entry < amount; entry++)
                {
                    for (int axis = 0; axis < 3; axis++) offsets[entry * 3 + axis] = S16(at + entry * 8 + axis * 2);
                    targets[entry] = U16(at + entry * 8 + 6);
                    if (targets[entry] >= vertexCount) throw new InvalidDataException($"morph {shape} moves vertex {targets[entry]} of {vertexCount}.");
                }
                morphs.Add(new(targets, offsets));
            }
        }
        bool separateNormals = normalsAt != verticesAt;
        var primitives = new List<FieldPrimitive>(primitiveCount);
        int mp = meshAt, dp = commandsAt, remaining = 0, meshType = 0, page = 0, clut = 0, maxNormal = -1;
        while (remaining != 0 || meshCount != 0)
        {
            if (remaining == 0)
            {
                meshType = data.Length > mp && mp >= 0 ? data[mp] : throw new InvalidDataException($"mesh record at {mp:#x} leaves the model.");
                remaining = U16(mp + 2); mp += 4; meshCount--;
                if (meshType > MaxMeshType) throw new InvalidDataException($"mesh record type {meshType:#x} is beyond the kernel's 17 records (8004fe50).");
                continue;
            }
            if (meshType == EnvironmentMesh)
            {
                ushort a = U16(mp), b = U16(mp + 2), c = U16(mp + 4); mp += 8; remaining--;
                if (a >= vertexCount || b >= vertexCount || c >= vertexCount) throw new InvalidDataException($"environment primitive vertex index beyond {vertexCount}.");
                maxNormal = Math.Max(maxNormal, Math.Max(a, Math.Max(b, c)));
                // 8002dafc: code 0x25 (textured, unmodulated), GetTPage(1,0,0x280,0) = 0x8a, GetClut(0,0x1e0) = 0x7800.
                primitives.Add(new(meshType, 3, true, false, false, true, true, a, b, c, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x8a, 0x7800, 0x25000000));
                continue;
            }
            uint command = U32(dp); dp += 4;
            int code = (int)(command >> 24), kind = code & ~(16 | 2 | 1);
            if (kind == 0xc4) { page = (int)(command & 0xffff); continue; }
            if (kind == 0xc8) { clut = (int)(command & 0xffff); continue; }
            if (kind is not (0x20 or 0x24 or 0x28 or 0x2c)) throw new InvalidDataException($"mesh type {meshType:#x} command word {command:#010x}: GPU code {code:#04x} is not a polygon (0x20-0x3f) or a c4/c8 state word.");
            bool quad = (kind & 8) != 0, textured = (kind & 4) != 0; int corners = quad ? 4 : 3;
            ushort i0 = U16(mp), i1 = U16(mp + 2), i2 = U16(mp + 4), i3 = U16(mp + 6); mp += 8; remaining--;
            if (i0 >= vertexCount || i1 >= vertexCount || i2 >= vertexCount || quad && i3 >= vertexCount) throw new InvalidDataException($"primitive {primitives.Count} vertex index beyond {vertexCount}.");
            // Gouraud records (2, 3, 6, 7, 0xa, 0xb, 0xe, 0xf) are lit from the vertex normals when built (8002d6ac..).
            if ((flags & 0x10) != 0 && separateNormals || (meshType & 2) != 0) maxNormal = Math.Max(maxNormal, Math.Max(Math.Max(i0, i1), Math.Max(i2, quad ? i3 : (ushort)0)));
            byte[] uv = new byte[8];
            if (textured)
            {
                if (dp < 0 || dp + (quad ? 8 : 4) > data.Length) throw new InvalidDataException($"UV words at {dp:#x} leave the model.");
                if (quad) { data.AsSpan(dp, 8).CopyTo(uv); dp += 8; }
                else { data.AsSpan(dp, 4).CopyTo(uv); uv[4] = (byte)command; uv[5] = (byte)(command >> 8); dp += 4; }
            }
            primitives.Add(new(meshType, corners, textured, (code & 2) != 0, (code & 16) != 0, (code & 1) != 0, false, i0, i1, i2, quad ? i3 : (ushort)0,
                uv[0], uv[1], uv[2], uv[3], uv[4], uv[5], uv[6], uv[7], page, clut, command));
        }
        if (primitives.Count != primitiveCount) throw new InvalidDataException($"mesh records hold {primitives.Count} primitives; the header says {primitiveCount}.");
        var normals = new short[(maxNormal + 1) * 3];
        for (int index = 0; index <= maxNormal; index++) for (int axis = 0; axis < 3; axis++) normals[index * 3 + axis] = S16(normalsAt + index * 8 + axis * 2);
        return new() { Flags = flags, Vertices = vertices, Normals = normals, SeparateNormals = separateNormals, Morphs = morphs.ToArray(), Primitives = primitives.ToArray(),
            BoundMin = (S16(header + 0x20), S16(header + 0x22), S16(header + 0x24)), BoundMax = (S16(header + 0x28), S16(header + 0x2a), S16(header + 0x2c)) };
    }
}
