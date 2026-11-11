using System;
using System.Buffers.Binary;
using System.IO;
using Xeno.Disc;

namespace Xeno.Decoders.Tests;

/// <summary>
/// TEMPORARY private adapter (lane decode3d owns the texture/VRAM loader): the field VRAM a sheet-picture sprite bank reads,
/// built as retail 800776fc..80077754 (eight shared TIMs, rows 800adc44) then the field's texture file (directory 4,
/// entry 183 + field*2: 0x1200/0x1201 sector-aligned uploads). Replace with decode3d's loader when it lands.
/// </summary>
public static class FieldVramAdapter
{
    private static readonly (int X, int Y, int ClutX, int ClutY, int ClutWidth, int ClutHeight)[] Shared =
        [(672,448,0,251,0,0),(640,480,256,243,16,1),(668,448,256,245,0,0),(640,448,256,242,0,0),(640,496,256,244,16,1),(960,320,256,247,16,1),(664,448,256,246,16,1),(648,448,256,246,16,1)];

    public static VramWords Load(XenoDisc disc, int field)
    {
        var vram = new VramWords();
        var common = disc.DirectoryFile(4, 0xa7 - 2);
        for (int index = 0; index < Shared.Length; index++)
        {
            var (ix, iy, cx, cy, cw, ch) = Shared[index];
            int at = (int)U32(common, 4 + index * 4);
            if (U32(common, at) != 16) throw new InvalidDataException("Invalid shared field TIM.");
            uint flags = U32(common, at + 4); int offset = at + 8;
            foreach (bool palette in (flags & 8) != 0 ? new[] { true, false } : new[] { false })
            {
                int size = (int)U32(common, offset), width = U16(common, offset + 8), height = U16(common, offset + 10);
                int stored = width * height;
                int x = palette ? cx : ix, y = palette ? cy : iy;
                if (palette) { width = cw != 0 ? cw : width; height = ch != 0 ? ch : height; }
                if (width * height > stored) throw new InvalidDataException("Invalid shared field texture bounds.");
                vram.Upload(x, y, width, height, common.AsSpan(offset + 12));
                offset += size;
            }
        }
        var data = disc.DirectoryFile(4, 183 + field * 2);
        int cursor = 0;
        while (cursor + 28 <= data.Length)
        {
            int kind = U16(data, cursor), x = U16(data, cursor + 4), y = U16(data, cursor + 6), mx = U16(data, cursor + 8), my = U16(data, cursor + 10), width = U16(data, cursor + 12), height = U16(data, cursor + 14);
            int chunks = U16(data, cursor + 18);
            if (width == 0 || height == 0) break;
            if (kind is not (0x1200 or 0x1201) || width > 1024 || height > 1024 || chunks > 1024) throw new InvalidDataException($"Unrecognized field texture upload at 0x{cursor:x}.");
            var heights = new int[chunks]; for (int chunk = 0; chunk < chunks; chunk++) heights[chunk] = U16(data, cursor + 28 + chunk * 2);
            cursor += (28 + chunks * 2 + 2047) & ~2047;
            foreach (int rows in heights)
            {
                if (rows > height || width * rows * 2 > 2048) throw new InvalidDataException("Field texture upload out of bounds.");
                vram.Upload(x + mx, y + my, width, rows, data.AsSpan(cursor));
                y += rows; cursor += (width * rows * 2 + 2047) & ~2047;
            }
        }
        return vram;
    }

    private static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
    private static ushort U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
}
