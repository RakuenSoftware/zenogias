using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>
/// The resource container that Gear rigs (directory 4) and battle arenas (directory 15) use: u32 count, then u32
/// offsets; a zero offset is an empty slot, and each part runs to the next non-zero offset (or the end).
/// </summary>
public static class ResourceContainer
{
    public static byte[][] Split(byte[] data)
    {
        if (data.Length < 4) throw new InvalidDataException("Resource container has no count.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count is <= 0 or >= 256 || 4 + count * 4 > data.Length) throw new InvalidDataException($"Resource container count {count} is invalid for {data.Length} bytes.");
        var offsets = new int[count]; int previous = 0;
        for (int index = 0; index < count; index++)
        {
            offsets[index] = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4 + index * 4));
            if (offsets[index] != 0 && (offsets[index] < 4 + count * 4 || offsets[index] > data.Length)) throw new InvalidDataException($"Resource container part {index} starts at {offsets[index]:#x}, outside {data.Length} bytes.");
            if (offsets[index] != 0) { if (offsets[index] < previous) throw new InvalidDataException("Resource container offsets are not ascending."); previous = offsets[index]; }
        }
        var parts = new byte[count][];
        for (int index = 0; index < count; index++)
        {
            if (offsets[index] == 0) { parts[index] = []; continue; }
            int end = data.Length;
            for (int next = index + 1; next < count; next++) if (offsets[next] != 0) { end = offsets[next]; break; }
            parts[index] = data[offsets[index]..end];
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
