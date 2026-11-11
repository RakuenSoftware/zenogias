using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xeno.Disc;

namespace Xeno.Tests.Decode3d;

/// <summary>
/// Checks for the field geometry decoders. Modes: fields [--disc=IMAGE] (every field archive), tmds [--disc=IMAGE]
/// (every TMD in any file), dump --disc=IMAGE --out=FOLDER FIELD... (field.json + PNGs per field, the converted schema).
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        string Option(string name, string fallback) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? fallback;
        string image = Option("--disc", "/home/virant/dev/wol/xeno/disc1.bin");
        var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        string mode = positional.FirstOrDefault() ?? "fields";
        switch (mode)
        {
            case "fields": return Coverage.Fields(image);
            case "tmds": return Coverage.Tmds(image);
            case "dump":
            {
                using var disc = XenoDisc.OpenImage(image);
                var shared = new FieldSharedResources(disc); string output = Option("--out", ".");
                var scrolling = Option("--scrolling", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
                foreach (string field in positional.Skip(1))
                {
                    var data = FieldSceneSource.Load(disc, int.Parse(field, CultureInfo.InvariantCulture), shared, scrolling);
                    Dump.Write(data, System.IO.Path.Combine(output, field));
                    Console.WriteLine($"DECODE3D_DUMP field={field} models={data.Models.Count} objects={data.Objects.Count} layers={data.Walkmesh.Layers.Length} pictures={FieldScenePictures.Collect(data).Count} archive_tims={data.ArchiveImages}");
                }
                return 0;
            }
            case "arena":
            {
                using var disc = XenoDisc.OpenImage(image); string output = Option("--out", ".");
                foreach (string spec in positional.Skip(1))
                {
                    var parts = spec.Split('.'); int field = int.Parse(parts[0], CultureInfo.InvariantCulture), battle = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    var data = BattleArenaSource.Load(disc, BattleArenaSource.Formation(FieldArchive.Load(disc, field).Encounters, battle));
                    ArenaDump.Write(data, System.IO.Path.Combine(output, spec));
                    Console.WriteLine($"DECODE3D_ARENA battle={spec} arena={data.Arena} models={data.Models.Count} objects={data.Objects.Count} terrain={data.TerrainTriangles.Length / 7} layers={data.Layers.Count}");
                }
                return 0;
            }
            default: Console.Error.WriteLine($"Unknown mode {mode}."); return 2;
        }
    }
}
