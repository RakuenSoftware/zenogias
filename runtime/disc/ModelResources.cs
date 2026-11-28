// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>
/// The one "u32 count, u32 offsets[count]" container reader, used by Gear rigs (directory 4), battle arenas (directory 15),
/// field archive tables (images, models, sprite banks, sprite pages), sprite and text bundles and the world map's texture
/// lists. Offsets are relative to the container; a zero offset is an empty slot.
/// </summary>
public static class ResourceContainer
{
    /// <summary>The offsets, checked to lie after the offset table and inside the container (zero = empty slot).</summary>
    public static int[] Offsets(byte[] data, int minCount = 1, int maxCount = 255, bool ascending = true)
    {
        if (data.Length < 4) throw new InvalidDataException("Resource container has no count.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count < minCount || count > maxCount || 4L + count * 4L > data.Length) throw new InvalidDataException($"Resource container count {count} is invalid for {data.Length} bytes.");
        var offsets = new int[count]; int previous = 0;
        for (int index = 0; index < count; index++)
        {
            offsets[index] = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4 + index * 4));
            if (offsets[index] != 0 && (offsets[index] < 4 + count * 4 || offsets[index] > data.Length)) throw new InvalidDataException($"Resource container part {index} starts at 0x{offsets[index]:x}, outside {data.Length} bytes.");
            if (ascending && offsets[index] != 0) { if (offsets[index] < previous) throw new InvalidDataException("Resource container offsets are not ascending."); previous = offsets[index]; }
        }
        return offsets;
    }

    /// <summary>Part <paramref name="index"/> the way retail reaches it through its relocated pointer (8003342c): the bytes
    /// from its offset to the next larger offset (or the end), so a repeated offset names the same data as the slots that
    /// share it. Null for an index past the count or a zero offset.</summary>
    public static byte[]? At(byte[] data, int index, bool ascending = true)
    {
        var offsets = Offsets(data, 1, 255, ascending);
        if ((uint)index >= (uint)offsets.Length || offsets[index] == 0) return null;
        int start = offsets[index], end = data.Length;
        foreach (int other in offsets) if (other > start && other < end) end = other;
        return data[start..end];
    }

    /// <summary>The parts. Gear resources and arenas: 1..255 parts with ascending offsets (the defaults).</summary>
    public static byte[][] Split(byte[] data, int minCount = 1, int maxCount = 255, bool ascending = true)
    {
        var offsets = Offsets(data, minCount, maxCount, ascending);
        var parts = new byte[offsets.Length][];
        for (int index = 0; index < offsets.Length; index++)
        {
            int start = offsets[index];
            if (start == 0) { parts[index] = []; continue; }
            int end = data.Length;
            // Ascending containers: a part ends at the next non-zero offset, so a repeated offset keeps an empty slot
            // before the next resource (battle and field pose tables). Unordered tables: at the next higher offset.
            if (ascending) { for (int next = index + 1; next < offsets.Length; next++) if (offsets[next] != 0) { end = offsets[next]; break; } }
            else foreach (int other in offsets) if (other > start && other < end) end = other;
            parts[index] = data[start..end];
        }
        return parts;
    }
}

/// <summary>
/// The texture part of a model resource (rig or arena part 0), in whichever of its three forms: a 0x1200/0x1201 texture
/// stream (as a field's), a container of TIMs uploaded at their own rectangles, or a list of 0x1100/0x1101 uploads
/// (u32 kind, x, y, dx, dy, width, height, words). With <paramref name="relocate"/> (rig config flag 4 clear) the
/// list's pixel uploads go to (576,256) and its CLUT uploads to (0,252), and the model's pages are moved there
/// (<see cref="RelocatePage"/>).
/// </summary>
public static class ModelTextures
{
    public static void Upload(PsxVram vram, byte[] data, bool relocate)
    {
        if (data.Length >= 2 && BinaryPrimitives.ReadUInt16LittleEndian(data) is 0x1200 or 0x1201) { FieldVram.UploadStream(vram, data); return; }
        if (data.Length < 4) throw new InvalidDataException("Model texture part has no count.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(data);
        int first = count != 0 && data.Length >= 8 ? BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) : data.Length;
        bool tims = first >= 0 && first + 8 <= data.Length && BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(first)) == 0x10;
        if (tims)
        {
            if (relocate) throw new InvalidDataException("A TIM texture container cannot be relocated: its TIMs carry their own VRAM rectangles.");
            foreach (var blob in ResourceContainer.Split(data)) vram.Upload(PsxTim.Read(blob));
            return;
        }
        int offset = 4 + count * 4;
        for (int index = 0; index < count; index++)
        {
            if (offset + 16 > data.Length) throw new InvalidDataException($"Model texture upload {index} header is truncated.");
            uint kind = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
            int x = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 4)), y = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 6));
            int dx = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 8)), dy = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 10));
            int width = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 12)), height = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 14));
            if (kind is not (0x1100 or 0x1101)) throw new InvalidDataException($"Model texture upload {index} kind {kind:#x} is not 0x1100/0x1101.");
            if (relocate) (x, y) = kind == 0x1100 ? (576, 256) : (0, 252);
            vram.Write(x + dx, y + dy, width, height, data.AsSpan(offset + 16));
            offset += 16 + width * height * 2;
        }
    }

    /// <summary>A relocated rig's draw-mode page moves to page 25 (576,256) and its CLUT to row 252.</summary>
    public static (int Status, int Clut) RelocatePage(int status, int clut) => ((status & ~31) | 25, (clut & 15) | 252 * 64);
}
