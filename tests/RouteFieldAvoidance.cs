// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Disc;
using Xeno.Field;
namespace Xeno.Tests;
/// <summary>Normal-pad navigation around round actors. Reads the native contact geometry; never steps or mutates the interpreter.</summary>
internal static class RouteFieldAvoidance
{
    private readonly record struct Circle(int Actor, double X, double Z, double Radius);
    /// <summary>Keep the selected heading unless a round actor blocks its short approach. Models/boxes retain their own
    /// geometry and explicit actor targets retain their native arrival/facing policy. Null preserves existing steering.</summary>
    internal static string? Alternative(IFieldHost host, FieldInterpreter vm, FieldWalkmesh? mesh, Fixed3 position,
        IReadOnlyDictionary<string, (double X, double Z)> directions, string selected, double aimX, double aimZ,
        int targetActor, out int obstacle)
    {
        obstacle = -1;
        int controlled = host.ControlledActor;
        var body = vm.Entities[controlled]; var words = host.Actor(controlled);
        if (host.PartyActorsSuspended || (body.Flags0 & 0x41880) != 0 || (words.Material & 0x400000) != 0 || words.Carrier != 0xff || !directions.TryGetValue(selected, out var desired)) return null;
        double x = position.X / 65536.0, z = position.Z / 65536.0;
        int feet = (short)(position.Y >> 16), head = feet - words.Height;
        var circles = new List<Circle>();
        for (int a = 0; a < vm.Entities.Length; a++)
        {
            if (a == controlled || a == targetActor) continue;
            var other = vm.Entities[a];
            // 800842b8 handles model polygons; 8008237c handles boxes. Neither is a round NPC footprint.
            if ((other.Flags0 & 0x2081) != 0 || (other.Flags4 & 0x80) != 0 || !host.TryActorPosition(a, out var at)) continue;
            var actor = host.Actor(a); int bottom = (short)(at.Y >> 16), top = bottom - actor.Height;
            // 80084438..80084520: passed above/below, or able to stand on its top, is not a horizontal obstruction.
            if (bottom < head || feet < top + 16 || (other.Flags4 & 0x800000) != 0) continue;
            circles.Add(new(a, (short)(unchecked(at.X + actor.Velocity.X) >> 16), (short)(unchecked(at.Z + actor.Velocity.Z) >> 16), words.Radius + actor.Radius));
        }
        if (circles.Count == 0) return null;
        double horizon = Math.Max(16, (int)words.Radius); // one body radius ahead, including ordinary 16-unit running strides
        int Blocked((double X, double Z) way)
        {
            double length = Math.Sqrt(way.X * way.X + way.Z * way.Z); if (length < 1e-6) return -1;
            double dx = way.X / length * horizon, dz = way.Z / length * horizon;
            foreach (var c in circles)
            {
                double t = Math.Clamp(((c.X - x) * dx + (c.Z - z) * dz) / (horizon * horizon), 0, 1);
                double ox = x + t * dx - c.X, oz = z + t * dz - c.Z;
                if (ox * ox + oz * oz < c.Radius * c.Radius) return c.Actor;
            }
            return -1;
        }
        obstacle = Blocked(desired); if (obstacle < 0) return null;
        bool Floor((double X, double Z) way)
        {
            if (mesh == null) return true;
            int layer = host.ActorLayer(controlled);
            if ((uint)layer >= (uint)mesh.Layers.Length - 1) return false;
            var walk = mesh.Layers[layer]; double length = Math.Sqrt(way.X * way.X + way.Z * way.Z);
            double dx = way.X / length, dz = way.Z / length;
            uint classes = body.Flags0 >> 8 & 7; bool free = ((body.Flags4 >> (layer + 3)) & 1) != 0;
            // Parallel side segments keep the actual radius at BOTH ends; this is a conservative floor check only
            // for a local NPC detour, not a second movement/collision implementation.
            for (int d = 0; d <= (int)Math.Ceiling(horizon); d++)
                foreach (int side in new[] { -1, 0, 1 })
                {
                    int px = (int)Math.Round(x + dx * d - dz * words.Radius * side), pz = (int)Math.Round(z + dz * d + dx * words.Radius * side);
                    int tri = walk.Surface(px, pz, out int y); if (tri < 0) return false;
                    uint material = mesh.Materials[walk.Triangles[tri].Material];
                    if (!free && ((material & 0x800000) != 0 || (classes & (material >> 5)) != 0 || (material & 0x400000) != 0 && y < feet - 10)) return false;
                }
            return true;
        }
        string? picked = null; double score = double.MinValue;
        foreach (var pair in directions)
        {
            var way = pair.Value; double length = Math.Sqrt(way.X * way.X + way.Z * way.Z);
            if (length < 1e-6 || Blocked(way) >= 0 || !Floor(way)) continue;
            double next = (way.X * aimX + way.Z * aimZ) / length;
            if (next > score) { score = next; picked = pair.Key; }
        }
        return picked;
    }
}
