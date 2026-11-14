using Xeno.Battling;
using Xeno.Field;
using Xeno.Disc;
using System;
using System.Collections.Generic;
namespace Xeno.Tests;
/// <summary>Test-player arrival geometry. The original interpreter still owns facing, eligibility and Talk execution.</summary>
internal static class RouteFieldTalk
{
    // A doorway's centre can be outside the walkmesh. Intersect its native Talk volume with each body
    // triangle instead; A* still owns material/reachability and the original VM still owns actual Talk.
    internal static Dictionary<int, RouteFieldTrigger.Goal> Candidates(WalkmeshLayer[] layers, IFieldHost host, int target)
    {
        var result = new Dictionary<int, RouteFieldTrigger.Goal>();
        var at = host.ActorPosition(target); var box = host.Actor(target); var player = host.Actor(host.ControlledActor);
        int bx = (short)(at.X >> 16), bz = (short)(at.Z >> 16), bottom = (short)(at.Y >> 16);
        for (int layer = 0; layer < layers.Length - 1; layer++)
        {
            var walk = layers[layer];
            for (int triangle = 0; triangle < walk.Triangles.Length; triangle++)
            {
                var t = walk.Triangles[triangle];
                RouteFieldTrigger.Point Vertex(int i) => new(walk.Vertices[i * 3], walk.Vertices[i * 3 + 2]);
                bool Valid(int x, int z)
                {
                    int p = WalkmeshLayer.Pack(x, z);
                    if (BattlingMath.NormalClip(walk.Packed(t.A), walk.Packed(t.B), p) < 0 ||
                        BattlingMath.NormalClip(walk.Packed(t.B), walk.Packed(t.C), p) < 0 ||
                        BattlingMath.NormalClip(walk.Packed(t.C), walk.Packed(t.A), p) < 0) return false;
                    return BoxReached(host, target, new(x << 16, walk.Height(triangle, x, z) << 16, z << 16));
                }
                if (Valid(bx, bz)) { result[layer << 16 | triangle] = new(bx, bz, true); continue; }
                var a = Vertex(t.A); var b = Vertex(t.B); var c = Vertex(t.C);
                double determinant = (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X);
                if (Math.Abs(determinant) < 1e-9) continue;
                double ay = walk.Vertices[t.A * 3 + 1], by = walk.Vertices[t.B * 3 + 1], cy = walk.Vertices[t.C * 3 + 1];
                double dx = ((by - ay) * (c.Z - a.Z) - (cy - ay) * (b.Z - a.Z)) / determinant;
                double dz = ((b.X - a.X) * (cy - ay) - (c.X - a.X) * (by - ay)) / determinant;
                double Y(RouteFieldTrigger.Point p) => ay + dx * (p.X - a.X) + dz * (p.Z - a.Z);
                var polygon = new List<RouteFieldTrigger.Point> { a, b, c };
                polygon = RouteFieldTrigger.Clip(polygon, p => p.X - (bx - box.Width - 16));
                polygon = RouteFieldTrigger.Clip(polygon, p => bx + box.Width + 16 - p.X);
                polygon = RouteFieldTrigger.Clip(polygon, p => p.Z - (bz - box.Depth - 16));
                polygon = RouteFieldTrigger.Clip(polygon, p => bz + box.Depth + 16 - p.Z);
                polygon = RouteFieldTrigger.Clip(polygon, p => Y(p) - (bottom - box.Height));
                polygon = RouteFieldTrigger.Clip(polygon, p => bottom + player.Height - Y(p));
                if (polygon.Count < 3) continue;
                double area = 0, sx = 0, sz = 0;
                for (int i = 0; i < polygon.Count; i++)
                {
                    var p = polygon[i]; var q = polygon[(i + 1) % polygon.Count]; double cross = p.X * q.Z - q.X * p.Z;
                    area += cross; sx += (p.X + q.X) * cross; sz += (p.Z + q.Z) * cross;
                }
                if (Math.Abs(area) < 1e-8) continue;
                int cx = (int)Math.Round(sx / (3 * area)), cz = (int)Math.Round(sz / (3 * area));
                bool found = false;
                for (int radius = 0; radius <= 2 && !found; radius++)
                    for (int ox = -radius; ox <= radius && !found; ox++) for (int oz = -radius; oz <= radius; oz++)
                        if (Math.Max(Math.Abs(ox), Math.Abs(oz)) == radius && Valid(cx + ox, cz + oz))
                        { result[layer << 16 | triangle] = new(cx + ox, cz + oz, true); found = true; break; }
            }
        }
        return result;
    }

    // 80083c14/8008237c: boxes use their full half-extents widened by16, not distance to the talk hotspot.
    // Unlike round actors, ForwardX/Z affect the facing direction but do not move the box.
    internal static bool BoxReached(IFieldHost host, int target, Fixed3 position)
    {
        var at=host.ActorPosition(target);var box=host.Actor(target);var player=host.Actor(host.ControlledActor);
        int x=(short)(position.X>>16),z=(short)(position.Z>>16),feet=(short)(position.Y>>16);
        int bx=(short)(at.X>>16),bz=(short)(at.Z>>16),bottom=(short)(at.Y>>16);
        if(bottom<feet-player.Height || feet<bottom-box.Height)return false;
        // Preserve the source's packed signed coordinates, including the low-half carry across Z=0.
        int point=unchecked((x<<16)+z),left=unchecked((bx-box.Width-16)<<16),right=unchecked((bx+box.Width+16)<<16);
        int far=bz+box.Depth+16,near=bz-box.Depth-16;
        int a=unchecked(left+far),b=unchecked(right+far),c=unchecked(right+near),d=unchecked(left+near);
        return BattlingMath.NormalClip(a,b,point)>=0 && BattlingMath.NormalClip(b,c,point)>=0 &&
            BattlingMath.NormalClip(c,d,point)>=0 && BattlingMath.NormalClip(d,a,point)>=0;
    }
}
