// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.BattleFx;

/// <summary>`packetcolourcases FILE`: the packet colours of retail/retail_packet_colour_cases.py against BattleModelPackets:
/// 800b1720's (Prepared), 800b2aec's on both buffers (Recolour), the light matrix of a type-7 draw with +40 bit 1
/// (MulMatrix0(8004fda0, MulMatrix0(RotMatrix(+44), +0c)), StaticLights from the executable) and NCS of random normals.</summary>
internal static class PacketColourCases
{
    public static int Run(string path, string image)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        byte[] executable; using (var disc = XenoDisc.OpenImage(image)) executable = disc.Executable();
        var statics = BattleModelPackets.StaticLights.FromExecutable(executable);
        int total = 0, failed = 0, corners = 0, lit = 0;
        int[] M(GteMatrix m) => [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33];
        int[] Ints(JsonElement e) => e.EnumerateArray().Select(x => x.GetInt32()).ToArray();
        if (!M(statics.Light).SequenceEqual(Ints(document.RootElement.GetProperty("light0"))) || !M(statics.Colour).SequenceEqual(Ints(document.RootElement.GetProperty("colour0")))) { failed++; Console.WriteLine("static matrices differ"); }
        foreach (var item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            total++; string? problem = null;
            var model = PsxTmd.Decode(Convert.FromHexString(item.GetProperty("tmd").GetString()!), 0)[0];
            var prepared = BattleModelPackets.Prepared(model);
            var add = Ints(item.GetProperty("add"));
            var recoloured = (byte[])prepared.Clone(); BattleModelPackets.Recolour(model, recoloured, add[0], add[1], add[2]);
            string? Compare(byte[] mine, JsonElement retail, string what)
            {
                int n = 0;
                foreach (var primitive in retail.EnumerateArray())
                {
                    int k = 0;
                    foreach (var corner in primitive.EnumerateArray())
                    {
                        var rgb = Ints(corner); var p = model.Primitives[n];
                        int at = n * BattleModelPackets.Stride + k * 3;
                        if (mine[at] != rgb[0] || mine[at + 1] != rgb[1] || mine[at + 2] != rgb[2]) return $"{what} primitive {n} (flag {p.Flag:x}, mode {p.Mode:x}) corner {k}: {mine[at]},{mine[at + 1]},{mine[at + 2]} retail {rgb[0]},{rgb[1]},{rgb[2]}";
                        // A flat packet's one colour stands for every corner.
                        if (primitive.GetArrayLength() == 1) for (int other = 1; other < 4; other++) if (mine[at + other * 3] != rgb[0] || mine[at + other * 3 + 1] != rgb[1] || mine[at + other * 3 + 2] != rgb[2]) return $"{what} primitive {n} flat corner {other} differs";
                        k++; corners++;
                    }
                    n++;
                }
                return null;
            }
            problem = Compare(prepared, item.GetProperty("prepared"), "800b1720") ?? Compare(recoloured, item.GetProperty("recoloured"), "800b2aec") ?? Compare(recoloured, item.GetProperty("recoloured2"), "800b2aec buffer 2");
            if (problem == null)
            {
                var task = new BattleEffectTask { Name = "lit", Code = [] };
                var angles = Ints(item.GetProperty("angles")); var o = Ints(item.GetProperty("object")); var c = Ints(item.GetProperty("light_colour"));
                for (int i = 0; i < 3; i++) { task.SetObject16(0x44 + i * 2, angles[i]); task.SetObject16(0x4c + i * 2, c[i]); }
                for (int i = 0; i < 9; i++) task.SetObject16(0xc + i * 2, o[i]);
                var lights = BattleModelPackets.Lights(statics, task);
                if (!M(lights.Light).SequenceEqual(Ints(item.GetProperty("light")))) problem = $"light matrix [{string.Join(",", M(lights.Light))}] retail [{string.Join(",", Ints(item.GetProperty("light")))}]";
                var normals = item.GetProperty("normals").EnumerateArray().Select(Ints).ToArray(); var want = item.GetProperty("ncs").EnumerateArray().Select(Ints).ToArray();
                for (int n = 0; problem == null && n < normals.Length; n++)
                {
                    var (r, g, b) = BattleModelPackets.NormalColour(lights, normals[n][0], normals[n][1], normals[n][2]);
                    if (r != want[n][0] || g != want[n][1] || b != want[n][2]) problem = $"NCS {n}: {r},{g},{b} retail {string.Join(",", want[n])}";
                    lit++;
                }
            }
            if (problem != null) { failed++; if (failed <= 8) Console.WriteLine($"case {total}: {problem}"); }
        }
        Console.WriteLine($"BATTLEFX_PACKET_COLOURS cases={total} failed={failed} corners={corners} normals={lit}");
        return failed == 0 ? 0 : 1;
    }
}
