using System.Numerics;

namespace Xeno;

/// <summary>Mutable drawing/effect registers; combat outcomes and character statistics live in BattleState and Roster.</summary>
public sealed class BattleEffectsState
{
    public BattleEffectInvocation[] Invocations=[];
    public BattleEffectMotion[] Motions=[];
    public BattleEffectGeneration[] Generations=[];
    public byte[] SharedLocals=[];
    public BattleEffectPool[] Pools=[];
    public Vector3 Destination;
    public long Active,VoiceSeen;
    public bool VoiceEnabled=true;
}
public sealed class BattleEffectGeneration { public long Generation; }
public sealed class BattleEffectPool { public string Owner="";public long Active,Generation; }
public class BattleEffectMotion
{
    public string ParentActor="";
    public int TargetSlot;
    public long[] Locals=[];
    public long[] ColorBytes=[];
    public double[] DisplayColor=[];
    public Vector3 Position,Rotation;
    public double Heading,Pitch,Radius,MotionSpeed,AttachmentY;
    public long Random,Scratch,MoveSpeed,MoveOperand,AttachmentExtent,AttachmentHeight,CameraRatio;
    /// <summary>A live transform scale word (c8 e9/ea): its two bytes and the scale step twice it makes.</summary>
    public long ScaleWord,ScaleHigh;
    public double ScaleDelta;
}
public sealed class BattleEffectInvocation : BattleEffectMotion
{
    public long Requested,Running,Completed,Generation,ReactionGeneration,ClockStart,Deadline,VoiceAt,WaitDuration,ApproachWatch,ApproachInterrupt,ApproachTick;
    public bool Protected;
    public BattleEffectOperands[] Bound=[];
}
public sealed class BattleEffectOperands { public double VelocityX,Radians,SpeedTowardDestination;public long Actors,Ticks; }
