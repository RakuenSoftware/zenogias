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
            case "rig":
            {
                using var disc = XenoDisc.OpenImage(image); string output = Option("--out", ".");
                foreach (string spec in positional.Skip(1))
                {
                    var data = GearRigSource.Load(disc, int.Parse(spec, CultureInfo.InvariantCulture));
                    RigDump.Write(data, System.IO.Path.Combine(output, spec));
                    Console.WriteLine($"DECODE3D_RIG rig={spec} blocks={data.Geometry.Blocks.Count} bones={data.Bones.Length} relocated={data.Relocated} pictures={data.Textures.Order.Count}");
                }
                return 0;
            }
            case "battlerigs":
            {
                // battlerigs FIELD.BATTLE: the party Gear 0 rig and every Gear entry of the formation's enemy set.
                using var disc = XenoDisc.OpenImage(image); string output = Option("--out", ".");
                var overlay = XenoDisc.Unpack(disc.DirectoryFile(GearRigSource.BattleOverlayDirectory, GearRigSource.BattleOverlayFile));
                foreach (string spec in positional.Skip(1))
                {
                    var parts = spec.Split('.'); int field = int.Parse(parts[0], CultureInfo.InvariantCulture), battle = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    var formation = BattleArenaSource.Formation(FieldArchive.Load(disc, field).Encounters, battle);
                    var rigs = new List<(string, GearRigData)>();
                    for (int gear = 0; gear < 16; gear++) { try { rigs.Add(($"party-gear{gear}", GearRigSource.PartyGear(disc, overlay, gear))); } catch (System.IO.InvalidDataException) { } }
                    foreach (var (entry, owner) in GearRigSource.EnemyGearModels(disc.DirectoryFile(GearRigSource.EnemyDirectory, formation[0] * 2 + 1)))
                        if (entry == owner) rigs.Add(($"enemy{entry}", GearRigSource.EnemyGear(disc, formation[0], entry)));
                    foreach (var (name, data) in rigs)
                    {
                        RigDump.Write(data, System.IO.Path.Combine(output, spec + "-" + name));
                        Console.WriteLine($"DECODE3D_BATTLE_RIG battle={spec} rig={name} blocks={data.Geometry.Blocks.Count} bones={data.Bones.Length} relocated={data.Relocated}");
                    }
                }
                return 0;
            }
            case "gouraud": return LightSurvey.Run(image);
            case "rigs":
            {
                // Every rig resource pair of directory 4 from 0x6ba: decode or name the failing feature.
                using var disc = XenoDisc.OpenImage(image); int ok = 0, fail = 0, empty = 0; var failures = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
                for (int resource = 0; resource < GearRigSource.Count; resource++)
                {
                    int index = disc.Directories[XenoDisc.FileTableDirectory] + GearRigSource.ModelFile + resource * 2;
                    if (index + 1 >= disc.Entries.Count) break;
                    byte[] model = disc.File(index), animation = disc.File(index - 1);
                    if (model.Length == 0 || animation.Length == 0) { empty++; continue; }
                    try { GearRigSource.Load(resource, model, animation); ok++; }
                    catch (Exception error) { fail++; if (!failures.TryGetValue(error.Message, out var list)) failures[error.Message] = list = new(); list.Add(resource); }
                }
                Console.WriteLine($"DECODE3D_RIGS disc={disc.DiscNumber} decoded={ok} failed={fail} empty={empty}");
                foreach (var (message, list) in failures) Console.WriteLine($"  FAIL {list.Count,3} {message} [{string.Join(' ', list.Take(10))}]");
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
