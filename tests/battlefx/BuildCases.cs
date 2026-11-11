using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Tests.BattleFx;

/// <summary>`buildcases FILE`: each retail case (retail/retail_frame_build_cases.py: the kernel frame build 8001dae8 in the
/// MIPS sandbox) run through <see cref="SpriteBank.BuildParts"/>: the parts buffer, +36 / +38, the part count (+40 bits
/// 2..7), and the VRAM writes (place, size, words) in the order the queue applies them must match.</summary>
internal static class BuildCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var banks = document.RootElement.GetProperty("banks").EnumerateObject().ToDictionary(p => p.Name, p => new SpriteBank(Convert.FromHexString(p.Value.GetString()!)));
        int total = 0, failed = 0, uploads = 0, parts = 0;
        foreach (var item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            total++;
            var bank = banks[item.GetProperty("set").GetString()!];
            var buffer = Convert.FromHexString(item.GetProperty("parts").GetString()!);
            (int, int) Pair(string name) { var a = item.GetProperty(name); return (a[0].GetInt32(), a[1].GetInt32()); }
            Dictionary<int, (int X, int Y)>? pages = null;
            if (item.GetProperty("pages").ValueKind == JsonValueKind.Array) { pages = new(); int k = 0; foreach (var p in item.GetProperty("pages").EnumerateArray()) pages[k++] = (p[0].GetInt32(), p[1].GetInt32()); }
            var queue = new List<SpriteUpload>();
            string? problem = null; int height, extent;
            int count;
            try { count = bank.BuildParts(item.GetProperty("frame").GetInt32(), buffer, new SpritePlace(Pair("origin"), Pair("clut")), item.GetProperty("semi").GetInt32(), item.GetProperty("colour").GetUInt32(), item.GetProperty("scale").GetInt32(),
                item.GetProperty("palettes").GetBoolean(), item.GetProperty("variant").GetInt32(), pages, queue, out height, out extent); }
            catch (InvalidDataException error) { failed++; Console.WriteLine($"case {total - 1} ({item.GetProperty("set").GetString()} frame {item.GetProperty("frame").GetInt32()}): {error.Message}"); continue; }
            var expected = Convert.FromHexString(item.GetProperty("parts_after").GetString()!);
            uint w40 = item.GetProperty("w40").GetUInt32(), before = item.GetProperty("w40_before").GetUInt32();
            if (count < 0) { if (!expected.SequenceEqual(buffer)) problem = "a frame past the set changed parts"; else if ((w40 & 0xfc) != (before & 0xfc)) problem = "retail built a frame past the set"; }
            else
            {
                if ((int)((w40 >> 2) & 0x3f) != (count & 0x3f)) problem = $"count {count} retail {(w40 >> 2) & 0x3f}";
                else if (height != item.GetProperty("h36").GetInt32() || extent != item.GetProperty("e38").GetInt32()) problem = $"+36/+38 {height}/{extent} retail {item.GetProperty("h36").GetInt32()}/{item.GetProperty("e38").GetInt32()}";
                for (int at = 0; at < expected.Length && problem == null; at++)
                    if (expected[at] != buffer[at]) problem = $"part {at / SpriteBank.PartSize} byte +{at % SpriteBank.PartSize:x2}: {buffer[at]:x2} retail {expected[at]:x2}";
                parts += count;
            }
            var retail = item.GetProperty("queue").EnumerateArray().Reverse().ToList();
            if (problem == null && retail.Count != queue.Count) problem = $"{queue.Count} VRAM writes, retail {retail.Count}";
            for (int k = 0; problem == null && k < retail.Count; k++)
            {
                var r = retail[k]; var q = queue[k];
                if ((q.X, q.Y, q.Width, q.Height) != (r[1].GetInt32(), r[2].GetInt32(), r[3].GetInt32(), r[4].GetInt32())) problem = $"write {k}: ({q.X},{q.Y},{q.Width},{q.Height}) retail ({r[1]},{r[2]},{r[3]},{r[4]})";
                else if (r[0].GetInt32() < 0 != (q.Words == null)) problem = $"write {k}: clear/load differs";
                else if (q.Words != null)
                    for (int i = 0; i < q.Words.Length && problem == null; i++)
                        if (q.Words[i] != bank.U16(r[0].GetInt32() + i * 2)) problem = $"write {k} word {i} differs";
                uploads++;
            }
            if (problem != null) { failed++; if (failed <= 12) Console.WriteLine($"case {total - 1} ({item.GetProperty("set").GetString()} frame {item.GetProperty("frame").GetInt32()}): {problem}"); }
        }
        Console.WriteLine($"BATTLEFX_BUILD cases={total} failed={failed} parts={parts} vram_writes={uploads}");
        return failed == 0 ? 0 : 1;
    }
}
