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
    /// <summary>Live 16-bit x/y scale words (indexed e9/ea from run-time locals), the step a write made, and its display delta.</summary>
    public long[] AxisScale=[];
    public long AxisScaleStep;
    public double AxisScaleDelta;
    public long[] ColorBytes=[];
    public double[] DisplayColor=[];
    /// <summary>CameraClimb: the goal of a camera controller's vertical velocity (kernel A1) over one wait.</summary>
    public Vector3 Position,Rotation,CameraClimb,OffsetVector;
    /// <summary>A scale drawn from a random local at run time (indexed E7): the 4096-based word +2c and its display factor.</summary>
    public long ScaleWord;
    public double DisplayScale;
    public double Heading,Pitch,Radius,MotionSpeed,VelocityScale,VerticalSpeed,AttachmentY;
    public long Random,Scratch,MoveSpeed,MoveOperand,AttachmentExtent,AttachmentHeight,CameraRatio;
    /// <summary>C3 20's polar placement (800b5cc0): the motion registers +0c/+10/+14 and their >> 13 radius, yaw and roll.</summary>
    public BattleEffectPolar? Polar;
}
public sealed class BattleEffectPolar { public long X,Y,Z,Radius,Yaw,Roll; }
public sealed class BattleEffectInvocation : BattleEffectMotion
{
    public long Requested,Running,Completed,Generation,ReactionGeneration,ClockStart,Deadline,VoiceAt,WaitDuration,ApproachWatch,ApproachInterrupt,ApproachTick;
    /// <summary>Cycle callbacks (+0x68) the drawing made since it started: drawing op 82 (800c1e5c) calls it before it restarts.</summary>
    public long Cycles;
    public bool Protected;
    public BattleEffectOperands[] Bound=[];
}
public sealed class BattleEffectOperands { public double VelocityX,Radians,SpeedTowardDestination;public long Actors,Ticks,Seed;public Vector3 VelocityRotation; }
