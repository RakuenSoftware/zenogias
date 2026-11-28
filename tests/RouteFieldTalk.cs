// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battling;
using Xeno.Field;
using Xeno.Disc;
using System;
using System.Collections.Generic;
namespace Xeno.Tests;
/// <summary>Test-player arrival geometry. The original interpreter still owns facing, eligibility and Talk execution.</summary>
internal static class RouteFieldTalk
{
    // A Talk hotspot can be outside the walkmesh. Intersect its native box or round volume with each body
    // triangle instead; A* still owns material/reachability and the original VM still owns actual Talk.
    internal static Dictionary<int, RouteFieldTrigger.Goal> Candidates(WalkmeshLayer[] layers, IFieldHost host, int target, bool round = false)
    {
        var result = new Dictionary<int, RouteFieldTrigger.Goal>();
        var at = host.ActorPosition(target); var box = host.Actor(target); var player = host.Actor(host.ControlledActor);
        int bx = (short)(at.X >> 16) + (round ? box.ForwardX : 0), bz = (short)(at.Z >> 16) + (round ? box.ForwardZ : 0), bottom = (short)(at.Y >> 16);
        int reach = round ? RoundReach(host, target) - 2 : 0;
        if (round && reach <= 0) return result;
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
                    var point = new Fixed3(x << 16, walk.Height(triangle, x, z) << 16, z << 16);
                    return round ? RoundReached(host, target, point, 2) : BoxReached(host, target, point);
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
                if (round)
                {
                    // Inscribed half-planes stay inside the original circle; final admission uses native squared distance.
                    foreach (var side in CircleSides)
                        polygon = RouteFieldTrigger.Clip(polygon, p => reach * CircleSupport - (p.X - bx) * side.X - (p.Z - bz) * side.Z);
                }
                else
                {
                    polygon = RouteFieldTrigger.Clip(polygon, p => p.X - (bx - box.Width - 16));
                    polygon = RouteFieldTrigger.Clip(polygon, p => bx + box.Width + 16 - p.X);
                    polygon = RouteFieldTrigger.Clip(polygon, p => p.Z - (bz - box.Depth - 16));
                    polygon = RouteFieldTrigger.Clip(polygon, p => bz + box.Depth + 16 - p.Z);
                }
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

    private const int CircleSideCount = 48;
    private static readonly double CircleSupport = Math.Cos(Math.PI / CircleSideCount);
    private static readonly (double X, double Z)[] CircleSides = MakeCircleSides();
    private static (double X, double Z)[] MakeCircleSides()
    {
        var result = new (double, double)[CircleSideCount];
        for (int i = 0; i < result.Length; i++)
        { double angle = (i + .5) * Math.Tau / result.Length; result[i] = (Math.Cos(angle), Math.Sin(angle)); }
        return result;
    }

    // 80083df8: signed-halfword deltas are squared by the original SQR; forward words move only the round hotspot.
    internal static int RoundReach(IFieldHost host, int target) => Math.Abs((int)(short)(host.Actor(host.ControlledActor).Radius + host.Actor(target).Radius + 0x20));
    internal static bool RoundReached(IFieldHost host, int target, Fixed3 position, int margin = 0)
    {
        var at = host.ActorPosition(target); var actor = host.Actor(target); var player = host.Actor(host.ControlledActor);
        int feet = (short)(position.Y >> 16), bottom = (short)(at.Y >> 16);
        if (bottom < feet - player.Height || feet < bottom - actor.Height) return false;
        int dx = (short)((short)(at.X >> 16) - (short)(position.X >> 16) + actor.ForwardX);
        int dz = (short)((short)(at.Z >> 16) - (short)(position.Z >> 16) + actor.ForwardZ);
        int reach = RoundReach(host, target) - margin;
        return reach > 0 && unchecked(dx * dx + dz * dz) < reach * reach;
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
