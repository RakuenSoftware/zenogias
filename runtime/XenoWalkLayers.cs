using System;
using Godot;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>Source walkmesh-layer selection of a moving body (80084b88..80084e8c, after the per-layer moves).
/// The walkmesh component's first word (800afb54, stored by 800711cc) counts the layers; the bodies use layers
/// 0..count-2. For each one 8007d3d4 finds the body's triangle and its height; a layer whose script-entity flags4
/// bit L is set (opcode 1f bits 0-2, 80084c2c..80084c88) has no height, and so has a triangle whose material word
/// carries 0x800000 unless flags4 bit L+3 makes that layer unrestricted (8007d6f8..8007d780). If any layer has no
/// triangle under the body at all (8007d3d4 returns -1) the selection is skipped. The heights are sorted from the
/// highest surface down (two bubble passes over three entries, 80084c8c..80084d20).
/// When the body is above its current layer's surface or jumping/falling (flags0 0x1800), it takes the highest
/// surface at or below it (80084da4..80084dfc); otherwise it keeps its layer. Then a current triangle whose
/// material word has bit 0x4 moves it to the next higher surface in that order (80084e44..80084e8c): the
/// step-on edges of raised platforms such as the 74 lift.</summary>
public sealed class XenoWalkLayers
{
    private readonly uint[][] _materials;
    private XenoWalkLayers(uint[][] materials) { _materials = materials; }

    public static XenoWalkLayers Load(GDictionary document)
    {
        using var layers = document["walkmeshes"].AsGodotArray(); var materials = new uint[layers.Count][];
        for (int layer = 0; layer < layers.Count; layer++)
        {
            using var source = layers[layer].AsGodotDictionary(); using var triangles = source["triangles"].AsGodotArray();
            materials[layer] = new uint[triangles.Count];
            for (int index = 0; index < triangles.Count; index++)
            {
                using var face = triangles[index].AsGodotDictionary();
                materials[layer][index] = face.TryGetValue("material", out var word) ? unchecked((uint)word.AsInt64()) : 0;
            }
        }
        return new(materials);
    }

    /// <summary>The triangle's material word has the step-on bit 0x4 (80084e4c).</summary>
    public bool StepsUp(int layer, int triangle) => (uint)layer < (uint)_materials.Length && (uint)triangle < (uint)_materials[layer].Length && (_materials[layer][triangle] & 4) != 0;

    /// <summary>A body standing at this triangle's centre would be lifted by its step-on bit: another of the bodies'
    /// layers has a surface with height above it there.</summary>
    public bool LiftsAt(FieldScene scene, int layer, int triangle)
    {
        if (!StepsUp(layer, triangle)) return false;
        var layers = scene.WalkmeshLayers; int count = Math.Min(layers.Length, _materials.Length) - 1; var face = layers[layer].Triangles[triangle];
        var centre = (layers[layer].Vertices[face.Vertices[0]] + layers[layer].Vertices[face.Vertices[1]] + layers[layer].Vertices[face.Vertices[2]]) / 3;
        for (int other = 0; other < count; other++)
        {
            if (other == layer) continue; int found = Locate(layers[other], centre);
            if (found >= 0 && (_materials[other][found] & 0x800000) == 0 && Height(layers[other], found, centre) > centre.Y) return true;
        }
        return false;
    }

    /// <summary>Applies the selection to the controlled body after its move; returns the layer it stands on.</summary>
    public int Select(FieldScene scene, string actor, bool airborne)
    {
        var layers = scene.WalkmeshLayers; int count = Math.Min(layers.Length, _materials.Length) - 1;
        if (count <= 0 || !scene.Actors.TryGetValue(actor, out var body)) return scene.ActorWalkmeshes.GetValueOrDefault(actor);
        int current = scene.ActorWalkmeshes.GetValueOrDefault(actor); if ((uint)current >= (uint)count) return current;
        Span<float> heights = stackalloc float[4]; Span<int> order = stackalloc int[4]; Span<int> triangles = stackalloc int[4];
        for (int layer = 0; layer < 4; layer++) { heights[layer] = float.NegativeInfinity; order[layer] = layer; triangles[layer] = -1; }
        var point = body.Position; var rules = scene.ActorCollisionLayers.GetValueOrDefault(actor);
        for (int layer = 0; layer < count && layer < 4; layer++)
        {
            int triangle = layer == current && scene.PlayerTriangle >= 0 ? scene.PlayerTriangle : Locate(layers[layer], point);
            if (triangle < 0) return current;
            triangles[layer] = triangle;
            bool blocked = (_materials[layer][triangle] & 0x800000) != 0 && rules?.Unrestricted(layer) != true;
            if (rules?.Disabled(layer) != true && !blocked) heights[layer] = Height(layers[layer], triangle, point);
        }
        // Highest surface first (source: smallest Y first), as the two bubble passes leave the first three entries.
        for (int pass = 0; pass < 2; pass++)
            for (int index = 0; index < 2; index++)
                if (heights[index + 1] > heights[index]) { (heights[index], heights[index + 1]) = (heights[index + 1], heights[index]); (order[index], order[index + 1]) = (order[index + 1], order[index]); }
        float own = float.NegativeInfinity; int position = 0;
        for (int index = 0; index < count; index++) if (order[index] == current) { own = heights[index]; position = index; }
        int selected = current;
        if (point.Y > own + .0001f || airborne)
        {
            position = -1;
            for (int index = 0; index < count; index++) if (heights[index] > float.NegativeInfinity && heights[index] <= point.Y + .0001f) { selected = order[index]; position = index; break; }
            if (position < 0) return current;
        }
        if (position > 0 && triangles[selected] >= 0 && (_materials[selected][triangles[selected]] & 4) != 0) selected = order[position - 1];
        if (selected != current) scene.SetActorWalkmesh(actor, selected, requireSurface: false);
        return selected;
    }

    // 8007b1c4 order: the first triangle containing the point (edges inclusive), no material test.
    private static int Locate(WalkSurface layer, Vector3 point)
    {
        for (int index = 0; index < layer.Triangles.Length; index++)
        {
            var triangle = layer.Triangles[index];
            var a = layer.Vertices[triangle.Vertices[0]]; var b = layer.Vertices[triangle.Vertices[1]]; var c = layer.Vertices[triangle.Vertices[2]];
            if (Edge(a, b, point) >= 0 && Edge(b, c, point) >= 0 && Edge(c, a, point) >= 0) return index;
        }
        return -1;
    }

    private static float Height(WalkSurface layer, int index, Vector3 point)
    {
        var triangle = layer.Triangles[index];
        var a = layer.Vertices[triangle.Vertices[0]]; var b = layer.Vertices[triangle.Vertices[1]]; var c = layer.Vertices[triangle.Vertices[2]];
        float determinant = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z); if (Mathf.Abs(determinant) < .000001f) return a.Y;
        float u = ((b.Z - c.Z) * (point.X - c.X) + (c.X - b.X) * (point.Z - c.Z)) / determinant, v = ((c.Z - a.Z) * (point.X - c.X) + (a.X - c.X) * (point.Z - c.Z)) / determinant;
        return a.Y * u + b.Y * v + c.Y * (1 - u - v);
    }

    private static float Edge(Vector3 p0, Vector3 p1, Vector3 point)
        => p0.Z * p1.X + p1.Z * point.X + point.Z * p0.X - p0.Z * point.X - p1.Z * p0.X - point.Z * p1.X;
}
