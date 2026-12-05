// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battling;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// 800848f4's test before it draws a landmark instance (80084c1c..80084c64): the instance's whole translation (its place
/// (x, y, -(+0x10)) carried through every instance it hangs from: parent rotation +0x20 times it plus the parent's place,
/// 80084a54..80084ba8), less the camera target (x - 8009be28, -z - 8009be30, the short way round the map 80093534, z negated
/// back, 80084bb4..80084bf0), turned by the view 8009c808 (CompMatrix 8004931c, SetTransMatrix 80049f8c), is projected by
/// RTPS of (0, 0, 0) (1f8000a0, cleared at 80084978..8008498c); a FLAG summary bit 31 (80084c4c) or SZ3 &gt;= 0xd80
/// (80084c60) skips the model draw 8002c700.
/// </summary>
public static class WorldMapLandmarkCull
{
    public const int FarDepth = 0xd80;

    public static bool Drawn(WorldMapPackage map, WorldMapLandmarkInstance[] instances, int index, in BattlingMatrix view, int targetX, int targetZ, int h, int offsetY)
    {
        var origin = Origin(map, instances, index, view, targetX, targetZ, h, offsetY);
        return (origin.Flag & 0x80000000) == 0 && origin.Z < FarDepth;
    }

    /// <summary>The RTPS at 80084c30 of the instance's origin.</summary>
    public static GteProjection Origin(WorldMapPackage map, WorldMapLandmarkInstance[] instances, int index, in BattlingMatrix view, int targetX, int targetZ, int h, int offsetY)
    {
        var instance = instances[index];
        int x = instance.X, y = instance.Y, z = -instance.Z;
        for (int parent = instance.Parent, depth = 0; parent >= 0; parent = instances[parent].Parent)
        {
            if (++depth > instances.Length) throw new System.InvalidOperationException($"Landmark instance {index}: its parents (+0x50) form a loop.");
            var p = instances[parent];
            // MVMVA (sf 1, rotation +0x20, TR the parent's place +0x34..+0x3c) of the child's place as a short vector (80084b70..80084b9c).
            var moved = BattlingMath.ApplyShort(p.Rotation, (short)x, (short)y, (short)z, false);
            x = unchecked(moved.X + p.X); y = unchecked(moved.Y + p.Y); z = unchecked(moved.Z - p.Z);
        }
        int dx = x - targetX, dz = -z - targetZ;
        WorldMapSeaObjects.WrapUnits(map, ref dx, ref dz);
        BattlingMath.Apply(view, new BattlingVector(dx, y, -dz), out var turned);
        var matrix = new GteMatrix(0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0x1000, unchecked(turned.X + view.Tx), unchecked(turned.Y + view.Ty), unchecked(turned.Z + view.Tz));
        return FieldProjection.Rtps(matrix, (0, 0, 0), h, WorldMapParticleDraw.OffsetX, offsetY);
    }
}
