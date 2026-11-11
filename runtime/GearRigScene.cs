using Godot;
using System;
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

    public static Node3D Build(GearRigData rig, FieldScene scene)
    {
        int blocks = rig.Geometry.Blocks.Count;
        var models = new System.Collections.Generic.List<MeshModel>(blocks);
        foreach (var block in rig.Geometry.Blocks) models.Add(new MeshModel { Blocks = { block } });
        var textures = new GDictionary();
        foreach (var (name, picture) in rig.Textures.Pictures) textures[name] = FieldDiscDocument.Texture(picture);
        int first = scene.ModelMeshes.Count;
        var loaded = scene.LoadModels(FieldDiscDocument.Models(models, null), textures);
        if (loaded != Error.Ok || scene.ModelMeshes.Count != first + blocks) throw new InvalidOperationException($"Rig {rig.Resource}: its model blocks did not build ({loaded}).");
        var root = new Node3D { Name = "Gear", Scale = Vector3.One * (float)rig.Scale, Quaternion = new Quaternion(Vector3.Up, (float)ModelYaw) };
        var pose = rig.BasePose();
        var bones = new Node3D[rig.Bones.Length];
        for (int index = 0; index < bones.Length; index++)
        {
            int rx = pose.Rotations[index, 0], ry = pose.Rotations[index, 1], rz = pose.Rotations[index, 2];
            bones[index] = new Node3D
            {
                Name = $"Bone{index}", Quaternion = Rotation(rx, ry, rz),
                Position = new Vector3(pose.Translations[index, 0] / 64f, -pose.Translations[index, 1] / 64f, pose.Translations[index, 2] / 64f),
            };
        }
        for (int index = 0; index < bones.Length; index++)
        {
            int parent = rig.Bones[index].Parent;
            if (parent >= bones.Length || parent == index) throw new InvalidOperationException($"Rig {rig.Resource}: bone {index} names parent {parent}.");
            (parent >= 0 ? bones[parent] : root).AddChild(bones[index]);
            int model = rig.Bones[index].Model;
            if (model < 0) continue;
            if (model >= blocks) throw new InvalidOperationException($"Rig {rig.Resource}: bone {index} draws model block {model} of {blocks}.");
            bones[index].AddChild(new MeshInstance3D { Name = $"Part{index}", Mesh = scene.ModelMeshes[first + model] });
        }
        root.AddChild(new AnimationPlayer { Name = "AnimationPlayer" });
        return root;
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
