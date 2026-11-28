// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>`entry --cases=FILE`: the entrance placement 8009fa54 (retail_entry_cases.py) against the row the port reads
/// (FieldSceneSource.Entrances over a script holding the case's table) and <see cref="FieldEntranceView"/>: the placed x / z,
/// the walk layer, the camera heading words 800af9e6 / 800afa0c / 800af9f0 and the facing +0x104 / +0x106 / +0x108.</summary>
internal static class EntryCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
        int cases = 0, failed = 0, variable = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            cases++;
            byte[] table = Convert.FromHexString(item.GetProperty("table").GetString()!);
            var script = new byte[0x84 + 64 + table.Length];
            BitConverter.TryWriteBytes(script.AsSpan(0x80), 1);
            BitConverter.TryWriteBytes(script.AsSpan(0x84), (ushort)table.Length);
            table.CopyTo(script, 0x84 + 64);
            var rows = Xeno.Disc.FieldSceneSource.Entrances(script);
            var row = rows[item.GetProperty("entry").GetInt32()];
            int var6 = item.GetProperty("var6").GetInt32(), var8 = item.GetProperty("var8").GetInt32();
            bool u6 = item.GetProperty("unsigned6").GetInt32() != 0, u8 = item.GetProperty("unsigned8").GetInt32() != 0;
            int Read(int v) => v == 6 ? (u6 ? (ushort)var6 : var6) : v == 8 ? (u8 ? (ushort)var8 : var8) : throw new InvalidOperationException($"8009fa54 reads variable {v}");
            if (row.Camera == 0xff || row.Facing == 0xff) variable++;
            int heading = FieldEntranceView.Heading(row.Camera, Read); ushort facing = FieldEntranceView.Facing(row.Facing, Read);
            var place = item.GetProperty("place");
            string got = $"place {(uint)row.X:x},{(uint)row.Z:x} layer {row.Layer} heading {heading & 0xffff:x} goal {(uint)heading:x} fixed {(uint)(heading << 16):x} facing {facing:x} {facing:x} {facing:x}";
            string expected = $"place {place[0][0].GetUInt32():x},{place[0][1].GetUInt32():x} layer {item.GetProperty("layer").GetInt32()} heading {item.GetProperty("heading").GetInt32():x} goal {item.GetProperty("goal").GetUInt32():x} fixed {item.GetProperty("fixed").GetUInt32():x} facing {item.GetProperty("facing")[0].GetInt32():x} {item.GetProperty("facing")[1].GetInt32():x} {item.GetProperty("facing")[2].GetInt32():x}";
            if (place.GetArrayLength() != 1) expected += $" ({place.GetArrayLength()} placements)";
            if (got != expected && failed++ < 5) Console.WriteLine($"ENTRY {cases}: {got} != retail {expected}");
        }
        Console.WriteLine($"retail entry cases: {cases - failed} match, {failed} differ ({variable} read a variable)");
        return failed == 0 && cases > 0 ? 0 : 1;
    }
}
