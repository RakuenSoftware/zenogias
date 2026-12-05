// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battling;

/// <summary>One skeleton bone as the hierarchy node holds it: the parent bone (-1 hangs from the root node), the
/// rotation words (node +0x44) and the translation words (node +0x2c). The Gear file gives the rest values
/// (8008b38c); the motion stepper 8008b730 overwrites all six every frame.</summary>
public struct BattlingBone
{
    public short Parent;
    public short RotationX, RotationY, RotationZ;
    public short TranslationX, TranslationY, TranslationZ;
}

/// <summary>The per-frame hierarchy traversal 8008a7e0 for one Gear, reduced to the model-space matrices (node
/// +0x4c) that the simulation reads for joint positions (80073b7c adds the fighter position to them).
/// <para>Root node (type 2): local = RotMatrix(root rotation) (8003f738), its columns scaled by the root scale
/// (800731f8; 80078f48 stores the Gear's parameter word +0x20 there, 0x1000 = 1.0), translation zero.</para>
/// <para>Bone node: local = RotMatrix(rotation) with the s16 translation sign-extended (80049d9c), world =
/// CompMatrix(parent world, local) (8004931c).</para>
/// The traversal is depth first; a bone depends on its parent only, so bones are evaluated in index order,
/// which requires every parent to precede its children (true of all 49 Gears).</summary>
public sealed class BattlingPose
{
    /// <summary>Rotation and translation words per bone; write the motion values here before Update.</summary>
    public readonly BattlingBone[] Bones;
    /// <summary>Model-space matrix per bone (node +0x4c) after Update.</summary>
    public readonly BattlingMatrix[] World;
    /// <summary>The root node's model-space matrix (scaled rotation, zero translation) after Update.</summary>
    public BattlingMatrix Root;
    /// <summary>Root node rotation (node +0x44): the fighter's facing.</summary>
    public short RootRotationX, RootRotationY, RootRotationZ;
    /// <summary>Root node scale (payload +0x10), 0x1000 = 1.0 as 80089e74 creates it.</summary>
    public short ScaleX=0x1000, ScaleY=0x1000, ScaleZ=0x1000;

    public BattlingPose(ReadOnlySpan<BattlingBone> rest)
    {
        for (int bone=0;bone<rest.Length;bone++)
            if (rest[bone].Parent<-1 || rest[bone].Parent>=bone) throw new ArgumentException("A Battling bone must follow its parent.",nameof(rest));
        Bones=rest.ToArray(); World=new BattlingMatrix[rest.Length];
    }

    /// <summary>8008a7e0 for the root node and every bone.</summary>
    public void Update()
    {
        BattlingMatrix local=default;
        BattlingMath.RotMatrix(RootRotationX,RootRotationY,RootRotationZ,ref local);
        BattlingMath.ScaleColumns(ref local,ScaleX,ScaleY,ScaleZ);
        Root=local;
        var bones=Bones; var world=World;
        for (int index=0;index<bones.Length;index++)
        {
            ref readonly BattlingBone bone=ref bones[index];
            BattlingMath.RotMatrix(bone.RotationX,bone.RotationY,bone.RotationZ,ref local);
            local.Tx=bone.TranslationX; local.Ty=bone.TranslationY; local.Tz=bone.TranslationZ;
            if (bone.Parent<0) BattlingMath.Compose(in Root,in local,out world[index]);
            else BattlingMath.Compose(in world[bone.Parent],in local,out world[index]);
        }
    }
}
