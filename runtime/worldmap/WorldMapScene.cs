// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Xeno.Disc;

namespace Xeno;

/// <summary>One terrain triangle of the map's walk surface: corner indices, neighbours across edges AB, BC, CA (-1 none),
/// the cell's material halfword and its passability for travel on foot. A split cell (two terrain types) carries the
/// half-plane of its split shape instead of one blocked value.</summary>
public sealed record WorldMapWalkTriangle(int A, int B, int C, int[] Neighbours, int Material, int? BlockedClasses, WorldMapWalkRegion? Region);
/// <summary>The split half-plane of a cell in engine units: normal {x, z}, origin {x, z}, blocked classes on each side.</summary>
public sealed record WorldMapWalkRegion(double NormalX, double NormalZ, double OriginX, double OriginZ, int PositiveBlocked, int NegativeBlocked);
/// <summary>One drawn landmark: its placement index, model block and decoded mesh block.</summary>
public sealed record WorldMapLandmark(int Placement, WorldMapPlacement Source, MeshBlock Block);

/// <summary>
/// The drawable map of one configuration decoded from the disc: VRAM from the map's TIM files (b+3, then b+2), the terrain
/// surface from the b+9 vertex words (heights, texture page/CLUT/UV/mirror/diagonal per cell), its walk surface with the
/// split half-planes of the travel-on-foot passability (80093f18, 80094060), the landmark models (metadata +0x04, the
/// field model format) at their placements, and the minimap background picture. Textures go through the one VRAM store
/// and picture set (<see cref="PsxVram"/>, <see cref="VramPictureSet"/>), landmark models through the one field model
/// decoder and mesh builder.
/// </summary>
public sealed class WorldMapScene
{
    /// <summary>Travel mode of the party on foot (the passability row its walk surface uses).</summary>
    public const int FootMode = 1;
    /// <summary>The scene object of terrain chunk <paramref name="chunk"/> (z * 16 + x).</summary>
    public static int TerrainObject(int chunk) => 2000 + chunk;

    /// <summary>800983a0, the terrain draw of every draw task: the 5 x 5 chunks (0x800 units) around the camera target's chunk
    /// (1f800040 / 1f800048 = -((target &gt;&gt; 12) &amp; 0x7ff) - 0x1000, stepped by 0x800 five times each way, 800984a0..800986d4);
    /// nothing beyond them is drawn. Yields each window cell's chunk (wrapped round the record's <paramref name="width"/> x
    /// <paramref name="depth"/> chunks) and how many map widths / depths it stands away from the chunk's own place.</summary>
    public static IEnumerable<(int Chunk, int ShiftX, int ShiftZ)> TerrainWindow(int targetX, int targetZ, int width, int depth)
    {
        int cx = targetX >> 11, cz = targetZ >> 11;
        for (int z = cz - 2; z <= cz + 2; z++)
            for (int x = cx - 2; x <= cx + 2; x++)
            {
                int wx = ((x % width) + width) % width, wz = ((z % depth) + depth) % depth;
                yield return (wz * 16 + wx, (x - wx) / width, (z - wz) / depth);
            }
    }
    /// <summary>Movement class the engine blocks on an impassable walk triangle.</summary>
    public const int BlockedClass = 4;

    public required WorldMapPackage Map { get; init; }
    public required PsxVram Vram { get; init; }
    public required VramPictureSet Pictures { get; init; }
    /// <summary>The terrain: one block per chunk (z * 16 + x, 2048 map units square), one group per texture page and CLUT, so the
    /// presentation can show only the chunks the terrain draw 800983a0 draws (<see cref="TerrainChunk"/>).</summary>
    public required MeshModel Terrain { get; init; }
    /// <summary>Walk surface vertices (engine units: x / 64, -height / 8, -z / 64) and triangles.</summary>
    public required List<double[]> WalkVertices { get; init; }
    public required List<WorldMapWalkTriangle> WalkTriangles { get; init; }
    public required List<WorldMapLandmark> Landmarks { get; init; }
    /// <summary>The minimap background (80073e30's semi-transparent abr 0 POLY_FT4): STP texels at alpha 128.</summary>
    public required RgbaImage MinimapPicture { get; init; }

    /// <summary>The record's VRAM: its texture files b+3 then b+2, each a packed list of TIMs uploaded at their stored
    /// rectangles.</summary>
    public static PsxVram LoadVram(XenoDisc disc, WorldMapPackage map)
    {
        var vram = new PsxVram();
        foreach (int number in new[] { 3, 2 })
        {
            var data = XenoDisc.Unpack(disc.File(map.Program.FileIndex(disc, map.Configuration, number)));
            foreach (int offset in ResourceContainer.Offsets(data, 0, int.MaxValue / 4, ascending: false)) vram.Upload(PsxTim.Read(data, offset));
        }
        return vram;
    }

    /// <summary>The landmark models alone, decoded as <see cref="Load"/> decodes them (same atlas names and layouts) into their own
    /// picture set: the packet writers' page and CLUT rewrites are drawn from it.</summary>
    public static (VramPictureSet Pictures, List<WorldMapLandmark> Landmarks) LoadLandmarks(XenoDisc disc, WorldMapPackage map)
    {
        var pictures = new VramPictureSet(LoadVram(disc, map)); return (pictures, BuildLandmarks(map, pictures));
    }

    public static WorldMapScene Load(XenoDisc disc, WorldMapPackage map)
    {
        var program = map.Program;
        var vram = LoadVram(disc, map);
        var pictures = new VramPictureSet(vram);
        var terrain = BuildTerrain(disc, map, pictures, out var vertices, out var triangles);
        var landmarks = BuildLandmarks(map, pictures);
        var minimap = program.Minimap;
        var background = vram.DecodePage(minimap.TexturePage, minimap.TextureClut, minimap.TextureUv.U, minimap.TextureUv.V, minimap.TextureUv.Width, minimap.TextureUv.Height, semiTransparent: true);
        return new() { Map = map, Vram = vram, Pictures = pictures, Terrain = terrain, WalkVertices = vertices, WalkTriangles = triangles, Landmarks = landmarks, MinimapPicture = background };
    }

    /// <summary>Terrain words: 256 chunks of four 9x9 tiles; a cell (row, column) of a tile uses the words at (row, column)
    /// to (row + 1, column + 1) for its corner heights (bits 0..7, signed, 8 to the engine unit) and the word at (row,
    /// column) for its texture: page bits 8..10 (0..3 at x 512 + page*128, 4..7 at x 384 + (page-4)*128, y 256), CLUT row
    /// 480 + bit 11, mirror bits 13 (u) and 14 (v), diagonal bit 15, u bits 16..19 and v bits 20..23 in 16-texel steps.</summary>
    private static MeshModel BuildTerrain(XenoDisc disc, WorldMapPackage map, VramPictureSet pictures, out List<double[]> vertices, out List<WorldMapWalkTriangle> triangles)
    {
        var raw = disc.File(map.Program.FileIndex(disc, map.Configuration, 9));
        var blocks = new List<MeshBlock>(); List<MeshGroup> groups = null!; Dictionary<string, MeshGroup> lookup = null!;
        vertices = new(); var ids = new Dictionary<(int, int, int), int>(); var edges = new Dictionary<(int, int), (int Triangle, int Side)>();
        var walk = new List<WorldMapWalkTriangle>();
        var program = map.Program;
        Span<int> corners = stackalloc int[4];
        var points = new double[4][]; var uv = new (int U, int V)[4];
        for (int chunk = 0; chunk < 256; chunk++)
        {
            int chunkX = chunk % 16, chunkZ = chunk / 16;
            groups = new(); lookup = new(StringComparer.Ordinal); blocks.Add(new MeshBlock { Groups = groups });
            for (int tile = 0; tile < 4; tile++)
            {
                int tileX = tile % 2, tileZ = tile / 2;
                uint Word(int index) => BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(chunk * 2048 + tile * 0x144 + index * 4));
                for (int row = 0; row < 8; row++) for (int column = 0; column < 8; column++)
                {
                    uint word = Word(row * 9 + column);
                    int page = (int)(word >> 8 & 7);
                    int status = page < 4 ? 128 | (512 + page * 128) / 64 : 128 | 16 | (384 + (page - 4) * 128) / 64;
                    string texture = pictures.Page(status, (480 + ((word & 0x800) != 0 ? 1 : 0)) * 64);
                    if (!lookup.TryGetValue(texture, out var group)) { group = new MeshGroup { Texture = texture, Cull = "none", Unshaded = true }; lookup[texture] = group; groups.Add(group); }
                    int u = (int)(word >> 12 & 240), v = (int)(word >> 16 & 240);
                    uv[0] = (u, v); uv[1] = (u + 15, v); uv[2] = (u, v + 15); uv[3] = (u + 15, v + 15);
                    int mirror = (int)(word >> 13 & 3);
                    if ((mirror & 1) != 0) { (uv[0], uv[1]) = (uv[1], uv[0]); (uv[2], uv[3]) = (uv[3], uv[2]); }
                    if ((mirror & 2) != 0) { (uv[0], uv[2]) = (uv[2], uv[0]); (uv[1], uv[3]) = (uv[3], uv[1]); }
                    int cellX = chunkX * 2048 + tileX * 1024 + column * 128, cellZ = chunkZ * 2048 + tileZ * 1024 + row * 128;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        int dx = corner & 1, dz = corner >> 1;
                        int height = (sbyte)(Word((row + dz) * 9 + column + dx) & 255);
                        int x = cellX + dx * 128, z = cellZ + dz * 128;
                        points[corner] = [x / 64.0, -height / 8.0, -z / 64.0];
                        if (!ids.TryGetValue((x, height, z), out int id)) { id = vertices.Count; ids[(x, height, z)] = id; vertices.Add(points[corner]); }
                        corners[corner] = id;
                    }
                    int material = map.Materials[(chunkZ * 16 + tileZ * 8 + row) * 256 + chunkX * 16 + tileX * 8 + column];
                    int low = material >> 4 & 7, high = material >> 7 & 7;
                    int?[] blocked = [map.MayEnter(FootMode, low) ? 0 : BlockedClass, map.MayEnter(FootMode, high) ? 0 : BlockedClass];
                    WorldMapWalkRegion? region = null; int? single = null;
                    if (low == high) single = blocked[0];
                    else
                    {
                        var (originX, originZ) = program.SplitOrigins[material & 15]; var (normalX, normalZ) = program.SplitNormals[material & 15];
                        region = new(normalX, -normalZ, cellX / 64.0 + originX / 32768.0, -cellZ / 64.0 - originZ / 32768.0, blocked[0]!.Value, blocked[1]!.Value);
                    }
                    int[][] order = (word & 0x8000) != 0 ? [[0, 3, 2], [0, 1, 3]] : [[0, 1, 2], [1, 3, 2]];
                    foreach (var triangle in order)
                    {
                        foreach (int corner in triangle)
                        {
                            group.Vertices.AddRange(points[corner]); group.Uv.Add(uv[corner].U / 256.0); group.Uv.Add(uv[corner].V / 256.0); group.Colors.AddRange([1, 1, 1, 1]);
                        }
                        int index = walk.Count; var neighbours = new[] { -1, -1, -1 }; int[] ids3 = [corners[triangle[0]], corners[triangle[1]], corners[triangle[2]]];
                        walk.Add(new(ids3[0], ids3[1], ids3[2], neighbours, material, single, region));
                        for (int side = 0; side < 3; side++)
                        {
                            int a = ids3[side], b = ids3[(side + 1) % 3]; var edge = a < b ? (a, b) : (b, a);
                            if (edges.Remove(edge, out var other)) { walk[other.Triangle].Neighbours[other.Side] = index; neighbours[side] = other.Triangle; }
                            else edges[edge] = (index, side);
                        }
                    }
                }
            }
        }
        triangles = walk;
        var model = new MeshModel(); model.Blocks.AddRange(blocks);
        return model;
    }

    /// <summary>The landmark model (metadata +0x04, field model format; 80084710 addresses block +0x10 + model * 0x38) drawn
    /// at every placement the draw loop does not skip (800849bc: instance +0 nonzero; the program's init hides the
    /// instance <see cref="WorldMapProgram.HiddenPlacement"/>).</summary>
    private static List<WorldMapLandmark> BuildLandmarks(WorldMapPackage map, VramPictureSet pictures)
    {
        var model = FieldModelDecoder.Decode(map.Section("models").ToArray());
        var meshes = FieldModelMeshes.Build(model, pictures);
        var landmarks = new List<WorldMapLandmark>();
        for (int index = 0; index < map.Placements.Length; index++)
        {
            if (index == map.Program.HiddenPlacement) continue;
            var placement = map.Placements[index];
            if ((uint)placement.Model >= (uint)meshes.Blocks.Count) throw new InvalidDataException($"World-map {map.Configuration} placement {index} names model block {placement.Model} of {meshes.Blocks.Count}.");
            landmarks.Add(new(index, placement, meshes.Blocks[placement.Model]));
        }
        foreach (var block in meshes.Blocks) foreach (var group in block.Groups) { group.Cull = "none"; group.Unshaded = true; }
        return landmarks;
    }
}
