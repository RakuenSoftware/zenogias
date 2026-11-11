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
    /// <summary>Field entity +0x50: the heading be turns; field entity +0x52: the facing 46 reads.</summary>
    public ushort Heading, Facing;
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
    /// <summary>Field entity +0x50 (be, then 80072254).</summary>
    Heading,
}
