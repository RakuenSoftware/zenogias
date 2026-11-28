// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// A decoded world map (<see cref="WorldMapScene"/>) in the engine's field load format (the document
/// <c>FieldScene.LoadField</c> reads), as plain values: the terrain and landmark models, their objects, the walk surface,
/// the entry points (80073448: an id without a record resolves to the map origin), the on-foot exit regions (group 0)
/// and the minimap rules with their background picture. Party actors are not map data: the scene adds them from the
/// campaign's live party.
/// </summary>
public static class WorldMapSceneDocument
{
    public const string MinimapPicture = "minimap-background";

    public static (Dictionary<string, object?> Document, Dictionary<string, RgbaImage> Pictures) Build(WorldMapScene scene)
    {
        var map = scene.Map;
        static object[] Group(MeshGroup group)
        {
            var points = new List<double[]>(); for (int at = 0; at < group.Vertices.Count; at += 3) points.Add([group.Vertices[at], group.Vertices[at + 1], group.Vertices[at + 2]]);
            return points.ToArray();
        }
        static double[][] Chunk(IReadOnlyList<double> values, int size)
        {
            var result = new double[values.Count / size][]; for (int index = 0; index < result.Length; index++) { result[index] = new double[size]; for (int part = 0; part < size; part++) result[index][part] = values[index * size + part]; }
            return result;
        }
        // Terrain groups are unlit page quads; landmark groups carry the model's blend, normals and morph targets.
        static Dictionary<string, object?> GroupDocument(MeshGroup group, bool model)
        {
            var item = new Dictionary<string, object?> { ["texture"] = group.Texture, ["vertices"] = Group(group), ["uv"] = Chunk(group.Uv, 2), ["colors"] = Chunk(group.Colors, 4), ["cull"] = group.Cull ?? "front", ["unshaded"] = group.Unshaded };
            if (model) { item["blend"] = group.Blend; item["opacity"] = group.Opacity; item["normals"] = Chunk(group.Normals, 3); item["morphs"] = group.Morphs.Select(morph => Chunk(morph, 3)).ToArray(); }
            if (group.EnvironmentNormals != null) item["environment"] = new Dictionary<string, object?> { ["normals"] = Chunk(group.EnvironmentNormals, 3), ["origin"] = group.EnvironmentOrigin, ["size"] = group.EnvironmentSize, ["texels"] = new[] { 128, 128 } };
            return item;
        }
        static Dictionary<string, object?> BlockDocument(MeshBlock block) => new() { ["groups"] = block.Groups.Select(group => GroupDocument(group, true)).ToArray(), ["flags"] = block.Flags };

        // The terrain: one model and object per chunk (WorldMapScene.TerrainObject), placed at the origin (its vertices are the map's).
        var models = new List<object>(); var objects = new List<object>();
        for (int chunk = 0; chunk < scene.Terrain.Blocks.Count; chunk++)
        {
            models.Add(new Dictionary<string, object?> { ["blocks"] = new[] { new Dictionary<string, object?> { ["groups"] = scene.Terrain.Blocks[chunk].Groups.Select(group => GroupDocument(group, false)).ToArray() } } });
            objects.Add(new Dictionary<string, object?> { ["id"] = WorldMapScene.TerrainObject(chunk), ["model"] = models.Count - 1, ["position"] = new[] { 0, 0, 0 }, ["sprite"] = false });
        }
        foreach (var landmark in scene.Landmarks)
        {
            models.Add(new Dictionary<string, object?> { ["blocks"] = new[] { BlockDocument(landmark.Block) } });
            var p = landmark.Source;
            objects.Add(new Dictionary<string, object?>
            {
                ["id"] = 100 + landmark.Placement, ["model"] = models.Count - 1, ["position"] = new[] { p.X / 64.0, -p.Y / 64.0, p.Z / 64.0 },
                ["rotation_radians"] = new[] { -p.RotationX * Math.Tau / 4096, p.RotationY * Math.Tau / 4096, -p.RotationZ * Math.Tau / 4096 }, ["sprite"] = false,
            });
        }
        var triangles = scene.WalkTriangles.Select(t =>
        {
            var item = new Dictionary<string, object?> { ["vertices"] = new[] { t.A, t.B, t.C }, ["neighbours"] = t.Neighbours, ["walkable"] = true, ["source_material"] = t.Material };
            if (t.Region is { } r) item["regions"] = new[] { new Dictionary<string, object?> { ["normal"] = new[] { r.NormalX, r.NormalZ }, ["origin"] = new[] { r.OriginX, r.OriginZ }, ["positive_blocked"] = r.PositiveBlocked, ["negative_blocked"] = r.NegativeBlocked } };
            else item["blocked_classes"] = t.BlockedClasses;
            return item;
        }).ToArray();
        // 80073448: an id without a record resolves to the map origin.
        var origin = new Dictionary<string, object?> { ["position"] = new double[] { 0, 0, 0 }, ["layer"] = 0, ["camera"] = 0, ["facing"] = 0 };
        int last = map.Entries.Length == 0 ? 0 : map.Entries.Max(entry => entry.Id);
        var entries = new object[Math.Max(1, last + 1)];
        for (int index = 0; index < entries.Length; index++) entries[index] = origin;
        foreach (var entry in map.Entries)
            if (entry.Id >= 0) entries[entry.Id] = new Dictionary<string, object?> { ["position"] = new[] { entry.X / 64.0, 0, -entry.Z / 64.0 }, ["layer"] = 0, ["camera"] = 0, ["facing"] = 0 };
        // Exit group 0 (on foot): the field scene shows the region's name while the party stands in it (80094238); a confirm
        // region leaves on the button, a contact region at once, a message region (kind 4, 80094300) leads nowhere. Groups 1
        // and 2 belong to the typed mover (WorldMapShip, WorldMapGear).
        var exits = map.ExitGroups[0].Select(exit => new Dictionary<string, object?>
        {
            ["x"] = exit.X / 64.0, ["z"] = -(exit.Z + exit.Depth) / 64.0, ["width"] = exit.Width / 64.0, ["depth"] = exit.Depth / 64.0, ["field"] = exit.Field | exit.FieldFlags, ["entry"] = exit.Entry, ["mode"] = exit.Name,
            ["kind"] = exit.Kind switch { WorldMapExitKind.Confirm => 0, WorldMapExitKind.Contact => 1, WorldMapExitKind.Message => 4, var kind => throw new InvalidDataException($"World-map {map.Configuration} on-foot exit of kind {kind} has no field-scene form.") },
        }).ToArray();
        var minimap = map.Program.Minimap;
        var pictures = new Dictionary<string, RgbaImage>(StringComparer.Ordinal);
        foreach (string key in scene.Pictures.Order) pictures[key] = scene.Pictures.Pictures[key];
        pictures[MinimapPicture] = scene.MinimapPicture;
        var document = new Dictionary<string, object?>
        {
            ["schema"] = 1, ["presentation_hz"] = 30, ["models"] = models, ["objects"] = objects,
            ["walkmeshes"] = new[] { new Dictionary<string, object?> { ["vertices"] = scene.WalkVertices, ["triangles"] = triangles } },
            ["entries"] = entries, ["missing_entry"] = origin, ["textures"] = pictures.Keys.ToDictionary(key => key, key => key), ["movement_classes"] = new Dictionary<string, int> { ["player"] = WorldMapScene.BlockedClass },
            ["source"] = new Dictionary<string, object?> { ["worldmap"] = map.Configuration },
            ["worldmap_exits"] = exits,
            ["worldmap_minimap"] = new Dictionary<string, object?>
            {
                ["rect"] = new[] { minimap.Rect.X, minimap.Rect.Y, minimap.Rect.Width, minimap.Rect.Height }, ["grey"] = minimap.Grey, ["background"] = MinimapPicture,
                ["texture"] = new Dictionary<string, object?> { ["page"] = minimap.TexturePage, ["clut"] = minimap.TextureClut, ["uv"] = new[] { minimap.TextureUv.U, minimap.TextureUv.V, minimap.TextureUv.Width, minimap.TextureUv.Height } },
                ["radar"] = new Dictionary<string, object?> { ["triangles"] = minimap.RadarTriangles.Select(t => t.Select(c => new[] { c.X, c.Z }).ToArray()).ToArray(), ["origin"] = new[] { minimap.RadarOrigin.X, minimap.RadarOrigin.Y }, ["divisors"] = new[] { minimap.RadarDivisors.X, minimap.RadarDivisors.Z }, ["color"] = new[] { minimap.RadarColor.R, minimap.RadarColor.G, minimap.RadarColor.B } },
                ["points"] = new Dictionary<string, object?>
                {
                    ["variable"] = minimap.PointVariable, ["origin"] = new[] { minimap.PointOrigin.X, minimap.PointOrigin.Y }, ["moving_origin"] = new[] { minimap.MovingOrigin.X, minimap.MovingOrigin.Y },
                    ["moving"] = minimap.MovingPoints.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value), ["table"] = minimap.PointTable.Select(point => new[] { point.X, point.Y }).ToArray(),
                    ["size"] = minimap.PointSize, ["color"] = new[] { minimap.PointColor.R, minimap.PointColor.G, minimap.PointColor.B },
                },
            },
        };
        return (document, pictures);
    }
}
