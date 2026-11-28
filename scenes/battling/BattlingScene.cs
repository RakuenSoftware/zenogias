// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battling;

/// <summary>The typed state the static fight scene is drawn from: both fighters' positions and facings and the fight
/// camera, as the program holds them once a round stands still. It has no Godot types; BattlingView only converts and
/// draws it. The fighter simulation (BattlingFighter) supplies these values once the match owner exists.</summary>
public sealed class BattlingScene
{
    /// <summary>Start positions written at 80085b10..80085b40: P1 (0x3e80, 0, 0x3f80), P2 (0x4080, 0, 0x3f80).</summary>
    public const int FirstStartX=0x3e80, SecondStartX=0x4080, StartZ=0x3f80;
    /// <summary>Centre the camera init 800831c8 places the eye around (80083230, 80083250).</summary>
    public const int CameraInitCentre=0x4000;

    public readonly BattlingTerrain Terrain;
    public readonly BattlingArctangent Arctangent;
    public readonly BattlingCamera Camera=new();
    /// <summary>Fighter positions (fighter +0, +4, +8), retail units, Y down.</summary>
    public BattlingVector First, Second;
    /// <summary>Fighter +0x54: the facing 80078e94 copies to the model root's Y rotation word (node +0x46).</summary>
    public int FirstFacing, SecondFacing;

    public BattlingScene(BattlingTerrain terrain, BattlingArctangent arctangent)
    {
        Terrain=terrain??throw new ArgumentNullException(nameof(terrain)); Arctangent=arctangent??throw new ArgumentNullException(nameof(arctangent));
    }

    /// <summary>
    /// The standing start of a round.
    /// <para>Positions: the round reset 80079b44 zeroes both records (80078f20..80078f28) and the caller then
    /// writes the start X and Z with Y 0 (80085b10..80085b40). The ground routine 80078d20 takes the terrain height
    /// with the surface-class adjustment (80082488 with a1 = 1) and puts a fighter that reaches it on it, so a
    /// standing fighter's Y is that height.</para>
    /// <para>Facing: the reset stores 0 in +0x54 (80078f94). Every tick the movement routine turns the base
    /// facing +0x648 toward A = ratan2(P1.x - P2.x, P1.z - P2.z), plus 0x800 for player 2, by 0x100 (80078210..
    /// 800782ac) and stores +0x648 + turn offset in +0x54 (8007832c); with no input the turn offset is 0, so the
    /// facing settles at A (four ticks from the start positions). The settled value is used here.</para>
    /// <para>Camera: the init 800831c8 (from the reset at 80079ba0) draws three values from the kernel generator in
    /// this order: r = (rand &amp; 0x1fff) + 0x800, a = rand % 0x600 + 0x500, and the height. Eye = (0x4000 +
    /// (sin(a) * r >> 12), -((rand &amp; 0x7ff) + 0x400), 0x4000 + (cos(a) * r >> 12)); the easing divisor becomes
    /// 0x40 (80083298). The reset then stores side -1 and the mirror flag 1 (80079ba8..80079bb8); the first camera
    /// update replaces both. The reference is not written before that update.</para>
    /// Other draws of the generator that the reset makes before the camera init are the simulation's and are not
    /// made here.</summary>
    public void Start(ref BattlingRandom random)
    {
        First=new(FirstStartX,0,StartZ); Second=new(SecondStartX,0,StartZ);
        First.Y=Terrain.Height(in First,true,out _); Second.Y=Terrain.Height(in Second,true,out _);
        int bearing=Arctangent.Atan2(unchecked(First.X-Second.X),unchecked(First.Z-Second.Z));
        FirstFacing=bearing; SecondFacing=unchecked(bearing+0x800);
        int reach=(random.Next()&0x1fff)+0x800;
        int angle=random.Next()%0x600+0x500;
        Camera.Eye.X=CameraInitCentre+(BattlingMath.Sin(angle)*reach>>12);
        Camera.Eye.Z=CameraInitCentre+(BattlingMath.Cos(angle)*reach>>12);
        Camera.Eye.Y=-((random.Next()&0x7ff)+0x400);
        Camera.Reference=default;
        Camera.Divisor=0x40; Camera.Side=-1; Camera.Mirrored=true;
    }

    /// <summary>One frame of the fight camera 800796b8 over the standing fighters. The wall routine's stale stack
    /// word is passed as 0: in retail it is whatever the preceding fight update 80079df0 left on the stack, which
    /// only the simulation can supply. It is read only when the eye step would leave the 0x3a00 circle.</summary>
    public void AdvanceCamera()=>Camera.Update(in First,in Second,Terrain,Arctangent,0);
}
