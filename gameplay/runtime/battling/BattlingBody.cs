// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battling;

/// <summary>
/// A fighter's model hierarchy (fighter +0x5c): the node words the motion stepper writes, the model-space matrices
/// of the last hierarchy traversal, the hidden flags of the model nodes and the motion in progress.
/// <para>Retail keeps one motion record per animation slot (root payload +8, 0x14 bytes each). A record is
/// rewound (8008b0d8) whenever its slot starts (80074d54) and only the current animation's record is stepped, so one
/// counter stands for all of them. The stepper's own track state is replaced by the installed per-frame channel
/// values (tests/validate_battling_motion.py proves them equal to what 8008b730 accumulates).</para>
/// <para>The matrices are those of the traversal 8008a7e0 the draw routine 800840cc runs after the fight update,
/// so the point reader 80073b7c sees in tick n the pose that tick n - 1 left.</para>
/// </summary>
public sealed class BattlingBody
{
    public readonly BattlingGearData Gear;
    public readonly BattlingPose Pose;
    /// <summary>Bit 0 of a model node's payload word (8008aa18 skips the node).</summary>
    public readonly bool[] Hidden;
    /// <summary>Motion record +0x12 of the current animation: frames stepped since its start.</summary>
    public short Counter;
    /// <summary>The animation slot whose motion record is current.</summary>
    public int Slot;

    public BattlingBody(BattlingGearData gear)
    {
        Gear=gear??throw new ArgumentNullException(nameof(gear));
        Pose=new BattlingPose(gear.Rest); Hidden=new bool[gear.Rest.Length];
    }

    /// <summary>80078f48..80078f58: the round reset sets the root scale (payload +0x10..+0x14) from parameter
    /// word +0x20.</summary>
    public void ResetScale() { Pose.ScaleX=Pose.ScaleY=Pose.ScaleZ=Gear.ModelScale; }

    /// <summary>8008b0d8 for the record of an animation slot.</summary>
    public void Rewind(int slot) { Slot=slot; Counter=0; }

    // 8008b5fc: the current word masked to 12 bits moves by a 1/blend share of the short way to the target.
    static short AngleBlend(int current, int target, int blend)
    {
        current&=0xfff;
        int turn=unchecked(current-target)&0xfff;
        if (turn==0) return (short)current;
        return turn<0x800?(short)(current-turn/blend):(short)(current+(0x1000-turn)/blend);
    }

    /// <summary>
    /// 8008b730(record, frames, blend). Nothing happens for 0 frames. The frames are clipped to the motion's end and
    /// added to the counter; blend becomes blend - frames, at least 1. Every channel word then takes the motion's
    /// value at the new counter: directly with blend 1, else the rotation words (node +0x44..+0x48, channel flag 1)
    /// by 8008b5fc and the translation words by word + (value - word) / blend. Returns whether the counter reached
    /// the motion's last frame with blend 1.
    /// </summary>
    public bool Step(int frames, int blend)
    {
        if (frames==0) return false;
        var motion=Gear.Motions[Gear.Animations[Slot].Motion];
        int length=motion.Frames, counter=Counter;
        if (length<counter+frames) frames=length-counter;
        counter=unchecked((short)(counter+frames)); Counter=(short)counter;
        blend-=frames; if (blend<=0) blend=1;
        if (counter<1 || counter>length) throw new InvalidOperationException("A Battling motion counter left its motion.");
        var values=motion.Values; int offset=(counter-1)*Pose.Bones.Length*BattlingGearData.Channels;
        var bones=Pose.Bones;
        for (int index=0;index<bones.Length;index++,offset+=BattlingGearData.Channels)
        {
            ref BattlingBone bone=ref bones[index];
            if (blend==1)
            {
                bone.RotationX=values[offset]; bone.RotationY=values[offset+1]; bone.RotationZ=values[offset+2];
                bone.TranslationX=values[offset+3]; bone.TranslationY=values[offset+4]; bone.TranslationZ=values[offset+5];
                continue;
            }
            bone.RotationX=AngleBlend(bone.RotationX,values[offset],blend); bone.RotationY=AngleBlend(bone.RotationY,values[offset+1],blend); bone.RotationZ=AngleBlend(bone.RotationZ,values[offset+2],blend);
            bone.TranslationX=(short)(bone.TranslationX+(values[offset+3]-bone.TranslationX)/blend);
            bone.TranslationY=(short)(bone.TranslationY+(values[offset+4]-bone.TranslationY)/blend);
            bone.TranslationZ=(short)(bone.TranslationZ+(values[offset+5]-bone.TranslationZ)/blend);
        }
        return counter==length && blend==1;
    }

    /// <summary>80074998: every model node is shown, then the hidden-part list (and Gear 13's bone 13) is hidden.</summary>
    public void ResetParts()
    {
        for (int bone=0;bone<Hidden.Length;bone++) if (Gear.Modelled[bone]) Hidden[bone]=false;
        foreach (byte part in Gear.HiddenParts) Hidden[part]=true;
    }

    /// <summary>The traversal 8008a7e0 the draw runs after the fight update: the root takes the facing word that
    /// 80078e94 copied to node +0x46.</summary>
    public void Traverse(int facing)
    {
        Pose.RootRotationY=(short)facing;
        Pose.Update();
    }

    /// <summary>80073b7c(fighter, bone, vertex, out): with a non-zero vertex on a model node, the node matrix (+0x4c)
    /// applied to the vertex by MVMVA (translation added, 12-bit shift, MAC result); otherwise the node's
    /// translation. The fighter position is added.</summary>
    public void Point(in BattlingVector position, in BattlingJoint joint, out BattlingVector point)
    {
        if (joint.Bone>=Pose.World.Length) throw new InvalidOperationException("A Battling joint names a bone outside the node array.");
        ref readonly BattlingMatrix matrix=ref Pose.World[joint.Bone];
        if (joint.Vertex!=0 && Gear.Modelled[joint.Bone])
        {
            point.X=unchecked((int)(((long)matrix.Tx<<12)+(long)matrix.M00*joint.X+(long)matrix.M01*joint.Y+(long)matrix.M02*joint.Z>>12)+position.X);
            point.Y=unchecked((int)(((long)matrix.Ty<<12)+(long)matrix.M10*joint.X+(long)matrix.M11*joint.Y+(long)matrix.M12*joint.Z>>12)+position.Y);
            point.Z=unchecked((int)(((long)matrix.Tz<<12)+(long)matrix.M20*joint.X+(long)matrix.M21*joint.Y+(long)matrix.M22*joint.Z>>12)+position.Z);
            return;
        }
        point.X=unchecked(matrix.Tx+position.X); point.Y=unchecked(matrix.Ty+position.Y); point.Z=unchecked(matrix.Tz+position.Z);
    }
}
