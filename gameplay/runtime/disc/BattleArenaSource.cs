// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>One placed arena part: a model block drawn in a presentation mode (0 still, 1 turns about y, 2 faces the eye).</summary>
public sealed record ArenaObject(int Id, int Model, double[] Position, int Mode);

/// <summary>A background layer of the arena's six environment descriptors (801e7580).</summary>
public abstract record ArenaLayer(double Height, double Distance);
/// <summary>Kind 1/2: a panorama strip read from VRAM (8002709c / 800278f8); kind 2 scales its distance.</summary>
public sealed record ArenaPanorama(double Height, double Distance, string Texture, int Width, int PixelHeight, int Turns, (double Offset, double Step)? DistanceScale) : ArenaLayer(Height, Distance);
/// <summary>A three-band colour gradient (config +0x458).</summary>
public sealed record ArenaGradient(double Height, double Distance, double[][] Colors, double? LowerAnchorScale, int? BandWidth) : ArenaLayer(Height, Distance);
/// <summary>Kind 3: a tiled cloud plane scrolling at (u, v) texels per tick with a pitch warp.</summary>
public sealed record ArenaCloudPlane(double Height, double Distance, string Texture, double PlaneHeight, double WorldPeriod, double[] UvVelocity, double[][] PitchTiltCurve) : ArenaLayer(Height, Distance);

public sealed class BattleArenaData
{
    public required int Arena { get; init; }
    public required byte[] Configuration { get; init; }
    public required PsxVram Vram { get; init; }
    public required VramPictureSet Textures { get; init; }
    public required MeshModel Geometry { get; init; }
    /// <summary>One model per (block, mode) pair, positions scaled by the arena scale.</summary>
    public required List<MeshModel> Models { get; init; }
    public required List<int> ModelModes { get; init; }
    public required List<ArenaObject> Objects { get; init; }
    public required double[] CameraTarget { get; init; }
    public required double[] CameraEye { get; init; }
    /// <summary>Terrain (config +0x50c): vertices in engine units and (a, b, c, ab, bc, ca, flags) triangles; empty when absent.</summary>
    public required double[] TerrainVertices { get; init; }
    public required int[] TerrainTriangles { get; init; }
    public required List<ArenaLayer> Layers { get; init; }
    public required Dictionary<string, RgbaImage> LayerPictures { get; init; }
    /// <summary>The model resource's five parts (textures, model, part links, configuration record, placements): the arena's
    /// Gear controller (slot 1fh) is built from them as the battle starts (801e72f0..801e7310).</summary>
    public byte[][] ModelParts { get; init; } = [];
}

/// <summary>
/// A battle's arena from the disc: the 32-byte formation row of the encounter block picks the arena (byte 2); directory
/// 15 file 4+2a holds the model resource (textures, model, part links, scale config, part placements) and 5+2a the
/// configuration (formation spots, environment descriptors, camera, terrain). One loader for every battle.
/// </summary>
public static class BattleArenaSource
{
    public const int ArenaDirectory = 15;

    /// <summary>The 32-byte formation row <paramref name="battle"/> of an encounter block (0x200 rows, weights at +0x200).</summary>
    public static byte[] Formation(byte[] encounters, int battle)
    {
        if (encounters.Length < 0x210) throw new InvalidDataException($"Encounter block is {encounters.Length} bytes; it needs 0x210.");
        if (battle is < 0 or >= 16) throw new InvalidDataException($"Formation {battle} is outside the block's 16 rows.");
        return encounters[(battle * 32)..(battle * 32 + 32)];
    }

    /// <summary>The arena of a formation; its textures are uploaded into <paramref name="vram"/> (the battle's one VRAM)
    /// or, without one, into a VRAM of its own.</summary>
    public static BattleArenaData Load(XenoDisc disc, byte[] formation, PsxVram? vram = null)
    {
        int arena = formation[2];
        var resource = ResourceContainer.Split(disc.DirectoryFile(ArenaDirectory, 4 + arena * 2));
        var raw = disc.DirectoryFile(ArenaDirectory, 5 + arena * 2);
        if (resource.Length != 5) throw new InvalidDataException($"Arena {arena} model resource has {resource.Length} parts; five expected.");
        if (raw.Length < 4 + 0x514) throw new InvalidDataException($"Arena {arena} configuration is {raw.Length} bytes; it needs 0x518.");
        var config = raw[4..];
        vram ??= new PsxVram();
        ModelTextures.Upload(vram, resource[0], relocate: false);
        var textures = new VramPictureSet(vram);
        var geometry = FieldModelMeshes.Build(FieldModelDecoder.Decode(resource[1]), textures);
        var scaleConfig = ResourceContainer.Split(resource[3])[0];
        double scale = BinaryPrimitives.ReadInt16LittleEndian(scaleConfig.AsSpan(8)) / 4096.0;
        var models = new List<MeshModel>(); var modes = new List<int>(); var objects = new List<ArenaObject>(); var variants = new Dictionary<(int, int), int>();
        for (int offset = 0; offset + 4 <= resource[2].Length; offset += 4)
        {
            short model = BinaryPrimitives.ReadInt16LittleEndian(resource[2].AsSpan(offset)), parent = BinaryPrimitives.ReadInt16LittleEndian(resource[2].AsSpan(offset + 2));
            if (model == -2) break;
            if (parent != -1 || model < 0 || model >= geometry.Blocks.Count) throw new InvalidDataException($"Arena {arena} part {offset / 4}: model {model} with parent {parent} (arena parts are unparented blocks).");
            var place = resource[4].AsSpan(offset * 2);
            short x = BinaryPrimitives.ReadInt16LittleEndian(place), y = BinaryPrimitives.ReadInt16LittleEndian(place[2..]), z = BinaryPrimitives.ReadInt16LittleEndian(place[4..]);
            int mode = BinaryPrimitives.ReadUInt16LittleEndian(place[6..]);
            if (mode >= 8) throw new InvalidDataException($"Arena {arena} part {offset / 4}: presentation mode {mode} is beyond 0-7.");
            if (!variants.TryGetValue((model, mode), out int variant))
            {
                variant = variants[(model, mode)] = models.Count;
                var block = geometry.Blocks[model]; var copy = new MeshBlock { Flags = block.Flags };
                foreach (var group in block.Groups)
                {
                    var scaled = new MeshGroup { Texture = group.Texture, Blend = group.Blend, Opacity = group.Opacity, Cull = group.Cull, Unshaded = true, Normals = new(group.Normals), Uv = new(group.Uv), Colors = new(group.Colors), Morphs = group.Morphs.ConvertAll(m => new List<double>(m)), EnvironmentNormals = group.EnvironmentNormals is null ? null : new(group.EnvironmentNormals), EnvironmentOrigin = group.EnvironmentOrigin, EnvironmentSize = group.EnvironmentSize };
                    foreach (double value in group.Vertices) scaled.Vertices.Add(value * scale);
                    copy.Groups.Add(scaled);
                }
                models.Add(new MeshModel { Blocks = [copy] }); modes.Add(mode);
            }
            objects.Add(new(100 + offset / 4, variant, [x / 64.0, -y / 64.0, z / 64.0], mode));
        }
        short P(int at) => BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(at));
        double[] target = [P(0x47c) / 64.0, -P(0x47e) / 64.0, P(0x480) / 64.0], eye = [P(0x482) / 64.0, -P(0x484) / 64.0, P(0x486) / 64.0];
        var (terrainVertices, terrainTriangles) = Terrain(config, arena);
        var pictures = new Dictionary<string, RgbaImage>(StringComparer.Ordinal);
        var layers = Layers(config, vram, pictures, arena);
        return new()
        {
            Arena = arena, Configuration = config, Vram = vram, Textures = textures, Geometry = geometry, Models = models, ModelModes = modes, Objects = objects,
            CameraTarget = target, CameraEye = eye, TerrainVertices = terrainVertices, TerrainTriangles = terrainTriangles, Layers = layers, LayerPictures = pictures, ModelParts = resource,
        };
    }

    private static (double[], int[]) Terrain(byte[] config, int arena)
    {
        int verticesAt = BinaryPrimitives.ReadInt32LittleEndian(config.AsSpan(0x50c)), trianglesAt = BinaryPrimitives.ReadInt32LittleEndian(config.AsSpan(0x510));
        if (verticesAt == 0 && trianglesAt == 0) return ([], []);
        if (!(0x514 <= verticesAt && verticesAt < trianglesAt && trianglesAt <= config.Length - 4) || (trianglesAt - verticesAt) % 8 != 0) throw new InvalidDataException($"Arena {arena} terrain offsets {verticesAt:#x}/{trianglesAt:#x} are invalid.");
        int vertexCount = (trianglesAt - verticesAt) / 8; var vertices = new double[vertexCount * 3];
        for (int index = 0; index < vertexCount; index++)
        {
            vertices[index * 3] = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(verticesAt + index * 8)) / 64.0;
            vertices[index * 3 + 1] = -BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(verticesAt + index * 8 + 2)) / 64.0;
            vertices[index * 3 + 2] = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(verticesAt + index * 8 + 4)) / 64.0;
        }
        int count = BinaryPrimitives.ReadInt32LittleEndian(config.AsSpan(trianglesAt));
        if (count <= 0 || trianglesAt + 4 + count * 14 > config.Length) throw new InvalidDataException($"Arena {arena} terrain has {count} triangles.");
        var triangles = new int[count * 7];
        for (int index = 0; index < count; index++)
        {
            int at = trianglesAt + 4 + index * 14;
            for (int k = 0; k < 6; k++) triangles[index * 7 + k] = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(at + k * 2));
            triangles[index * 7 + 6] = config[at + 12];
            for (int k = 0; k < 3; k++) if (triangles[index * 7 + k] < 0 || triangles[index * 7 + k] >= vertexCount) throw new InvalidDataException($"Arena {arena} terrain triangle {index} uses vertex {triangles[index * 7 + k]} of {vertexCount}.");
            for (int k = 3; k < 6; k++) if (triangles[index * 7 + k] < -1 || triangles[index * 7 + k] >= count) throw new InvalidDataException($"Arena {arena} terrain triangle {index} neighbour {triangles[index * 7 + k]} is outside {count}.");
        }
        return (vertices, triangles);
    }

    private static double[][] BandColors(byte[] config) => [Band(config, 0), Band(config, 1), Band(config, 2)];
    private static double[] Band(byte[] config, int band) => [config[0x458 + band * 4] / 255.0, config[0x459 + band * 4] / 255.0, config[0x45a + band * 4] / 255.0];

    /// <summary>The six 40-byte environment descriptors at config +0x360 (801e7580): anchor (3 x s32), then kind at +24.</summary>
    private static List<ArenaLayer> Layers(byte[] config, PsxVram vram, Dictionary<string, RgbaImage> pictures, int arena)
    {
        var layers = new List<ArenaLayer>();
        for (int index = 0; index < 6; index++)
        {
            int at = 0x360 + index * 40;
            int kind = BinaryPrimitives.ReadUInt16LittleEndian(config.AsSpan(at + 24));
            if (kind == 0) continue;
            // 801e7594..801e75a0: the kind word selects a handler from the table at 801e4000 only below 8; a larger word
            // (arena 20's descriptor 1 holds 1000) skips the descriptor (801e7804).
            if (kind >= 8) continue;
            int anchorY = BinaryPrimitives.ReadInt32LittleEndian(config.AsSpan(at + 4)), anchorZ = BinaryPrimitives.ReadInt32LittleEndian(config.AsSpan(at + 8));
            double height = -anchorY / 64.0, distance = anchorZ / 64.0;
            ushort W(int word) => BinaryPrimitives.ReadUInt16LittleEndian(config.AsSpan(at + 16 + word * 2));
            if (kind == 3)
            {
                int x = W(0), y = W(1), tile = W(2), altitude = W(3), cx = W(5), cy = W(6), spacing = W(7);
                if (tile == 0 || tile > 256 || (tile & (tile - 1)) != 0 || spacing == 0 || x % 64 != 0 || y % 256 != 0) throw new InvalidDataException($"Arena {arena} cloud plane {index}: tile {tile}, spacing {spacing} at ({x},{y}) is not a page-aligned power-of-two tile.");
                string name = $"clouds-{index}";
                pictures[name] = vram.DecodePage(x / 64 | y / 256 << 4, cy * 64 + cx / 16, 0, 0, tile, tile);
                short u = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(0x454)), v = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(0x456)), gain = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(0x452));
                var curve = new double[65][];
                for (int step = 0; step <= 64; step++)
                {
                    double pitch = -Math.PI / 2 + step * Math.PI / 64;
                    int source = (int)Math.Round(-pitch * 4096 / Math.Tau, MidpointRounding.ToEven);
                    double angle = Math.Truncate((double)((source - 256) * gain) / 512);
                    angle = Math.Truncate(angle * (1024 - Math.Abs(source)) / 1024);
                    curve[step] = [pitch, -angle * Math.Tau / 4096];
                }
                layers.Add(new ArenaGradient(height, distance, BandColors(config), null, 64));
                layers.Add(new ArenaCloudPlane(height, distance, name, altitude / 64.0, spacing * 2 / 64.0, [u * 60.0 / (16 * tile), v * 60.0 / (16 * tile)], curve));
                continue;
            }
            if (kind is not (1 or 2)) throw new InvalidDataException($"Arena {arena} environment descriptor {index} has kind {kind} (known: 1, 2 panorama, 3 cloud plane).");
            {
                int x = W(0), y = W(1), width = W(2), pixelHeight = W(3), cx = W(5), cy = W(6), depth = W(7), turns = W(8);
                if (depth != 1) throw new InvalidDataException($"Arena {arena} panorama {index} has colour depth {depth}; the panorama builder 800278f8 samples 8-bit pages.");
                if (width == 0 || pixelHeight <= 0 || pixelHeight > 256 - y % 256 || x + width / 2 > 1024 || y >= 512) throw new InvalidDataException($"Arena {arena} panorama {index} extent {width}x{pixelHeight} at ({x},{y}) leaves its page row.");
                // 800278f8: each strip starts at word x + texel/2 in the page holding it, at u = (word % 64) * 2 + texel % 2.
                string name = $"panorama-{index}"; var picture = new RgbaImage(width, pixelHeight);
                for (int left = 0; left < width;)
                {
                    int word = x + left / 2, u = word % 64 * 2 + left % 2, span = Math.Min(256 - u, width - left);
                    picture.Paste(vram.DecodePage(word / 64 | y / 256 << 4 | depth << 7, cy * 64 + cx / 16, u, y % 256, span, pixelHeight), left, 0);
                    left += span;
                }
                pictures[name] = picture;
                (double, double)? scaleBy = null;
                if (kind == 2)
                {
                    short lower = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(at + 34)), step = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(at + 36)), offset = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(at + 38));
                    if (step <= 0) throw new InvalidDataException($"Arena {arena} panorama {index} distance divisor {step} is not positive.");
                    scaleBy = (offset / 64.0, step / 64.0);
                    layers.Add(new ArenaGradient(height, distance, BandColors(config), lower / 256.0, null));
                }
                layers.Add(new ArenaPanorama(height, distance, name, width, pixelHeight, turns, scaleBy));
            }
        }
        return layers;
    }
}
