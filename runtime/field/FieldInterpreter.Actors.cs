namespace Xeno.Field;

/// <summary>
/// Actor family: party binding, placement, direction, heading and the player's control step. Each handler follows the
/// retail handler named in its comment; engine-facing work goes through the host.
/// </summary>
public sealed partial class FieldInterpreter
{
    /// <summary>800aea54: the eight compass directions 5f stands an actor in (overlay halfwords, bit 15 = stand still).</summary>
    public const int StandDirections = unchecked((int)0x800aea54);
    /// <summary>800adf68 / 800adf88: the pad's direction nibble (held word 800afe9c &gt;&gt; 12, xor 0xf) as a walk direction
    /// (bit 15 = no direction), the second table while 800b2354 is set (a7, 8009f910..8009f978).</summary>
    public const int PadDirections = unchecked((int)0x800adf68), AlternatePadDirections = unchecked((int)0x800adf88);
    /// <summary>800aea34: the sixteen directions 69 / 6a stand an actor in.</summary>
    public const int WalkDirections = unchecked((int)0x800aea34);

    private void RegisterActors()
    {
        Register(0x16, static vm => vm.BindPartyMember());                                   // 800a08b8
        Register(0x23, static vm => { vm.Entity.ObjectFlags |= 0x20; vm.Advance(1); });     // 8009e040: field entity +0x58 |= 0x20
        Register(0xa7, static vm => { vm.PlayerControl(); vm.Advance(1); });                 // 8009f5f4
        Register(0x0c, static vm =>                                                          // 8009f5a8: a7, then the frame ends on the same PC
        {
            int pc = vm.Entity.Pc;
            vm.PlayerControl();
            vm.Yielded = true;
            vm.Entity.Pc = (ushort)pc;
        });
        Register(0x19, static vm =>                                                          // 8009e4bc
        {
            int flags = vm.U8(5);
            vm.Host.PlaceActor(vm.Actor, vm.Operand(1, flags, 0x80), vm.Operand(3, flags, 0x40)); // 8009cf78, 8009cfbc, 8009e574
            vm.Entity.Flags4 &= ~0x200000u; vm.Entity.Flags0 &= ~0x10000u;
            vm.Advance(6);
        });
        Register(0x1d, static vm =>                                                          // 8009e248
        {
            vm.Host.PlaceActor(vm.Actor, vm.S16(1), vm.S16(3));                               // 800acd7c x2, 8009e574
            vm.Host.SetActorHeight(vm.Actor, vm.S16(5));                                      // 8009e810
            vm.Entity.Flags0 |= 0x40000;
            vm.Advance(7);
        });
        Register(0x5f, static vm => vm.Stand(vm.Host.OverlayHalf(StandDirections + 2 * vm.U8(1)), 2)); // 8009ad6c
        Register(0x21, static vm =>                                                          // 8009e094
        {
            var actor = vm.Host.Actor(vm.Actor);
            actor.AnimationSpeed = (ushort)vm.ImmediateOrVariable(1);
            vm.Host.ActorChanged(vm.Actor, ActorChange.AnimationSpeed);                       // 80021bcc(model, speed)
            vm.Advance(3);
        });
        Register(0x46, static vm =>                                                          // 80092808
        {
            var actor = vm.Host.Actor(vm.Actor);
            actor.ForwardX = (short)((uint)(Xeno.Battling.BattlingMath.Cos((short)actor.RotationY) * 9) >> 10);       // 8003f8cc, srl
            actor.ForwardZ = (short)(-(Xeno.Battling.BattlingMath.Sin((short)actor.RotationY) * 36) >> 12);          // 8003f8b0, sra
            vm.Entity.Flags4 |= 0x800;
            vm.Host.ActorChanged(vm.Actor, ActorChange.Forward);
            vm.Advance(1);
        });
        Register(0x0b, static vm =>                                                          // 800a1624
        {
            int member = vm.ImmediateOrVariable(1);
            vm.SpriteFromBank(member, new FieldSpriteSetup(member, member, 0, 0, member | 0x80, 0)); // 80076ac0, 800a0c94
            vm.Advance(3);
        });
        Register(0x115, static vm =>                                                         // fe 15, 800a14f0
        {
            int member = vm.ImmediateOrVariable(2);
            vm.SpriteFromBank(member, new FieldSpriteSetup(member, member, 0, vm.ImmediateOrVariable(4), member | 0x80, 1));
            vm.Advance(6);
        });
        Register(0x141, static vm =>                                                         // fe 41, 8009fc48
        {
            int slot = vm.ImmediateOrVariable(2);
            if (slot >= 3) slot = 2;
            if (slot < 0) throw vm.Error($"fe 41 boards party slot {slot}: retail writes the campaign byte before +0x22b1");
            vm.Host.BoardGear(slot);                                                         // campaign +0x22b1 + slot = 1
            // 8009fd10: the slot's Gear record {field, x, z} (words 21..29) restarts at the current field (8004f34c).
            vm.Set(0x2a + slot * 6, vm.Host.CurrentField & 0xfff); vm.Set(0x2c + slot * 6, 0); vm.Set(0x2e + slot * 6, 0);
            vm.Advance(4);
        });
        // bd/be (80094a5c/80094acc) turn x, bf/c0 (80094b3c/80094bac) y, c1/c2 (80094c1c/80094c8c) z by the operand.
        Register(0xbd, static vm => vm.Rotate(0, 1));
        Register(0xbe, static vm => vm.Rotate(0, -1));
        Register(0xbf, static vm => vm.Rotate(1, 1));
        Register(0xc0, static vm => vm.Rotate(1, -1));
        Register(0xc1, static vm => vm.Rotate(2, 1));
        Register(0xc2, static vm => vm.Rotate(2, -1));
        Register(0x6a, static vm =>                                                          // 8009acb4 -> 8009ab08: against the camera
            vm.Stand((vm.Host.OverlayHalf(WalkDirections + 2 * vm.ImmediateOrVariable(1)) - vm.Host.CameraViewHeading) & 0xfff, 3));
        Register(0x27, static vm => vm.StopActor());                                        // 8009dc4c
        Register(0x69, static vm => vm.Stand(vm.Host.OverlayHalf(WalkDirections + 2 * vm.ImmediateOrVariable(1)), 3)); // 8009ac7c -> 8009a904
        Register(0x22, static vm =>                                                          // 8009df10
        {
            vm.Entity.ObjectFlags &= 0xffdf;
            vm.Host.Actor(vm.Actor).Partner = 0xff;
            vm.Entity.Flags4 &= ~0x2000000u;
            vm.Advance(1);
        });
    }

    /// <summary>
    /// 27 (8009dc4c): stops the actor named by byte +1 (8009cdb4; none for 0xff): its motion words are cleared, it stops
    /// running (+0 bit 0), and it stands in its walk direction (+0x104 and +0x106 = +0x104 | 0x8000). If the running actor
    /// has an open dialogue window (8009cd18), the window starts closing.
    /// </summary>
    private void StopActor()
    {
        int target = ActorOperand(1);
        if (target != 0xff)
        {
            if ((uint)target >= (uint)Entities.Length) throw Error($"27 stops actor {target} of {Entities.Length}");
            var other = Host.Actor(target);
            Host.StopMotion(target);                                        // +0x30/+0x34/+0x38, +0x40/+0x44/+0x48 = 0
            Entities[target].Flags0 |= 1;
            ushort direction = (ushort)(other.Direction | 0x8000);
            other.Direction = direction; other.Direction106 = direction;
            Host.ActorChanged(target, ActorChange.Direction);
            if (Host.DialogueWindowOpen(Actor)) Host.CloseDialogueWindow(Actor);
        }
        Advance(2);
    }

    /// <summary>5f / 69 (8009ad6c, 8009a904): the actor stands still facing <paramref name="direction"/>: +0x104 and +0x106
    /// take it with bit 15, +0x108 too unless a field change is pending (800adb1c).</summary>
    private void Stand(int direction, int length)
    {
        var actor = Host.Actor(Actor);
        ushort word = (ushort)(direction | 0x8000);
        if (!Host.FieldChangePending) actor.Direction108 = word;
        actor.Direction = word; actor.Direction106 = word;
        Host.ActorChanged(Actor, ActorChange.Direction);
        Advance(length);
    }

    /// <summary>Turns rotation <paramref name="axis"/> (field entity +0x50 + 2*axis) by the operand (800acdec +1).</summary>
    private void Rotate(int axis, int sign)
    {
        var actor = Host.Actor(Actor);
        int turn = sign * ImmediateOrVariable(1);
        switch (axis)
        {
            case 0: actor.RotationX = (ushort)(actor.RotationX + turn); break;
            case 1: actor.RotationY = (ushort)(actor.RotationY + turn); break;
            default: actor.RotationZ = (ushort)(actor.RotationZ + turn); break;
        }
        Advance(3);
        Host.ActorChanged(Actor, ActorChange.Rotation);                       // 80072254
    }

    /// <summary>0b / fe 15 (800a1624 / 800a14f0): the object flags take 0x200 (0xf07f kept), the actor draws bank member
    /// <paramref name="member"/> (80076ac0) at its position (800a0c94); +0 |= 0x100 with 0x80 cleared, +4 loses 0x800 and
    /// the object flags lose 0x20.</summary>
    private void SpriteFromBank(int member, in FieldSpriteSetup setup)
    {
        var entity = Entity;
        entity.ObjectFlags = (ushort)((entity.ObjectFlags & 0xf07f) | 0x200);
        Host.ActorSprite(Actor, setup);
        entity.Flags0 = (entity.Flags0 | 0x100) & ~0x80u;
        entity.Flags4 &= ~0x800u;
        entity.ObjectFlags &= 0xffdf;
    }

    /// <summary>8008cf3c: a character operand; 0xfd/0xfe/0xff name the characters in party slots 0/1/2 (80062590..98),
    /// 0xfc nobody (0xff); any other value is the character itself.</summary>
    private int CharacterOperand(int value) => value switch
    {
        0xff => Host.PartyCharacter(2),
        0xfe => Host.PartyCharacter(1),
        0xfd => Host.PartyCharacter(0),
        0xfc => 0xff,
        _ => value,
    };

    /// <summary>8009fa00: the party slot holding the character, -1 for 0xff or when an empty slot (0xff) comes first.</summary>
    private int PartySlotOf(int character)
    {
        if (character == 0xff) return -1;
        for (int slot = 0; slot < 3; slot++)
        {
            int member = Host.PartyCharacter(slot);
            if (member == 0xff) return -1;
            if (member == character) return slot;
        }
        return -1;
    }

    /// <summary>
    /// 16 (800a08b8): binds this actor to a party character (operand 800acdec +1, 8008cf3c). The object flags take
    /// 0x200 (0xf07f kept). A character not in the party (8009fa00 -1) gets the absent drawing, stops (+0 bit 0, +4 bit
    /// 0x100000) and ends its slot. A present one becomes its slot's actor (8005a444); slot 0 is also the controlled
    /// actor (800b226c / 800b233e, +0 |= 0x4400, bit 0x80 cleared). Its drawing is the member's (or its Gear's while
    /// Gear graphics are on and the slot sits in its Gear, +0x22b1), the actor stands at the field entry (variable 2,
    /// 8009fa54, 800a0c94). Either way +0 |= 0x20000 and +4 |= 0x400.
    /// </summary>
    private void BindPartyMember()
    {
        int character = CharacterOperand(ImmediateOrVariable(1));
        int slot = PartySlotOf(character);
        var entity = Entity; var actor = Host.Actor(Actor);
        actor.Character = (ushort)character;
        entity.ObjectFlags = (ushort)((entity.ObjectFlags & 0xf07f) | 0x200);
        if (slot < 0)
        {
            Host.AbsentPartyMember(Actor);                                    // 80076ac0(actor, 0, [8005a414], 1, 0, 0, 1)
            entity.Flags0 |= 1;
            SlotEnded = true; Yielded = true;                                 // 800affec, 800b00c0
            entity.Flags4 |= 0x100000;
        }
        else
        {
            if (slot == 0)
            {
                Host.ControlledActor = Actor;                                 // 800b226c, 800b233e
                entity.Flags0 = (entity.Flags0 | 0x4400) & ~0x80u;
            }
            Host.SetPartyActor(slot, Actor);                                  // 8005a444 + 4*slot
            bool gears = Host.PartyGearGraphics;                              // 800b2268
            Host.PartyMemberSprite(Actor, character, slot);                   // 80076ac0 (800a09fc / 800a0afc)
            entity.Flags0 = (entity.Flags0 | 0x400) & ~0x301u;
            if (gears && Host.PartySlotInGear(slot)) entity.Flags0 = (entity.Flags0 | 0x200) & ~0x501u; // +0x22b1 + slot
            entity.ObjectFlags &= 0xffdf;
            Host.PlaceAtEntry(Actor, Get(2));                                 // 8009fa54(variable 2), 800a0c94
            entity.Flags4 &= ~0x800u;
        }
        entity.Flags0 |= 0x20000;
        entity.Flags4 |= 0x400;
        Advance(3);
    }

    /// <summary>
    /// a7 (8009f5f4): the player's control step. An actor that is not the controlled one (+0 bit 0x4000 clear) marks
    /// itself idle (+0 |= 0x1000000) unless 800b21ce is set. The controlled actor stands still (+0x104 = 0x8000) while a
    /// dialogue window is open (800c2a14, four 0x498-byte windows) or 800b2176 holds control; otherwise the host runs
    /// the frame's control from the pad (8009f674..8009f9a4: pad direction against the camera into +0x104, the talk
    /// check 80081f5c, the run counters).
    /// </summary>
    private void PlayerControl()
    {
        var entity = Entity;
        if ((entity.Flags0 & 0x4000) == 0)
        {
            if (!Host.IdleMarksSuppressed) entity.Flags0 |= 0x1000000;
            return;
        }
        var actor = Host.Actor(Actor);
        if (Host.DialogueOpen || Host.PlayerControlHeld)
        {
            actor.Direction = 0x8000;
            Host.ActorChanged(Actor, ActorChange.Direction);
            return;
        }
        int pad = Host.Buttons & 0xffff;
        if (pad >> 12 != 0) Host.EncounterStep();                           // 80079288
        Host.PlayerControlStep(Actor);                                       // 800adb68 = 1; 8009f6a8..8009f90c
        int direction = Host.OverlayHalf((Host.AlternatePadDirections ? AlternatePadDirections : PadDirections) + 2 * ((pad >> 12) ^ 0xf));
        if ((direction & 0x8000) == 0) direction = (direction - Host.CameraViewHeading) & 0xfff; // 800af98c
        actor.Direction = (ushort)direction;
        Host.ActorChanged(Actor, ActorChange.Direction);
    }
}
