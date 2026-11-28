// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Disc;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>
/// The one builder from a decoded rig (<see cref="GearRigData"/>: field rigs, party Gear battle banks, enemy Gears) to the
/// engine's rig scene (<see cref="FieldScene.PrepareRigBank"/>): a root "Gear" node with the configuration scale and the
/// model yaw, one "Bone{i}" node per bone link under its parent, holding the base pose (pose 0: rotation x/y/z with 4096
/// per turn, x and z negated, and translation source/64 with y flipped, as the bones are drawn), and a "Part{i}" mesh of
/// the bone's model block. Meshes go through the scene's one model builder (<see cref="FieldScene.LoadModels"/>) from the
/// one model decoder's groups (<see cref="FieldDiscDocument.Models"/>), textured from the rig's VRAM pictures. The single
/// AnimationPlayer the engine requires holds no clips: the rig's poses and mecha programs are the Gear action
/// interpreter's to play.
/// </summary>
public static class GearRigScene
{
    /// <summary>The yaw every Gear model is drawn with (the converter's model_yaw, pi).</summary>
    public const double ModelYaw = Math.PI;

    public const string RootAnchor = "Record0";
    /// <summary>The node of skeleton record <paramref name="record"/> (0 the root, n bone n-1), as the rig's anchors name it.</summary>
    public static string RecordAnchor(int record) => record == 0 ? RootAnchor : $"Bone{record - 1}";

    public static Node3D Build(GearRigData rig, FieldScene scene)
    {
        var pose = rig.BasePose();
        var links = new (int Model, int Parent)[rig.Bones.Length];
        for (int index = 0; index < links.Length; index++) links[index] = (rig.Bones[index].Model, rig.Bones[index].Parent);
        return Build(rig.Geometry, rig.Textures, links,
            index => (Rotation(pose.Rotations[index, 0], pose.Rotations[index, 1], pose.Rotations[index, 2]), new Vector3(pose.Translations[index, 0] / 64f, -pose.Translations[index, 1] / 64f, pose.Translations[index, 2] / 64f)),
            (float)rig.Scale, new Quaternion(Vector3.Up, (float)ModelYaw), scene, $"Rig {rig.Resource}");
    }

    /// <summary>The builder itself: <paramref name="links"/> are each bone's model block (-1 none) and parent (-1 the
    /// root), <paramref name="rest"/> each bone's drawn rotation and position, <paramref name="scale"/> and
    /// <paramref name="orientation"/> the root's. Returns the root with the base pose; <paramref name="what"/> names the
    /// rig in errors.</summary>
    public static Node3D Build(MeshModel geometry, VramPictureSet pictures, IReadOnlyList<(int Model, int Parent)> links, Func<int, (Quaternion Rotation, Vector3 Position)> rest, float scale, Quaternion orientation, FieldScene scene, string what)
    {
        int blocks = geometry.Blocks.Count;
        var models = new List<MeshModel>(blocks);
        foreach (var block in geometry.Blocks) models.Add(new MeshModel { Blocks = { block } });
        var timing = LoadTimings.Measure("rig_textures");
        var textures = new GDictionary();
        foreach (var (name, picture) in pictures.Pictures) textures[name] = FieldDiscDocument.Texture(picture);
        timing.Dispose(); timing = LoadTimings.Measure("rig_models");
        int first = scene.ModelMeshes.Count;
        var loaded = scene.LoadModels(FieldDiscDocument.Models(models, null), textures); timing.Dispose();
        if (loaded != Error.Ok || scene.ModelMeshes.Count != first + blocks) throw new InvalidOperationException($"{what}: its model blocks did not build ({loaded}).");
        var root = new Node3D { Name = "Gear", Scale = Vector3.One * scale, Quaternion = orientation };
        var bones = new Node3D[links.Count];
        for (int index = 0; index < bones.Length; index++)
        {
            var (rotation, position) = rest(index);
            bones[index] = new Node3D { Name = $"Bone{index}", Quaternion = rotation, Position = position };
        }
        for (int index = 0; index < bones.Length; index++)
        {
            int parent = links[index].Parent;
            if (parent >= bones.Length || parent == index) throw new InvalidOperationException($"{what}: bone {index} names parent {parent}.");
            (parent >= 0 ? bones[parent] : root).AddChild(bones[index]);
            int model = links[index].Model;
            if (model < 0) continue;
            if (model >= blocks) throw new InvalidOperationException($"{what}: bone {index} draws model block {model} of {blocks}.");
            bones[index].AddChild(new MeshInstance3D { Name = $"Part{index}", Mesh = scene.ModelMeshes[first + model] });
        }
        // Skeleton record 0's frame (the root's drawing matrix +0c), an anchor like the bones' (record n = Bone{n-1}).
        root.AddChild(new Node3D { Name = RootAnchor });
        root.AddChild(new AnimationPlayer { Name = "AnimationPlayer" });
        return root;
    }

    /// <summary>
    /// Shows a skeleton's live pose (the Gear interpreter's records n+1 = Bone n): rotation +54..+58, translation
    /// +5c..+64 (source units, /64 with y flipped) and scale +4c..+50 (4096 = 1) on the bone nodes <see cref="Build"/> made.
    /// Record 0 (the root) is placed by its owner (the battle combatant, the field actor). A record's model shows while its
    /// +7 is set.
    /// </summary>
    public static void Pose(Node3D root, Xeno.Battle.GearSkeleton skeleton)
    {
        for (int record = 1; record < skeleton.Count; record++)
        {
            if (root.FindChild($"Bone{record - 1}", true, false) is not Node3D bone) throw new InvalidOperationException($"Rig has no Bone{record - 1} for skeleton record {record}.");
            const int r = Xeno.Battle.GearSkeleton.Rotation, t = Xeno.Battle.GearSkeleton.Translation, k = Xeno.Battle.GearSkeleton.Scale;
            bone.Quaternion = Rotation(skeleton.S16(record, r), skeleton.S16(record, r + 2), skeleton.S16(record, r + 4));
            bone.Position = new Vector3(skeleton.S32(record, t) / 64f, -skeleton.S32(record, t + 4) / 64f, skeleton.S32(record, t + 8) / 64f);
            bone.Scale = new Vector3(skeleton.S16(record, k) / 4096f, skeleton.S16(record, k + 2) / 4096f, skeleton.S16(record, k + 4) / 4096f);
            // The record's model is drawn while its +7 is set (a record's own flag; its children keep theirs).
            if (bone.GetNodeOrNull<MeshInstance3D>($"Part{record - 1}") is { } part) part.Visible = skeleton.U8(record, 7) != 0;
        }
    }

    /// <summary>
    /// A record's drawing matrix (the GTE matrix the mecha code draws the record's model with: rotation and scale, 4096 = 1,
    /// and translation in source units, e.g. the root's +0c of 801dc5c0, <see cref="Field.FieldGearRigs.RecordFrame"/>) as
    /// the transform that places the record's node in the converted world: the same reflection the meshes and bones are
    /// converted with ((x, -y, z) / 64), i.e. the matrix's rows and columns of y negated and the translation /64 with y
    /// flipped; nothing else (no model yaw: a body placed by its own drawing matrix is drawn as retail draws it).
    /// </summary>
    public static Transform3D Frame(Xeno.Field.GteMatrix m)
    {
        static float E(Xeno.Field.GteMatrix m, int row, int column) => m[row, column] / 4096f * (row == 1 ? -1 : 1) * (column == 1 ? -1 : 1);
        var basis = new Basis(new Vector3(E(m, 0, 0), E(m, 1, 0), E(m, 2, 0)), new Vector3(E(m, 0, 1), E(m, 1, 1), E(m, 2, 1)), new Vector3(E(m, 0, 2), E(m, 1, 2), E(m, 2, 2)));
        return new Transform3D(basis, new Vector3(m.TX / 64f, -m.TY / 64f, m.TZ / 64f));
    }

    /// <summary>A bone rotation (x, y, z in 4096 per turn) as drawn: x and z negated, composed as the converter's
    /// half-angle product (sx cy cz + cx sy sz, cx sy cz - sx cy sz, cx cy sz + sx sy cz, cx cy cz - sx sy sz).</summary>
    public static Quaternion Rotation(int x, int y, int z)
    {
        double hx = -x * Math.Tau / 8192, hy = y * Math.Tau / 8192, hz = -z * Math.Tau / 8192;
        double sx = Math.Sin(hx), sy = Math.Sin(hy), sz = Math.Sin(hz), cx = Math.Cos(hx), cy = Math.Cos(hy), cz = Math.Cos(hz);
        return new Quaternion((float)(sx * cy * cz + cx * sy * sz), (float)(cx * sy * cz - sx * cy * sz), (float)(cx * cy * sz + sx * sy * cz), (float)(cx * cy * cz - sx * sy * sz));
    }
}
