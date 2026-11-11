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
            default: Console.Error.WriteLine($"Unknown mode {mode}."); return 2;
        }
    }
}
