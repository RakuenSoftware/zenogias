// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// Decodes every world-map configuration of a disc (--worldmap-disc=1 or 2, default 1) from the disc files (an installed disc root or a disc image) and writes
/// each in the old converter's package schema (worldmap-N-package.json, worldmap-N-cells.bin, assets.json), so that
/// tests/compare_worldmap_packages.py can compare it with the old pipeline's packages and tests/validate_worldmap_package.py
/// --installation can run its retail ports against the decoded tables. Arguments: --worldmap-export=&lt;folder&gt; with
/// --discs=&lt;installed root&gt; or --worldmap-image=&lt;disc1.bin&gt;.
/// </summary>
internal static class WorldMapDiscContracts
{
    public static void Run(string output, string? discs, string? image, int discNumber = 1)
    {
        Directory.CreateDirectory(output);
        XenoDiscSet? set = null; XenoDisc? disc = null;
        try
        {
            if (discs != null) set = XenoDiscSet.Open(discs); else disc = XenoDisc.OpenImage(image ?? throw new ArgumentException("--worldmap-export needs --discs or --worldmap-image."));
            var source = set?.Disc(discNumber) ?? disc!;
            var program = WorldMapProgram.Load(source);
            var assets = new SortedDictionary<string, object>(StringComparer.Ordinal);
            int cells = 0, exits = 0, entries = 0, triangles = 0, landmarks = 0, pictureCount = 0;
            for (int configuration = 0; configuration < program.Configurations.Length; configuration++)
            {
                var map = set != null ? WorldMapPackage.Load(set, discNumber, configuration, program) : WorldMapPackage.Load(disc!, configuration, program);
                byte[] table = map.Cells.ToArray(), document = JsonSerializer.SerializeToUtf8Bytes(Document(map));
                string cellsFile = $"worldmap-{configuration}-cells.bin", packageFile = $"worldmap-{configuration}-package.json";
                File.WriteAllBytes(Path.Combine(output, cellsFile), table); File.WriteAllBytes(Path.Combine(output, packageFile), document);
                assets[$"worldmap.{configuration}.cells"] = new Dictionary<string, string> { ["file"] = cellsFile, ["sha256"] = Hash(table) };
                assets[$"worldmap.{configuration}.package"] = new Dictionary<string, string> { ["file"] = packageFile, ["sha256"] = Hash(document) };
                cells += table.Length / 4; exits += map.ExitGroups.Sum(group => group.Length); entries += map.Entries.Length;
                // The drawable map: document and pictures (raw RGBA) for tests/compare_worldmap_scenes.py.
                var scene = WorldMapScene.Load(source, map); var (sceneDocument, pictures) = WorldMapSceneDocument.Build(scene);
                File.WriteAllBytes(Path.Combine(output, $"worldmap-{configuration}-scene.json"), JsonSerializer.SerializeToUtf8Bytes(sceneDocument));
                var manifest = new SortedDictionary<string, object>(StringComparer.Ordinal);
                foreach (var (name, picture) in pictures)
                {
                    string file = $"worldmap-{configuration}-{name}.rgba"; File.WriteAllBytes(Path.Combine(output, file), picture.Pixels);
                    manifest[name] = new Dictionary<string, object> { ["file"] = file, ["width"] = picture.Width, ["height"] = picture.Height };
                }
                File.WriteAllBytes(Path.Combine(output, $"worldmap-{configuration}-pictures.json"), JsonSerializer.SerializeToUtf8Bytes(manifest));
                triangles += scene.WalkTriangles.Count; landmarks += scene.Landmarks.Count; pictureCount += pictures.Count;
            }
            File.WriteAllBytes(Path.Combine(output, "assets.json"), JsonSerializer.SerializeToUtf8Bytes(assets));
            Console.WriteLine($"XENO_WORLDMAP_DISC_EXPORT configurations={program.Configurations.Length} cells={cells} entries={entries} exits={exits} walk_triangles={triangles} landmarks={landmarks} pictures={pictureCount} disc={source.DiscNumber} source={(set != null ? "install" : "image")} output={output}");
        }
        finally { set?.Dispose(); disc?.Dispose(); }
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    private static int[] Pair((int X, int Z) value) => [value.X, value.Z];

    /// <summary>The package in the world-map oracle's document() schema (oracle/worldmap_package.py), with the minimap rules of the field
    /// document added under "minimap".</summary>
    private static Dictionary<string, object?> Document(WorldMapPackage map)
    {
        var program = map.Program; var ygg = program.Yggdrasil; var controls = program.Controls; var minimap = program.Minimap;
        string[] kinds = ["confirm", "contact", "dock", "progress", "message"], travel = ["foot", "gear", "yggdrasil", "progress"];
        var regions = map.Regions.Select(region =>
        {
            var used = Enumerable.Range(0, 16).Where(formation => Enumerable.Range(0, 4).Any(row => region.Weights[row * 16 + formation] != 0)).ToArray();
            return new Dictionary<string, object>
            {
                ["source"] = region.Source,
                ["weights"] = Enumerable.Range(0, 4).Select(row => region.Weights.Skip(row * 16).Take(16).Select(value => (int)value).ToArray()).ToArray(),
                ["unread_weights"] = Enumerable.Range(0, 2).Select(row => region.UnreadWeights.Skip(row * 16).Take(16).Select(value => (int)value).ToArray()).ToArray(),
                ["formations"] = used.Select(formation =>
                {
                    var record = region.Formation(formation);
                    return new Dictionary<string, object> { ["index"] = formation, ["enemy_set"] = record[0], ["flags"] = record[1], ["arena"] = record[2], ["events"] = record[3], ["record"] = Convert.ToHexString(record).ToLowerInvariant() };
                }).ToArray(),
            };
        }).ToArray();
        return new()
        {
            ["schema"] = 1, ["configuration"] = map.Configuration, ["base"] = map.Base,
            ["progress"] = new Dictionary<string, object?> { ["first"] = map.ProgressFirst, ["before"] = map.ProgressBefore },
            ["chunks"] = new[] { program.Configurations[map.Configuration].ChunksX, program.Configurations[map.Configuration].ChunksZ }, ["cell_units"] = 128,
            ["source"] = new Dictionary<string, string> { ["program_sha256"] = WorldMapProgram.ProgramSha256, ["metadata_sha256"] = Hash(map.Metadata), ["terrain_sha256"] = map.TerrainSha256 },
            ["entries"] = map.Entries.Select(entry => new Dictionary<string, int> { ["id"] = entry.Id, ["x"] = entry.X, ["z"] = entry.Z }).ToArray(),
            ["exit_groups"] = Enumerable.Range(0, 4).Select(group => new Dictionary<string, object>
            {
                ["travel"] = travel[group],
                ["exits"] = map.ExitGroups[group].Select(exit => new Dictionary<string, object> { ["x"] = exit.X, ["z"] = exit.Z, ["width"] = exit.Width, ["depth"] = exit.Depth, ["field"] = exit.Field, ["field_flags"] = exit.FieldFlags, ["entry"] = exit.Entry, ["name"] = exit.Name, ["kind"] = kinds[(int)exit.Kind] }).ToArray(),
            }).ToArray(),
            ["names"] = map.Names,
            ["cells"] = new Dictionary<string, object> { ["asset"] = $"worldmap.{map.Configuration}.cells", ["width"] = map.Width, ["depth"] = map.Depth, ["layout"] = new[] { "split", "positive_terrain", "negative_terrain", "region" } },
            ["splits"] = new Dictionary<string, object> { ["origins"] = program.SplitOrigins.Select(Pair).ToArray(), ["normals"] = program.SplitNormals.Select(Pair).ToArray(), ["slides"] = program.SlideNormals.Select(Pair).ToArray() },
            ["passability"] = Enumerable.Range(0, 8).Select(mode => Enumerable.Range(0, 8).Select(terrain => map.MayEnter(mode, terrain) ? 1 : 0).ToArray()).ToArray(),
            ["encounters"] = new Dictionary<string, object>
            {
                ["foot_period"] = map.FootPeriod, ["aboard_period"] = map.AboardPeriod, ["stages"] = map.Stages, ["fade_frames"] = map.FadeFrames,
                ["remapped_terrain"] = map.RemappedTerrain, ["region_remap"] = map.RegionRemap.Select(value => (int)value).ToArray(), ["regions"] = regions,
            },
            ["yggdrasil"] = new Dictionary<string, object>
            {
                ["speeds"] = ygg.Speeds, ["arrive"] = ygg.Arrive, ["turn"] = ygg.Turn,
                ["departures"] = ygg.Departures.ToDictionary(pair => pair.Key.ToString(), pair => (object)new Dictionary<string, object> { ["waypoints"] = pair.Value.Waypoints.Select(Pair).ToArray(), ["wait"] = pair.Value.Wait, ["field"] = pair.Value.Field, ["entry"] = pair.Value.Entry }),
                ["arctangent"] = ygg.Octant,
            },
            ["controls"] = new Dictionary<string, object>
            {
                ["follower_spacing"] = controls.FollowerSpacing, ["trail"] = controls.Trail, ["directions"] = controls.Directions, ["ship_turn"] = controls.ShipTurn,
                ["disembark_distance"] = controls.DisembarkDistance, ["disembark_step"] = controls.DisembarkStep, ["disembark_mover"] = controls.DisembarkMover, ["descent"] = controls.Descent,
                ["driving_lift"] = controls.DrivingLift, ["arrival_lift"] = controls.ArrivalLift, ["ship_terrain"] = controls.ShipTerrain, ["gear_speed"] = controls.GearSpeed,
                ["gear_walk_out"] = controls.GearWalkOut, ["arrive"] = controls.Arrive,
            },
            ["landmark_collision"] = new Dictionary<string, object> { ["enabled_placements"] = Array.Empty<int>(), ["gate"] = "0x80084d38", ["meshes_unused"] = true },
            ["unconverted_sections"] = WorldMapPackage.Unconverted.Keys.Order(StringComparer.Ordinal).ToArray(),
            ["minimap"] = new Dictionary<string, object>
            {
                ["rect"] = new[] { minimap.Rect.X, minimap.Rect.Y, minimap.Rect.Width, minimap.Rect.Height },
                ["texture"] = new Dictionary<string, object> { ["page"] = minimap.TexturePage, ["clut"] = minimap.TextureClut, ["uv"] = new[] { minimap.TextureUv.U, minimap.TextureUv.V, minimap.TextureUv.Width, minimap.TextureUv.Height } },
                ["grey"] = minimap.Grey,
                ["radar"] = new Dictionary<string, object> { ["triangles"] = minimap.RadarTriangles.Select(triangle => triangle.Select(Pair).ToArray()).ToArray(), ["origin"] = new[] { minimap.RadarOrigin.X, minimap.RadarOrigin.Y }, ["divisors"] = Pair(minimap.RadarDivisors), ["color"] = new[] { minimap.RadarColor.R, minimap.RadarColor.G, minimap.RadarColor.B } },
                ["points"] = new Dictionary<string, object>
                {
                    ["variable"] = minimap.PointVariable, ["origin"] = new[] { minimap.PointOrigin.X, minimap.PointOrigin.Y }, ["moving_origin"] = new[] { minimap.MovingOrigin.X, minimap.MovingOrigin.Y },
                    ["moving"] = minimap.MovingPoints.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value), ["table"] = minimap.PointTable.Select(point => new[] { point.X, point.Y }).ToArray(),
                    ["size"] = minimap.PointSize, ["color"] = new[] { minimap.PointColor.R, minimap.PointColor.G, minimap.PointColor.B },
                },
            },
            ["placements"] = map.Placements.Select(placement => new[] { placement.Model, placement.Flags, placement.X, placement.Y, placement.Z, placement.RotationX, placement.RotationY, placement.RotationZ }).ToArray(),
        };
    }
}
