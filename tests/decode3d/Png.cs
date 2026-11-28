// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using Xeno.Disc;

namespace Xeno.Tests.Decode3d;

/// <summary>Minimal RGBA PNG writer for check outputs.</summary>
internal static class Png
{
    private static readonly uint[] Table = MakeTable();
    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320u ^ (c >> 1) : c >> 1; table[n] = c; }
        return table;
    }
    private static uint Crc(ReadOnlySpan<byte> data) { uint c = 0xffffffff; foreach (byte b in data) c = Table[(c ^ b) & 0xff] ^ (c >> 8); return c ^ 0xffffffff; }

    public static void Write(string path, RgbaImage image)
    {
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
        void Chunk(string type, ReadOnlySpan<byte> data)
        {
            Span<byte> length = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(length, data.Length); file.Write(length);
            var body = new byte[4 + data.Length]; System.Text.Encoding.ASCII.GetBytes(type, body); data.CopyTo(body.AsSpan(4)); file.Write(body);
            Span<byte> crc = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(body)); file.Write(crc);
        }
        var header = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(header, image.Width); BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), image.Height); header[8] = 8; header[9] = 6;
        Chunk("IHDR", header);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
            for (int row = 0; row < image.Height; row++) { z.WriteByte(0); z.Write(image.Pixels, row * image.Width * 4, image.Width * 4); }
        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", []);
    }
}
