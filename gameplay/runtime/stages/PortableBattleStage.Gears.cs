// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Numerics;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Stages;

public sealed partial class PortableBattleStage
{
    private readonly List<(int Slot, GearRigData Rig)> _gearRigs = new();
    private Matrix4x4[] _boneWorld = new Matrix4x4[64];

    private void CollectGearRigs()
    {
        _gearRigs.Clear();
        var gears = Playback.Gears;
        if (gears == null) return;
        for (int slot = 0; slot < gears.Rigs.Length; slot++)
        {
            if (gears.Rigs[slot] is { } rig)
                _gearRigs.Add((slot, rig));
        }
    }

    private void SyncGears()
    {
        var gears = Playback.Gears;
        if (gears == null || _gearRigs.Count == 0) return;
        for (int i = 0; i < _gearRigs.Count; i++)
        {
            var (slot, rig) = _gearRigs[i];
            var controller = gears.Controllers[slot];
            if (controller == null)
            {
                for (int b = 0; b < rig.Bones.Length; b++)
                {
                    string id = $"gear_{slot}_b{b}";
                    if (_mount.Field.HasActor(id))
                        _mount.Field.SetActorVisible(id, false);
                }
                continue;
            }
            var s = controller.Skeleton;
            int count = Math.Min(rig.Bones.Length + 1, s.Count);
            if (_boneWorld.Length < count) _boneWorld = new Matrix4x4[count];
            var world = _boneWorld;

            // Record 0: root drawing matrix (+0c) + combatant position
            var m = s.Matrix(0, 0x0c);
            const int tOff = GearSkeleton.Translation;
            float rx = s.S32(0, tOff) / 64f;
            float ry = -s.S32(0, tOff + 4) / 64f;
            float rz = s.S32(0, tOff + 8) / 64f;
            world[0] = GteRootMatrix(m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22, rx, ry, rz);

            const int rOff = GearSkeleton.Rotation;
            const int kOff = GearSkeleton.Scale;
            for (int record = 1; record < count; record++)
            {
                int b = record - 1;
                var q = BoneRotation(s.S16(record, rOff), s.S16(record, rOff + 2), s.S16(record, rOff + 4));
                var pos = new Vector3(s.S32(record, tOff) / 64f, -s.S32(record, tOff + 4) / 64f, s.S32(record, tOff + 8) / 64f);
                var scl = new Vector3(s.S16(record, kOff) / 4096f, s.S16(record, kOff + 2) / 4096f, s.S16(record, kOff + 4) / 4096f);
                var local = Matrix4x4.CreateScale(scl) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(pos);
                int parentRecord = rig.Bones[b].Parent >= 0 && rig.Bones[b].Parent + 1 < record ? rig.Bones[b].Parent + 1 : 0;
                world[record] = local * world[parentRecord];

                string id = $"gear_{slot}_b{b}";
                if (!_mount.Field.HasActor(id)) continue;
                bool visible = s.U8(record, 7) != 0;
                _mount.Field.SetActorVisible(id, visible);
                if (!visible) continue;

                var w = world[record];
                var basis = new Matrix4x4(
                    w.M11, w.M12, w.M13, 0f,
                    w.M21, w.M22, w.M23, 0f,
                    w.M31, w.M32, w.M33, 0f,
                    0f, 0f, 0f, 1f);
                _mount.Field.SetActorBasisTransform(id, new Vector3(w.M41, w.M42, w.M43), basis);
            }
        }
    }

    private static Matrix4x4 GteRootMatrix(
        int m00, int m01, int m02,
        int m10, int m11, int m12,
        int m20, int m21, int m22,
        float tx, float ty, float tz)
    {
        // Row-vector Matrix4x4: row 0 = X axis (col 0 of GTE), row 1 = Y axis (col 1), row 2 = Z axis (col 2), with Y negated
        return new Matrix4x4(
             m00 / 4096f, -m10 / 4096f,  m20 / 4096f, 0f,
            -m01 / 4096f,  m11 / 4096f, -m21 / 4096f, 0f,
             m02 / 4096f, -m12 / 4096f,  m22 / 4096f, 0f,
             tx,           ty,           tz,          1f);
    }

    private static Quaternion BoneRotation(int x, int y, int z)
    {
        double hx = -x * Math.Tau / 8192.0, hy = y * Math.Tau / 8192.0, hz = -z * Math.Tau / 8192.0;
        double sx = Math.Sin(hx), sy = Math.Sin(hy), sz = Math.Sin(hz);
        double cx = Math.Cos(hx), cy = Math.Cos(hy), cz = Math.Cos(hz);
        return new Quaternion(
            (float)(sx * cy * cz + cx * sy * sz),
            (float)(cx * sy * cz - sx * cy * sz),
            (float)(cx * cy * sz + sx * sy * cz),
            (float)(cx * cy * cz - sx * sy * sz));
    }
}
