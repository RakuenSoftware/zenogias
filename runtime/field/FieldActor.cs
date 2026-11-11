namespace Xeno.Field;

/// <summary>
/// The script-written words of one field actor that live outside the interpreter's own state: the field entity
/// (800afb10 + 0x5c*actor) words +0x50 / +0x52 and the actor words of the script entity (field entity +0x4c) that the
/// actor opcodes write. Retail units; the host hands each change to the engine's actor (<see cref="IFieldHost.ActorChanged"/>).
/// Position (script entity +0x20/+0x24/+0x28) is the engine's and is reached through the host (PlaceActor, ActorPosition).
/// </summary>
public sealed class FieldActor
{
    /// <summary>Script entity +0x104: the walk direction the actor's motion follows (4096 per turn; bit 15 = stand still).
    /// 5f writes it with +0x106 and, outside a field change, +0x108; a7 writes the player's from the pad.</summary>
    public ushort Direction, Direction106, Direction108;
    /// <summary>Script entity +0x60 / +0x64: the forward vector 46 derives from the facing (field entity +0x52).</summary>
    public short ForwardX, ForwardZ;
    /// <summary>Script entity +0x76: the animation speed 21 hands to the model (80021bcc).</summary>
    public ushort AnimationSpeed;
    /// <summary>Script entity +0xe4: the party character 16 bound to the actor.</summary>
    public ushort Character;
    /// <summary>Field entity +0x50 / +0x52 / +0x54: the model rotation about x, y, z (4096 per turn): bd/be turn x, bf/c0
    /// y (the facing 46 reads), c1/c2 z; 80072254 rebuilds the model matrix after each.</summary>
    public ushort RotationX, RotationY, RotationZ;
    /// <summary>Script entity +0x30..+0x38 and +0x40..+0x48: the motion words 5b clears when it stops the actor
    /// (80095284), and the drawn object's (field entity +4) +0x0c / +0x14 that it clears with them.</summary>
    public int Motion30, Motion34, Motion38, Motion40, Motion44, Motion48, ObjectC, Object14;
    /// <summary>Script entity +0xe8: set to 0xff by 22 (and by a7's talk check, 8009f8c8).</summary>
    public ushort Partner;
}

/// <summary>Which actor words an opcode changed, so the host can present them.</summary>
public enum ActorChange
{
    /// <summary>+0x104/+0x106/+0x108 (5f, a7 blocked).</summary>
    Direction,
    /// <summary>+0x60/+0x64 (46).</summary>
    Forward,
    /// <summary>+0x76 (21, 80021bcc).</summary>
    AnimationSpeed,
    /// <summary>Field entity +0x50..+0x54 (bd..c2, then 80072254).</summary>
    Rotation,
    /// <summary>5a / 5b: the actor stops (motion words cleared, +0x104 / +0x106 marked standing).</summary>
    Stop,
}
