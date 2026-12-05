// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// 57 (80099214): a ballistic move (a jump) to a point under the model's gravity. Every form first sets +0 bit 0x10000.
/// Byte +1 &amp; 3 selects the form; the start forms (0, 1, 2) are 11 bytes: x +2 (flag 0x80), z +4 (0x40), y or the
/// walk layer +6 (0x20), the duration operand +8 (0x10), literal flags +0xa. Bit 0x80 of byte +1 takes y from the
/// walk surface of layer +6 under (x, z) (8007b1c4) and makes it the actor's layer (+0x10). The 2-byte continuation
/// (byte +1 = 3, 7, ..) follows the start form; 57 0f re-finds the actor's triangle on the walk layers.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterJump() => Register(0x57, static vm => vm.Jump());

    private void Jump()
    {
        var entity = Entity; var actor = Host.Actor(Actor);
        entity.Flags0 |= 0x10000;
        int form = U8(1);
        switch (form & 3)
        {
            case 0: JumpStart(Operand(8, U8(0xa), 0x10)); break;                    // 8009d044: the duration in frames
            case 1:                                                                   // 80099474: horizontal distance / speed
            {
                int flags = U8(0xa); var position = Host.ActorPosition(Actor);
                int dx = unchecked((Operand(2, flags, 0x80) << 16) - position.X), dz = unchecked((Operand(4, flags, 0x40) << 16) - position.Z);
                int speed = Operand(8, flags, 0x10);
                if (speed == 0) throw Error("57 form 1 divides the distance by a speed of 0");
                int distance = Xeno.Battling.BattlingMath.SquareRoot0(unchecked((short)(dx >> 16) * (short)(dx >> 16) + (short)(dz >> 16) * (short)(dz >> 16))); // 80099a4c
                JumpStart(distance / speed);
                break;
            }
            case 2:                                                                   // 80099504: the frames to fall from a height
            {
                int flags = U8(0xa); var position = Host.ActorPosition(Actor);
                int height = -Operand(8, flags, 0x10);
                int rise = unchecked((Operand(6, flags, 0x20) << 16) - position.Y) >> 16;
                // 800995b0 / 800995c4 also take roots of gravity * 2 * height and of the height; both results are overwritten.
                int frames = Xeno.Battling.BattlingMath.SquareRoot0(System.Math.Abs(height - rise));
                JumpStart(System.Math.Abs(frames));
                break;
            }
            default:
                if (form == 0xf) Resurface();
                else JumpFrame();
                break;
        }
        Yielded = true;                                                               // 80099948
    }

    /// <summary>800992e4: duration at least 1; the lift starts at -(gravity * frames) / 2 + rise / frames, x and z step by
    /// their distance / (frames + 1); +0xd4 = 0, +0xe0 = frames, +0x102 = 0; the script moves past the start form.</summary>
    private void JumpStart(int frames)
    {
        if (frames == 0) frames = 1;
        var actor = Host.Actor(Actor); var position = Host.ActorPosition(Actor);
        var (x, y, z) = JumpTarget(true);
        actor.Lift = unchecked(-(actor.Gravity * frames / 2) + ((y << 16) - position.Y) / frames);
        actor.Step = new(unchecked((x << 16) - position.X) / (frames + 1), 0, unchecked((z << 16) - position.Z) / (frames + 1));
        actor.JumpFrames = (short)frames; actor.Frames = 0;
        Advance(0xb);
    }

    /// <summary>The start form's point: x, z and y, or with byte +1 bit 0x80 the surface height of layer +6 under (x, z)
    /// (8007b1c4; off the layer it reports triangle 0 and height 0, 8007b444); the start form makes that the actor's walk
    /// layer (+0x10, 800993d4), the landing does not.</summary>
    private (int X, int Y, int Z) JumpTarget(bool start)
    {
        int flags = U8(0xa);
        int x = Operand(2, flags, 0x80), z = Operand(4, flags, 0x40);
        if ((U8(1) & 0x80) == 0) return (x, Operand(6, flags, 0x20), z);
        int layer = Operand(6, flags, 0x20);
        // 8007b1c4 finding no triangle (8007b444) returns triangle 0 with the point zeroed: the height is 0.
        if (Host.SurfaceAt(layer, (short)x, (short)z, out int height) < 0) height = 0;
        if (start) Host.SetActorLayer(Actor, (short)layer);                           // entity +0x10
        return (x, height, z);
    }

    /// <summary>
    /// The continuation, once a frame: while +0x102 &lt; +0xe0 the actor moves by its step, rises by the lift and the
    /// lift gains the gravity; a horizontal step turns the walk direction (+0x104/+0x106 = 8007b694 | 0x8000) unless
    /// +0 bit 0x8000 holds it. On the last frame the start form's point is set exactly, the lift cleared, +0 bit
    /// 0x10000 and +4 bit 0x200000 cleared and the script moves past both instructions. Each frame counts +0x102.
    /// </summary>
    private void JumpFrame()
    {
        var entity = Entity; var actor = Host.Actor(Actor); var position = Host.ActorPosition(Actor);
        if (actor.Frames < actor.JumpFrames)
        {
            position = new(unchecked(position.X + actor.Step.X), unchecked(position.Y + actor.Lift), unchecked(position.Z + actor.Step.Z));
            actor.Lift = unchecked(actor.Lift + actor.Gravity);
            if ((actor.Step.X != 0 || actor.Step.Z != 0) && (entity.Flags0 & 0x8000) == 0)
            {
                ushort direction = (ushort)((-Host.Ratan2(actor.Step.Z, actor.Step.X) & 0xfff) | 0x8000);
                actor.Direction = direction; actor.Direction106 = direction;
                Host.ActorChanged(Actor, ActorChange.Direction);
            }
        }
        else
        {
            entity.Pc = (ushort)(entity.Pc - 0xb);
            var (x, y, z) = JumpTarget(false);
            actor.Lift = 0;
            position = new(x << 16, y << 16, z << 16);
            entity.Flags0 &= ~0x10000u; entity.Flags4 &= ~0x200000u;
            Advance(0xd);
        }
        Host.MoveActorTo(Actor, position);                                            // 800998b4: field entity and model take it
        actor.ModelPosition = position;                                               // 80099914..: model +0..+8
        actor.Frames++;
    }

    /// <summary>57 0f (800995fc): the actor's triangle is found again on walk layers 0 .. count-2 at its position (8007b1c4
    /// into +8 + 2*layer); +0 bit 0x10000 and +4 bit 0x200000 are cleared.</summary>
    private void Resurface()
    {
        var entity = Entity; var position = Host.ActorPosition(Actor);
        for (int layer = 0; layer < Host.WalkLayers - 1; layer++) Host.SurfaceAt(layer, (short)(position.X >> 16), (short)(position.Z >> 16), out _);
        entity.Flags0 &= ~0x10000u; entity.Flags4 &= ~0x200000u;
        Advance(2);
    }
}
