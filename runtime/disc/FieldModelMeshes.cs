// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Disc;

/// <summary>Triangle lists of one material, flat arrays (3 floats per position/normal, 2 per UV, 4 per colour).</summary>
public sealed class MeshGroup
{
    public string Texture = "";
    public string Blend = "opaque";
    public double Opacity = 1.0;
    public string? Cull;
    public bool Unshaded;
    /// <summary>Textured flat records (FT3 / FT4: mesh records 1, 5, 9, 0xd): the ones the depth-cued draw columns 4 / 5
    /// draw with DPCS (8002ef0c, 8002f0e4, 8002fcfc, 8002ff0c); every other record draws as in column 0.</summary>
    public bool DepthCued;
    public List<double> Vertices = new(), Normals = new(), Uv = new(), Colors = new();
    public List<List<double>> Morphs = new();
    /// <summary>Environment-mapped groups: per-vertex view normals (4096 = 1) and the map's place in its atlas.</summary>
    public List<double>? EnvironmentNormals;
    /// <summary>The normal the GTE lights each vertex by when the model is drawn lit (x, y, z per vertex, converted axes, 4096 =
    /// 1, lengths as retail keeps them): a Gouraud record's vertex normal, else its face normal (<see cref="FieldModelMeshes.FaceNormal"/>).</summary>
    public List<double> LightNormals = new();
    /// <summary>Per vertex, the corners of the primitive it belongs to (four x, y, z in engine units; a triangle repeats its
    /// third): the ordering table places the whole primitive from them (FieldScene's "order_corners").</summary>
    public List<double> OrderCorners = new();
    /// <summary>Records a column-1 object relights every frame (0..3, 8, 9 of a lit build; see FieldModelMeshes.Build): drawn
    /// shaded by the scene's vertex light over <see cref="LightNormals"/>, their colours being what the light multiplies (1 on a
    /// textured record: NCS / NCT give IR' / 16 as the packet colour; primitive colour / 510 on an untextured one: NCCS / NCCT
    /// give the colour times IR' / 4096).</summary>
    public bool MatrixLit;
    public double[] EnvironmentOrigin = [0, 0], EnvironmentSize = [1, 1];
    /// <summary>Original TMD primitive/corner and blend gain per emitted vertex; absent for ordinary field geometry.</summary>
    public List<(int Primitive, int Corner, double Gain)> PacketCorners = new();
    public int VertexCount => Vertices.Count / 3;
}

public sealed class MeshBlock
{
    public List<MeshGroup> Groups = new();
    public int Flags;
}

public sealed class MeshModel
{
    public List<MeshBlock> Blocks = new();
}

/// <summary>
/// Builds drawable triangle groups from decoded field models: positions in engine units (source / 64, y up), one group
/// per page rectangle and blend, then the rectangles of each page packed into one atlas with edge gutters so filtering
/// never crosses into a neighbouring picture. Shared by every field.
/// </summary>
public static class FieldModelMeshes
{
    private static readonly string[] BlendNames = ["mix", "add", "subtract", "add"];

    /// <param name="fullPages">Draw with whole 256x256 pages instead of rectangles (models whose UVs scroll).</param>
    /// <param name="unwrittenColour">The objects drawing this model have build mode 0 (object flags &amp; 0xc clear, 800714b0):
    /// the FT3 / FT4 builders (8002d814, 8002d530) then write no colour into the packet (only its code byte, 8002d958), so
    /// the drawn colour is the allocator's cleared word: 0, texture modulation by black.</param>
    /// <param name="litBuild">The objects drawing this model have a lit build mode (object flags &amp; 0xc set): they draw in
    /// column 1 (80073e38), which lights records 0..3, 8 and 9 again every frame with the object's rotation
    /// (<see cref="MeshGroup.MatrixLit"/>).</param>
    /// <remarks>With <paramref name="lighting"/> (a field's own models) every colour is the GTE's: the groups are unshaded
    /// and carry the built packet colours, except the column-1 records, which the scene's vertex light draws.</remarks>
    public static MeshModel Build(FieldModel model, VramPictureSet textures, bool fullPages = false, (int X, int Y)? textureOrigin = null, FieldLighting? lighting = null, bool unwrittenColour = false, bool litBuild = false)
    {
        var result = new MeshModel();
        foreach (var block in model.Blocks) result.Blocks.Add(BuildBlock(block, textures, fullPages, textureOrigin, lighting, unwrittenColour, litBuild));
        if (fullPages) return result;
        Pack(result, textures);
        return result;
    }

    private static int Relocate(int page, (int X, int Y)? origin) => origin is { } o ? (page & ~31) | (o.X / 64 & 15) | ((o.Y & 256) >> 4) : page;

    private static MeshBlock BuildBlock(FieldModelBlock block, VramPictureSet textures, bool fullPages, (int X, int Y)? textureOrigin, FieldLighting? lighting, bool unwrittenColour, bool litBuild)
    {
        var groups = new List<MeshGroup>(); var lookup = new Dictionary<(string, string, double, bool, bool, bool, bool), MeshGroup>();
        int shapes = block.Morphs.Length;
        var morphValues = new double[shapes][];
        for (int shape = 0; shape < shapes; shape++)
        {
            var values = morphValues[shape] = new double[block.VertexCount * 3];
            var morph = block.Morphs[shape];
            for (int entry = 0; entry < morph.VertexIndices.Length; entry++)
            {
                int vertex = morph.VertexIndices[entry];
                values[vertex * 3] = morph.Offsets[entry * 3] / 64.0; values[vertex * 3 + 1] = -morph.Offsets[entry * 3 + 1] / 64.0; values[vertex * 3 + 2] = morph.Offsets[entry * 3 + 2] / 64.0;
            }
        }
        MeshGroup Group(string texture, string blend, double opacity, bool environment, bool unshaded = false, bool cued = false, bool matrixLit = false)
        {
            var key = (texture, blend, opacity, environment, unshaded, cued, matrixLit);
            if (lookup.TryGetValue(key, out var found)) return found;
            var group = new MeshGroup { Texture = texture, Blend = blend, Opacity = opacity, EnvironmentNormals = environment ? new() : null, Unshaded = unshaded, DepthCued = cued, MatrixLit = matrixLit };
            for (int shape = 0; shape < shapes; shape++) group.Morphs.Add(new());
            lookup[key] = group; groups.Add(group); return group;
        }
        double[] FlatNormal(FieldPrimitive primitive)
        {
            var v = block.Vertices; int a = primitive.I0 * 3, b = primitive.I1 * 3, c = primitive.I2 * 3;
            double e1x = v[b] - v[a], e1y = v[b + 1] - v[a + 1], e1z = v[b + 2] - v[a + 2], e2x = v[c] - v[a], e2y = v[c + 1] - v[a + 1], e2z = v[c + 2] - v[a + 2];
            double nx = e1y * e2z - e1z * e2y, ny = e1z * e2x - e1x * e2z, nz = e1x * e2y - e1y * e2x, length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (length > 0) { nx /= length; ny /= length; nz /= length; } else { nx = 0; ny = 1; nz = 0; }
            // Reflecting y reverses winding; negating x and z keeps the source face's front.
            return [-nx, ny, -nz];
        }
        void AddVertex(MeshGroup group, int vertex, FieldPrimitive primitive)
        {
            group.Vertices.Add(block.Vertices[vertex * 3] / 64.0); group.Vertices.Add(-block.Vertices[vertex * 3 + 1] / 64.0); group.Vertices.Add(block.Vertices[vertex * 3 + 2] / 64.0);
            for (int corner = 0; corner < 4; corner++)
            {
                int at = primitive.Index(Math.Min(corner, primitive.Corners - 1));
                group.OrderCorners.Add(block.Vertices[at * 3] / 64.0); group.OrderCorners.Add(-block.Vertices[at * 3 + 1] / 64.0); group.OrderCorners.Add(block.Vertices[at * 3 + 2] / 64.0);
            }
            for (int shape = 0; shape < shapes; shape++) { var values = morphValues[shape]; group.Morphs[shape].Add(values[vertex * 3]); group.Morphs[shape].Add(values[vertex * 3 + 1]); group.Morphs[shape].Add(values[vertex * 3 + 2]); }
        }
        bool AddNormal(MeshGroup group, int vertex)
        {
            double nx = block.Normals[vertex * 3], ny = block.Normals[vertex * 3 + 1], nz = block.Normals[vertex * 3 + 2], length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (length == 0) return false;
            group.Normals.Add(nx / length); group.Normals.Add(-ny / length); group.Normals.Add(nz / length); return true;
        }
        foreach (var primitive in block.Primitives)
        {
            if (primitive.Environment)
            {
                int status = Relocate(primitive.TexturePage, textureOrigin);
                var group = Group(fullPages ? textures.Page(status, primitive.Clut, (0, 0, 128, 128)) : textures.PageName(status, primitive.Clut, (0, 0, 128, 128)), "opaque", 1.0, true, lighting != null);
                var flat = FlatNormal(primitive);
                for (int corner = 0; corner < 3; corner++)
                {
                    int vertex = primitive.Index(corner); AddVertex(group, vertex, primitive);
                    if (!AddNormal(group, vertex)) group.Normals.AddRange(flat);
                    group.EnvironmentNormals!.Add(block.Normals[vertex * 3] / 4096.0); group.EnvironmentNormals.Add(-block.Normals[vertex * 3 + 1] / 4096.0); group.EnvironmentNormals.Add(block.Normals[vertex * 3 + 2] / 4096.0);
                    // A zero view normal samples texel (0x40, 0x40) of the 128-texel map.
                    group.LightNormals.AddRange([0, 0, 0]);
                    group.Uv.Add(64.0 / 128); group.Uv.Add(64.0 / 128);
                    group.Colors.AddRange([1, 1, 1, 1]);
                }
                continue;
            }
            int corners = primitive.Corners, page = Relocate(primitive.TexturePage, textureOrigin);
            int left = 0, top = 0, width = 1, height = 1;
            if (primitive.Textured)
            {
                left = top = 255; int right = 0, bottom = 0;
                for (int corner = 0; corner < corners; corner++) { var (u, v) = primitive.Uv(corner); left = Math.Min(left, u); top = Math.Min(top, v); right = Math.Max(right, u); bottom = Math.Max(bottom, v); }
                width = right - left + 1; height = bottom - top + 1;
            }
            else { left = top = 0; width = height = 1; }
            if (fullPages) { left = top = 0; width = height = 256; }
            // Packed models (all but whole-page ones) only name their rectangles here: Pack decodes them into the atlas.
            string texture = !primitive.Textured ? "" : fullPages ? textures.Page(page, primitive.Clut, (left, top, width, height)) : textures.PageName(page, primitive.Clut, (left, top, width, height));
            int blendMode = primitive.SemiTransparent ? page >> 5 & 3 : -1;
            string blend = blendMode < 0 ? "opaque" : BlendNames[blendMode];
            // Mode 3 adds a quarter of the source: a textured group carries it as its opacity (the add blend scales the source by
            // it), so a colour that replaces the packet's (the depth cue) keeps it; an untextured one in its colour.
            double opacity = blendMode == 0 ? 0.5 : blendMode == 3 && primitive.Textured ? 0.25 : 1.0, gain = blendMode == 3 && !primitive.Textured ? 0.25 : 1.0;
            bool flatTextured = primitive.Textured && (primitive.MeshType & 2) == 0;
            double[] color = primitive.Textured ? (flatTextured && unwrittenColour && !primitive.RawTexture ? [0, 0, 0, 1] : [1, 1, 1, 1]) : [(primitive.Command & 255) / 255.0, (primitive.Command >> 8 & 255) / 255.0, (primitive.Command >> 16 & 255) / 255.0, 1];
            color = [color[0] * gain, color[1] * gain, color[2] * gain, color[3]];
            // A raw-textured primitive (command bit 0) draws its texels as they are: the GPU ignores its colour, so neither
            // the back colour (fe 3f) nor any light reaches it.
            bool raw = primitive.Textured && primitive.RawTexture;
            // Column 1 (a lit build) relights records 0..3, 8 and 9 every frame: 8002ed20 F3 / 8002f8d0 F4 NCCS and 8002f2e0 FT3 /
            // 8002fae8 FT4 NCS of the face normal, 8002f6b4 G3 NCCT and 8002f4b4 GT3 NCT of the vertex normals; G4 / GT4 (0xa, 0xb)
            // keep their built colours. Every other field group is unshaded: its packet colour is the built one.
            bool matrixLit = lighting != null && litBuild && primitive.MeshType is 0 or 1 or 2 or 3 or 8 or 9 && !raw;
            var target = Group(texture, blend, opacity, false, lighting != null && !matrixLit || raw, flatTextured, matrixLit);
            if (raw) color = [1, 1, 1, 1];
            if (matrixLit) color = primitive.Textured ? [1, 1, 1, 1] : [(primitive.Command & 255) / 510.0 * gain, (primitive.Command >> 8 & 255) / 510.0 * gain, (primitive.Command >> 16 & 255) / 510.0 * gain, 1];
            var flatNormal = FlatNormal(primitive);
            bool vertexNormals = (block.Flags & 0x10) != 0 && block.SeparateNormals;
            ReadOnlySpan<int> order = corners == 4 ? [0, 1, 2, 3, 2, 1] : [0, 1, 2];
            // The lit draw (8002f2e0 NCS, 8002f4b4 NCT): a Gouraud record reads its vertices' normals (8002f550: the normal array at
            // the vertex index), the others the face normal built with the packets (8002d8dc -> 8002db84, one per primitive).
            bool gouraud = (primitive.MeshType & 2) != 0;
            var face = gouraud ? default : FaceNormal(block.Vertices, primitive.I0, primitive.I1, primitive.I2);
            foreach (int corner in order)
            {
                int vertex = primitive.Index(corner); AddVertex(target, vertex, primitive);
                if (primitive.PacketIndex >= 0) target.PacketCorners.Add((primitive.PacketIndex, corner, gain));
                if (gouraud) target.LightNormals.AddRange([block.Normals[vertex * 3] / 4096.0, -block.Normals[vertex * 3 + 1] / 4096.0, block.Normals[vertex * 3 + 2] / 4096.0]);
                else target.LightNormals.AddRange([face.X / 4096.0, -face.Y / 4096.0, face.Z / 4096.0]);
                if (!vertexNormals || !AddNormal(target, vertex)) target.Normals.AddRange(flatNormal);
                // The packet's own texel coordinates (texel u at u / width): the scenes address them as the GPU does (FieldScene.SetAffineTextures).
                if (primitive.Textured) { var (u, v) = primitive.Uv(corner); target.Uv.Add((double)(u - left) / width); target.Uv.Add((double)(v - top) / height); }
                else { target.Uv.Add(0); target.Uv.Add(0); }
                if (lighting != null && (primitive.MeshType & 2) != 0 && !raw && !matrixLit)
                {
                    // Gouraud records are lit per vertex when built: G3/G4 NormalColorCol3 (NCCT 8004a280) with the
                    // primitive colour, GT3/GT4 NormalColor3 (NCT 8004a1b8) as texture modulation (128 = 1).
                    var lit = lighting.Light(block.Normals[vertex * 3], block.Normals[vertex * 3 + 1], block.Normals[vertex * 3 + 2],
                        primitive.Textured ? null : ((int)(primitive.Command & 255), (int)(primitive.Command >> 8 & 255), (int)(primitive.Command >> 16 & 255)));
                    double scale = primitive.Textured ? 128.0 : 255.0;
                    target.Colors.AddRange([lit.R / scale * gain, lit.G / scale * gain, lit.B / scale * gain, 1]);
                }
                else target.Colors.AddRange(color);
            }
        }
        return new() { Groups = groups, Flags = block.Flags };
    }

    /// <summary>
    /// Kernel 8002db84, a face's normal as the packet builder stores it (source axes, 4096 = 1): OuterProduct0 (8004a4d8) of
    /// v2 - v0 and v1 - v0, each component divided (truncating) by SquareRoot0 (80048c4c) of the largest magnitude
    /// (8002dc9c), then VectorNormalS (80048d68).
    /// </summary>
    public static (int X, int Y, int Z) FaceNormal(short[] vertices, int i0, int i1, int i2)
    {
        var e1 = new Xeno.Battling.BattlingVector(vertices[i1 * 3] - vertices[i0 * 3], vertices[i1 * 3 + 1] - vertices[i0 * 3 + 1], vertices[i1 * 3 + 2] - vertices[i0 * 3 + 2]);
        var e2 = new Xeno.Battling.BattlingVector(vertices[i2 * 3] - vertices[i0 * 3], vertices[i2 * 3 + 1] - vertices[i0 * 3 + 1], vertices[i2 * 3 + 2] - vertices[i0 * 3 + 2]);
        var cross = Xeno.Battling.BattlingMath.OuterProduct0(e2, e1);
        int x = cross.X, y = cross.Y, z = cross.Z, ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
        // 8002dc9c: x unless y or z is larger, then y unless z is larger, else z (the signed value; its magnitude is rooted).
        int largest = ax >= ay && ax >= az ? x : ay >= az ? y : z;
        int root = Xeno.Battling.BattlingMath.SquareRoot0(Math.Abs(largest));
        if (root == 0) return (0, 0, 0);
        Xeno.Battling.BattlingMath.Normalize(x / root, y / root, z / root, out var normal);
        return (normal.X, normal.Y, normal.Z);
    }

    /// <summary>
    /// Packs every page rectangle of the model into one atlas per (page, CLUT): rows by descending height then name,
    /// 16-pixel cells (8-pixel gutter each side), power-of-two sizes; then merges groups that now share a picture.
    /// </summary>
    private static void Pack(MeshModel model, VramPictureSet textures)
    {
        var pages = new List<((int, int) Page, Dictionary<string, (int U, int V, int W, int H)> Tiles)>();
        foreach (var block in model.Blocks)
            foreach (var group in block.Groups)
            {
                if (group.Texture == "") continue;
                var (status, clut, rect) = VramPictureSet.Parse(group.Texture);
                int at = pages.FindIndex(entry => entry.Page == (status, clut));
                if (at < 0) { pages.Add(((status, clut), new(StringComparer.Ordinal))); at = pages.Count - 1; }
                pages[at].Tiles[group.Texture] = rect ?? (0, 0, 256, 256);
            }
        var packed = new Dictionary<string, (string Atlas, int X, int Y, int W, int H, int Width, int Height)>(StringComparer.Ordinal);
        foreach (var ((status, clut), tiles) in pages)
        {
            var ordered = tiles.OrderBy(entry => -entry.Value.H).ThenBy(entry => entry.Key, StringComparer.Ordinal).ToList();
            long area = tiles.Values.Sum(t => (long)(t.W + 16) * (t.H + 16));
            int widest = Math.Max(tiles.Values.Max(t => t.W + 16), (int)Math.Ceiling(Math.Sqrt(area)));
            int width = PowerOfTwo(widest);
            int x = 0, y = 0, row = 0; var regions = new List<VramPictureSet.Region>(); var positions = new List<(string, int, int, int, int)>();
            foreach (var (key, (u, v, w, h)) in ordered)
            {
                if (x + w + 16 > width) { x = 0; y += row; row = 0; }
                positions.Add((key, x + 8, y + 8, w, h)); regions.Add(new(u, v, w, h, x, y)); x += w + 16; row = Math.Max(row, h + 16);
            }
            int height = 1 << BitLength(Math.Max(1, y + row - 1));
            string atlas = textures.Atlas(status, clut, new(width, height, regions.ToArray()), regionPictures: false);
            foreach (var (key, px, py, w, h) in positions) packed[key] = (atlas, px, py, w, h, width, height);
        }
        foreach (var block in model.Blocks)
        {
            var merged = new List<MeshGroup>(); var lookup = new Dictionary<(string, string, double, string?, bool, bool, bool, bool), MeshGroup>();
            foreach (var group in block.Groups)
            {
                if (group.Texture != "")
                {
                    var (atlas, x, y, w, h, width, height) = packed[group.Texture];
                    for (int index = 0; index < group.Uv.Count; index += 2) { group.Uv[index] = (x + group.Uv[index] * w) / width; group.Uv[index + 1] = (y + group.Uv[index + 1] * h) / height; }
                    group.Texture = atlas;
                    if (group.EnvironmentNormals != null) { group.EnvironmentOrigin = [(double)x / width, (double)y / height]; group.EnvironmentSize = [(double)w / width, (double)h / height]; }
                }
                var key = (group.Texture, group.Blend, group.Opacity, group.Cull, group.EnvironmentNormals != null, group.Unshaded, group.DepthCued, group.MatrixLit);
                if (!lookup.TryGetValue(key, out var target)) { lookup[key] = group; merged.Add(group); continue; }
                target.Vertices.AddRange(group.Vertices); target.Normals.AddRange(group.Normals); target.LightNormals.AddRange(group.LightNormals); target.OrderCorners.AddRange(group.OrderCorners); target.Uv.AddRange(group.Uv); target.Colors.AddRange(group.Colors);
                if (group.EnvironmentNormals != null) target.EnvironmentNormals!.AddRange(group.EnvironmentNormals);
                for (int shape = 0; shape < target.Morphs.Count && shape < group.Morphs.Count; shape++) target.Morphs[shape].AddRange(group.Morphs[shape]);
            }
            block.Groups = merged;
        }
        foreach (string key in packed.Keys) textures.Remove(key);
    }

    private static int BitLength(int value) => value <= 0 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)value);
    private static int PowerOfTwo(int value) => 1 << BitLength(value - 1);
}
