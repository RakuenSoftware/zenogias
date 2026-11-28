// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using Xeno.Disc;

namespace Xeno.Tests.BattleUi;

/// <summary>
/// Battle presentation from the disc. cameracases --cases=FILE: replays the retail camera cases
/// (retail_camera_cases.py: 800bc404 / 800bbab8 in the MIPS sandbox) through <see cref="Xeno.Battle.BattleCamera"/>;
/// shakecases --cases=FILE the retail scene shake cases (retail_shake_cases.py: 800b3658 / 800b3358).
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        string Option(string name, string fallback) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? fallback;
        string image = Option("--disc", "/home/virant/dev/wol/xeno/disc1.bin");
        var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        switch (positional.FirstOrDefault())
        {
            case "cameracases":
            {
                using var disc = XenoDisc.OpenImage(image);
                return CameraCases.Run(Option("--cases", "../battleui-work/camera_cases.json"), disc.Executable());
            }
            case "hudframes":
            {
                using var disc = XenoDisc.OpenImage(image);
                return HudFrames.Run(disc, Option("--cases", "../battlehud1-work/hud_cases.json"));
            }
            case "hitnumbers":
            {
                using var disc = XenoDisc.OpenImage(image);
                return HitNumbers.Run(disc, Option("--cases", "../battlehud5-work/hit_cases.json"));
            }
            case "shakecases": return ShakeCases.Run(Option("--cases", "../battlehost2-work/shake_cases.json"));
            case "interface":
            {
                using var disc = XenoDisc.OpenImage(image);
                string set = Option("--set", "");
                // --pilots=G:C,... the Gear -> pilot pairs whose Ether and Special Option labels to draw.
                var pilots = Option("--pilots", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':')).ToDictionary(p => int.Parse(p[0]), p => int.Parse(p[1]));
                return InterfaceDump.Run(disc, Option("--out", "../battleui-work/interface"), set == "" ? null : int.Parse(set), pilots);
            }
            case "rigpose":
            {
                // rigpose field:R | battle:F.B:enemyE | battle:F.B:gearG : bones (parent, model) and the base pose.
                using var disc = XenoDisc.OpenImage(image);
                var parts = positional[1].Split(':'); GearRigData data;
                if (parts[0] == "field") data = GearRigSource.Load(disc, int.Parse(parts[1]));
                else
                {
                    int field = int.Parse(parts[1].Split('.')[0]), formation = int.Parse(parts[1].Split('.')[1]);
                    if (parts[2].StartsWith("enemy")) data = GearRigSource.EnemyGear(disc, new BattleFormation(BattleArenaSource.Formation(FieldArchive.Load(disc, field).Encounters, formation)).EnemySet, int.Parse(parts[2][5..]));
                    else data = GearRigSource.PartyGear(disc, XenoDisc.Unpack(disc.DirectoryFile(GearRigSource.BattleOverlayDirectory, GearRigSource.BattleOverlayFile)), int.Parse(parts[2][4..]));
                }
                var pose = data.BasePose();
                Console.WriteLine($"scale={data.Scale} blocks={data.Geometry.Blocks.Count}");
                for (int bone = 0; bone < data.Bones.Length; bone++)
                    Console.WriteLine($"{bone} parent={data.Bones[bone].Parent} model={data.Bones[bone].Model} r={pose.Rotations[bone, 0]},{pose.Rotations[bone, 1]},{pose.Rotations[bone, 2]} t={pose.Translations[bone, 0]},{pose.Translations[bone, 1]},{pose.Translations[bone, 2]}");
                if (Option("--meshes", "") != "")
                    using (var writer = new System.IO.StreamWriter(Option("--meshes", "")))
                    {
                        string folder = System.IO.Path.GetDirectoryName(Option("--meshes", ""))!;
                        foreach (var (name, picture) in data.Textures.Pictures) Xeno.Tests.Decode3d.Png.Write(System.IO.Path.Combine(folder, "rigtex-" + name + ".png"), picture);
                        writer.Write(System.Text.Json.JsonSerializer.Serialize(data.Geometry.Blocks.Select(b => b.Groups.Select(g => new { texture = g.Texture, cull = g.Cull, blend = g.Blend, vertices = g.Vertices, uv = g.Uv }).ToArray()).ToArray()));
                    }
                return 0;
            }
            default:
                Console.Error.WriteLine("usage: BattleUiTests cameracases|shakecases [--cases=FILE] [--disc=IMAGE]");
                return 2;
        }
    }
}
