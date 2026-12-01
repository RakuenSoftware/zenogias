// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The script-written words of one field actor that live outside the interpreter's own state: the field entity
/// (800afb10 + 0x5c*actor) words +0x50 / +0x52 and the actor words of the script entity (field entity +0x4c) that the
/// actor opcodes write. Retail units; the host hands each change to the engine's actor (<see cref="IFieldHost.ActorChanged"/>).
/// Position (script entity +0x20/+0x24/+0x28) is the engine's and is reached through the host (PlaceActor, ActorPosition).
/// </summary>
public sealed class FieldActor
{
    /// <summary>The drawn object (field entity +4): the kernel sprite task record (0xb4 bytes, 80023804 / 8002435c) the
    /// sprite setup 80076ac0 makes for the actor. It is the one store of the object's words: the properties below that
    /// name a model / object offset read and write it, and the host runs the actor's sprite program (the one sprite
    /// interpreter, kernel step) over these same bytes. Until a setup makes the object: rate 0x100 (+0xac bits 7..18) and
    /// gravity 0x10000 (+0x1c), as a new sprite has them.</summary>
    public byte[] Model { get; private set; } = new byte[ModelSize];
    /// <summary>16 (800a0a3c..800a0ac0): this actor and <paramref name="other"/> exchange their drawn objects (field entity +4).</summary>
    public void SwapDrawnObject(FieldActor other) => (Model, other.Model) = (other.Model, Model);
    public const int ModelSize = 0xb4;
    public FieldActor() { ModelRate = 0x100; Gravity = 0x10000; }
    private int ModelS32(int at) => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(System.MemoryExtensions.AsSpan(Model, at));
    private ushort ModelU16(int at) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(System.MemoryExtensions.AsSpan(Model, at));
    private void SetModel32(int at, int value) => System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(System.MemoryExtensions.AsSpan(Model, at), value);
    private void SetModel16(int at, int value) => System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(System.MemoryExtensions.AsSpan(Model, at), unchecked((ushort)value));
    /// <summary>Model +0xac bits 7..18: the rate 21 hands the object (80021bcc), by which its walk speed divides (80022974).</summary>
    public int ModelRate
    {
        get => (int)((uint)ModelS32(0xac) >> 7) & 0xfff;
        set => SetModel32(0xac, (int)(((uint)ModelS32(0xac) & 0xfff8007fu) | (uint)(value & 0xfff) << 7));
    }
    /// <summary>Script entity +0x11e: the turn rate of the facing pass (0x200 from entity creation 80080ba0; fe 5b writes it).</summary>
    public short TurnRate11E = 0x200;
    /// <summary>Model +0x32: the heading 80021fe0 sets (the walk velocity follows it, 80022974).</summary>
    public short ModelHeading { get => (short)ModelU16(0x32); set => SetModel16(0x32, value); }
    /// <summary>Script entity +0x104: the walk direction the actor's motion follows (4096 per turn; bit 15 = stand still).
    /// 5f writes it with +0x106 and, outside a field change, +0x108; a7 writes the player's from the pad.</summary>
    public ushort Direction, Direction106, Direction108;
    /// <summary>Script entity +0x60 / +0x64: the forward vector 46 derives from the facing (field entity +0x52).</summary>
    public short ForwardX, ForwardZ;
    /// <summary>Script entity +0x76: the animation speed 21 hands to the model (80021bcc).</summary>
    public ushort AnimationSpeed = 0x100;
    /// <summary>Script entity +0xe4: the party character 16 bound to the actor.</summary>
    public ushort Character = 0xff;
    /// <summary>Field entity +0x50 / +0x52 / +0x54: the model rotation about x, y, z (4096 per turn): bd/be turn x, bf/c0
    /// y (the facing 46 reads), c1/c2 z; 80072254 rebuilds the model matrix after each.</summary>
    public ushort RotationX, RotationY, RotationZ;
    /// <summary>Script entity +0xe8: the animation the model plays (800821f4); 22 and a7's talk check write 0xff so the next
    /// motion sets it again. +0xea: the walk animation of 10/11 (0xff = animation 1); +0xe6: the one they end with.</summary>
    public ushort Animation, WalkAnimation = 0xff, IdleAnimation;
    /// <summary>Script entity +0xd0/+0xd4/+0xd8: the per-frame step of a 10/11 move (16.16); +0x30/+0x34/+0x38 the last
    /// frame's movement; +0x102 the frames left.</summary>
    public Fixed3 Step, Velocity;
    /// <summary>Script entity +0x40/+0x44/+0x48: motion words 27 clears with the velocity (their writers are the motion
    /// opcodes not yet ported).</summary>
    public Fixed3 Motion40;
    public short Frames;
    /// <summary>The actor's last drawing (80076ac0's arguments as it keeps them): +0x127 the VRAM slot, +0x126 the bank member
    /// or party slot (bit 0x80 = from the field's sprite-bank section), +0x130 bits 28..29 the CLUT bank, +0x134 bits 0..3 /
    /// bit 4 the CLUT x and mode. 8008bf38 draws a moved party actor again from it.</summary>
    public FieldSpriteSetup Drawing;
    /// <summary>Script entity +0xfc..+0xfe and +0xff..+0x101: two RGB colours fe 9a writes (8008f0b4). The actor draw pass
    /// hands them to the actor's sprite (80021b98) when its animation +0xe8 is ffdeh or ffdfh and +4 lacks 2000000h
    /// (80076118..800761d4: the first with sprite +3d = efh, the second with f7h). Entity creation sets all six to 0x80
    /// (80080bb8..80080bcc).</summary>
    public readonly byte[] Colours = [0x80, 0x80, 0x80, 0x80, 0x80, 0x80];
    /// <summary>Script entity +0x118: a model object's (object flags 0x2000) 32 part words (80081028 allocates 0x80 bytes,
    /// zeroed; db writes them); the model draw reads one per part through 80080a18.</summary>
    public readonly int[] PartWords = new int[32];
    /// <summary>Script entity +0x70: the angle of the drawn model's extra rotation (d7 / d8 / d9; axis in +0x12c bits 0..1).</summary>
    public ushort Tilt;
    /// <summary>The drawing is 16's party member taken from the field's bank (800b2268 set: +0x126 = member | 0x80).</summary>
    public bool DrawnAsMember;
    /// <summary>Script entity +0x18 / +0x1a / +0x1c / +0x1e: the collision sizes 18 writes (twice its bytes).</summary>
    public ushort Width, Height, Depth, Radius;
    /// <summary>Script entity +0x14: the material word of the actor's triangle (80080968), taken each frame by the actor update.</summary>
    public int Material;
    /// <summary>Script entity +0xe3: a counter the walk lowers toward 8.</summary>
    public byte Counter3;
    /// <summary>Script entity +0xf0: set to 0x10000 when a walk stops (80082f70).</summary>
    public int Fall;
    /// <summary>Script entity +0xf4 / +0xf8: the walk velocity scales (0x1000 at entity creation 80080cc8; fe 03 writes them).</summary>
    public short ScaleX = 0x1000, ScaleZ = 0x1000;
    /// <summary>Script entity +0xf6: the model's y scale (fe 03 / fe 08; with +0xf4 / +0xf8 handed to ScaleMatrix by 80072254).</summary>
    public short ScaleY = 0x1000;
    /// <summary>Model (field entity +4) +0x2c (fe 03: three quarters of the scale; fe 08: 0xc00) and +0x82 (fe 04: twice its
    /// operand; the airborne walk speed of the +0 bit 0x800 pair, 80082ff8).</summary>
    public ushort Model2C { get => ModelU16(0x2c); set => SetModel16(0x2c, value); }
    public ushort Model82 { get => ModelU16(0x82); set => SetModel16(0x82, value); }
    /// <summary>Model (field entity +4) +0x18: the walk speed word the walk-to family sets from +0x76 (80099b7c).</summary>
    public int ModelSpeed { get => ModelS32(0x18); set => SetModel32(0x18, value); }
    /// <summary>Field entity +0x40 / +0x44 / +0x48: the whole drawn position as the last draw pass left it (80075c54 copies
    /// +0x20..+0x28 there each frame; the placement sync 800a0cd0 and the field load 800713f8 write both). Null until the
    /// actor's first frame: the drawn position itself.</summary>
    public (int X, int Y, int Z)? Drawn;
    /// <summary>Script entity +0x11c: the stand direction a walk-to ends in when +0 bit 0x8000 is set.</summary>
    public ushort Direction11C;
    /// <summary>Script entity +0xe0: the frames of a 57 jump (+0x102 counts them up).</summary>
    public short JumpFrames;
    /// <summary>Model (field entity +4) +0x10: the vertical speed a 57 jump adds to y each frame (16.16, y down); +0x1c the
    /// gravity added to it each frame, 0x10000 from the sprite setup (80076ac0, 80076ec8).</summary>
    public int Lift { get => ModelS32(0x10); set => SetModel32(0x10, value); }
    /// <summary>Model (field entity +4) +0x00 / +0x04 / +0x08: the drawn object's own position (16.16). The move writes the
    /// actor's position there on every path (80085258..80085270, 8008534c..80085364, 80085444..80085464), as placement does
    /// (8009e760..8009e780, 800a0d04..800a0d24); the walk's airborne test (80082fd4) and the sprite program's landing wait
    /// (87: y +6 against the ground +0x84) read it.</summary>
    public Fixed3 ModelPosition
    {
        get => new(ModelS32(0), ModelS32(4), ModelS32(8));
        set { SetModel32(0, value.X); SetModel32(4, value.Y); SetModel32(8, value.Z); }
    }
    public int Gravity { get => ModelS32(0x1c); set => SetModel32(0x1c, value); }
    /// <summary>Script entity +0xe2: the frame counter of c4/c5/e8/e9.</summary>
    public byte Counter;
    /// <summary>Script entity +0xec: the height the actor is held at while +0 bit 0x40000 is set (the walk surface's mover
    /// 8007b9f4 takes it instead of the surface height): 1c / 1d (8009e810) and the 3-D walk (80097f54) write it, 1e
    /// (8009e224) clears it with the bit.</summary>
    public short Elevation;
    /// <summary>Script entity +0x75: an actor f9 names (0xff from entity creation 80080b38); the draw pass (80074c74) and the
    /// actor collision (800834a8) read it.</summary>
    public byte Linked = 0xff;
    /// <summary>Script entity +0x114: the movement zone 17 sets (four corners x0 z0 .. x3 z3, in the 16 bytes 80031bdc gave it
    /// the first time); the walk keeps the actor inside it while +0x12c bit 0x1000 is set (80082494).</summary>
    public short[] Zone = new short[8];
    /// <summary>The drawn object's (field entity +4) +0x0c / +0x14, cleared by 5b (80095284).</summary>
    public int ObjectC { get => ModelS32(0xc); set => SetModel32(0xc, value); }
    public int Object14 { get => ModelS32(0x14); set => SetModel32(0x14, value); }
    /// <summary>The drawn object's +0x18: the walk speed (16.16 units a frame) the exit walk sets (0x80000, 80092924) and
    /// clears on arrival (80092a80).</summary>
    public int ObjectSpeed { get => ModelSpeed; set => ModelSpeed = value; }
    /// <summary>Script entity +0x68..+0x6c: the position the exit walk compares against (80092b40), and +0x6e the frames it
    /// found the actor not moving (0x41 end the walk). The actor frame (8008113c) copies the whole position here after the
    /// scripts.</summary>
    public Fixed3 Previous;
    public short StuckFrames;
    /// <summary>Script entity +0x74: the actor the controlled actor stands on (0xff none, entity creation 80080b34): the
    /// controlled actor's step (80084158) sets it, its move (80085024) and the next step clear it.</summary>
    public byte Carrier = 0xff;
    /// <summary>Script entity +8..+0xe: the actor's triangle on each walk layer (entity creation 80080d78 and placement
    /// 8009e574 find them by 8007b1c4; the move 80084a40 walks them on by 8007d3d4).</summary>
    public readonly short[] Triangles = new short[4];
    /// <summary>Script entity +0x72: the height of the point the last walk step reached (8007b814 / 8007bac0); placement sets
    /// it to the surface height (8009e75c).</summary>
    public short WalkHeight;
    /// <summary>Model (field entity +4) +0x84: the ground height under the actor, written by the move (80084a40) and placement
    /// (8009e71c); the move, the walk and the party trail compare the feet with it.</summary>
    public short Ground { get => (short)ModelU16(0x84); set => SetModel16(0x84, value); }
    /// <summary>Not a retail word: the position the walk surface last found the triangles for (<see cref="FieldInterpreter"/>
    /// locates them again, as placement does, for an actor found anywhere else).</summary>
    public Fixed3? Located;
    /// <summary>Script entity +0x124: the directory 4 file fe 4a read for the actor (-1 none, its buffer +0x120).</summary>
    public short File = -1;
    /// <summary>Script entity +0x110 (12 bytes from 80031bdc, +0x134 bit 0x80 once given): the carrier's model rotation (its
    /// field entity +0x50 / +0x52 / +0x54) when the actor boarded it and the whole distance between them (800825ac).</summary>
    public (ushort X, ushort Y, ushort Z, short Distance)? CarrierRecord;
    /// <summary>Script entity +0x128 (u16): the rig record the actor's model is drawn on, rig slot &lt;&lt; 12 | record (0xffff none,
    /// entity creation 80080bd4; fe c5 writes it). The draw pass (80074bf4..80074c68) composes the record's world frame
    /// (801e72cc) with the actor's own matrix.</summary>
    public ushort RigRecord = 0xffff;
    /// <summary>Script entity +0x134 bits 5..6 (dd): how the draw pass (800761f8..) draws the sprite: 0 at its place tinted by
    /// the first colour triple (80075b08), otherwise the forms that lift it by <see cref="SpriteLift"/> (+0xee, dd).</summary>
    public int SpriteDrawMode;
    public short SpriteLift;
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
    /// <summary>+0xe8: the model plays animation <see cref="FieldActor.Animation"/> (800821f4).</summary>
    Animation,
    /// <summary>+0xea (2c): the animation the actor update (80081290..80081370) plays when it differs from +0xe8.</summary>
    WalkAnimation,
    /// <summary>+0x18..+0x1e (18): the collision sizes.</summary>
    Bounds,
    /// <summary>+0xf4 / +0xf6 / +0xf8 (fe 03, fe 08): the model's scales, then 80072254 rebuilds its matrix.</summary>
    Scale,
    /// <summary>+0x128 (fe c5): the rig record the model is drawn on.</summary>
    RigRecord,
    /// <summary>+0xfc..+0x101 (fe 5f / fe 9a), +0x134 bits 5..6 and +0xee (dd): the sprite's tint and drawing form.</summary>
    SpriteLook,
}
