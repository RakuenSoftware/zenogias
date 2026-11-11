using Godot;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    /// <summary>Opcode 19 (8009e4bc -> 8009e574) grounds the actor through 8007b1c4: the first triangle of the layer, in
    /// index order, whose three edge tests (GTE NCLIP of corner, corner, point) are all non-negative, with no material
    /// test, so a body placed on an unwalkable doorway triangle still takes its height. When no triangle holds the point
    /// the routine returns zeroes (8007b444..8007b450) and the actor's height becomes 0.</summary>
    internal static Error GroundActorOnSource(FieldScene scene, string actorId)
    {
        if (!scene.Actors.TryGetValue(actorId, out var actor)) return Error.DoesNotExist;
        int index = scene.ActorWalkmeshes.GetValueOrDefault(actorId);
        if ((uint)index >= (uint)scene.WalkmeshLayers.Length) return Error.InvalidData;
        var layer = scene.WalkmeshLayers[index]; var point = actor.Position; float height = 0;
        foreach (var triangle in layer.Triangles)
        {
            var a = layer.Vertices[triangle.Vertices[0]]; var b = layer.Vertices[triangle.Vertices[1]]; var c = layer.Vertices[triangle.Vertices[2]];
            if (Edge(a, b, point) < 0 || Edge(b, c, point) < 0 || Edge(c, a, point) < 0) continue;
            float determinant = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
            if (Mathf.Abs(determinant) < .000001f) { height = a.Y; break; }
            float u = ((b.Z - c.Z) * (point.X - c.X) + (c.X - b.X) * (point.Z - c.Z)) / determinant, v = ((c.Z - a.Z) * (point.X - c.X) + (a.X - c.X) * (point.Z - c.Z)) / determinant;
            height = a.Y * u + b.Y * v + c.Y * (1 - u - v); break;
        }
        return scene.SetActorPosition(actorId, new(point.X, height, point.Z));
    }

    // NCLIP with SXY = (z, x): z0*x1 + z1*x2 + z2*x0 - z0*x2 - z1*x0 - z2*x1 for corners (p0, p1) and the point.
    private static float Edge(Vector3 p0, Vector3 p1, Vector3 point)
        => p0.Z * p1.X + p1.Z * point.X + point.Z * p0.X - p0.Z * point.X - p1.Z * p0.X - point.Z * p1.X;
}
