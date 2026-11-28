// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>The retail movie words (800c3a20 block, 800adb70.., 800b06a0) as retail_field_movie_cases.py writes them,
/// loaded into and compared with <see cref="FieldMovie"/>.</summary>
internal static class MovieWords
{
    public static void Load(FieldMovie movie, JsonElement e)
    {
        var block = Convert.FromHexString(e.GetProperty("block").GetString()!);
        short H(int offset) => BinaryPrimitives.ReadInt16LittleEndian(block.AsSpan(offset));
        movie.File = H(0x0); movie.X0 = H(0x2); movie.Y0 = H(0x4); movie.X1 = H(0x6); movie.Y1 = H(0x8); movie.Sector = (ushort)H(0xa);
        movie.FirstFrame = H(0xc); movie.LastFrame = H(0xe); movie.Mode = H(0x10); movie.Width = H(0x12); movie.Height = H(0x14);
        movie.Depth24 = H(0x16); movie.CueList = H(0x18); movie.Loop = H(0x1a);
        movie.Request = e.GetProperty("request").GetInt32(); movie.State = e.GetProperty("state").GetInt32(); movie.Started = e.GetProperty("started").GetInt32();
        movie.Flags = e.GetProperty("flags").GetInt32(); movie.StopRequests = e.GetProperty("stops").GetInt32(); movie.Frame = e.GetProperty("frame").GetInt32();
    }

    public static byte[] Block(FieldMovie movie)
    {
        var block = new byte[0x1c];
        short[] words = [movie.File, movie.X0, movie.Y0, movie.X1, movie.Y1, (short)movie.Sector, movie.FirstFrame, movie.LastFrame, movie.Mode, movie.Width, movie.Height, movie.Depth24, movie.CueList, movie.Loop];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(block.AsSpan(i * 2), words[i]);
        return block;
    }

    public static string? Diff(FieldMovie movie, JsonElement e)
    {
        var expected = Convert.FromHexString(e.GetProperty("block").GetString()!); var actual = Block(movie);
        for (int offset = 0; offset < expected.Length; offset += 2)
            if (expected[offset] != actual[offset] || expected[offset + 1] != actual[offset + 1])
                return $"800c3a{0x20 + offset:x2}: retail {BinaryPrimitives.ReadUInt16LittleEndian(expected.AsSpan(offset)):x4}, runtime {BinaryPrimitives.ReadUInt16LittleEndian(actual.AsSpan(offset)):x4}";
        var words = (e.GetProperty("request").GetInt32(), e.GetProperty("state").GetInt32(), e.GetProperty("started").GetInt32(), e.GetProperty("flags").GetInt32(), e.GetProperty("stops").GetInt32(), e.GetProperty("frame").GetInt32());
        var mine = (movie.Request, movie.State, movie.Started, movie.Flags, movie.StopRequests, movie.Frame);
        return words == mine ? null : $"words (request, state, started, flags, stops, frame) retail {words}, runtime {mine}";
    }
}
