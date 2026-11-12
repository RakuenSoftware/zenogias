namespace Xeno.Field;

/// <summary>
/// The 3-D walk-to family (80097a50): the actor flies or climbs straight at a point. Its motion words +0x40 / +0x48 take
/// the step toward the point each frame and +0xec the height the step reaches; with +0 bit 0x40000 the per-frame actor
/// update moves it by +0x40 / +0x48 and holds it at +0xec instead of the walk surface's height (8007b9f4).
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterWalkTo3D()
    {
        Register(0x4c, static vm => { vm.Entity.Current.State = 0xffff; if (vm.WalkTo3D(0xffff)) vm.Advance(8); });     // 800979f0: to x, z, y
        Register(0x4d, static vm =>                                                           // 80097954: the same, at most +8 frames
        {
            var slot = vm.Entity.Current;
            if (slot.State == 0xffff) slot.State = (ushort)vm.ImmediateOrVariable(8);
            if (vm.WalkTo3D(vm.ImmediateOrVariable(8))) vm.Advance(10);
        });
        Register(0x50, static vm => { vm.WalkFrom3D(1); vm.Entity.Current.State = 0xffff; if (vm.WalkTo3D(0xffff)) vm.Advance(8); });   // 800977a4: from where the walk began
        Register(0x51, static vm =>                                                           // 800976a8: the same, at most +8 frames
        {
            vm.WalkFrom3D(1); var slot = vm.Entity.Current;
            if (slot.State == 0xffff) slot.State = (ushort)vm.ImmediateOrVariable(8);
            if (vm.WalkTo3D(vm.ImmediateOrVariable(8))) vm.Advance(10);
        });
        Register(0x45, static vm =>                                                           // 80097864: along direction +1, height +3, at most +5 frames
        {
            vm.WalkFrom3D(3); var slot = vm.Entity.Current;
            if (slot.State == 0xffff) slot.State = (ushort)vm.ImmediateOrVariable(5);
            if (vm.WalkTo3D(vm.ImmediateOrVariable(5))) vm.Advance(8);
        });
        Register(0x17, static vm =>                                                           // 8009e91c: the movement zone
        {
            vm.Entity.Flags12C |= 0x1000;                                                     // (the first time 80031bdc(0x10) -> +0x114)
            var zone = vm.Host.Actor(vm.Actor).Zone; int flags = vm.U8(0x11);
            for (int corner = 0; corner < 8; corner++) zone[corner] = (short)vm.Operand(1 + 2 * corner, flags, 0x80 >> corner);   // 8009cf78 .. 8009d154
            vm.Advance(0x12);
        });
        // fe 16 (8008c7d8): with +0x12c bit 0x1000 (the zone 17 allocated at +0x114) the buffer is freed (800320e8) and the bit
        // cleared, so the walk no longer keeps the actor inside it (80082494); 2 bytes.
        Register(0x116, static vm => { vm.Entity.Flags12C &= ~0x1000u; vm.Advance(2); });
        Register(0x103, static vm =>                                                          // fe 03, 8008d0f4: one scale for x, y, z
        {
            int scale = vm.ImmediateOrVariable(2); var actor = vm.Host.Actor(vm.Actor);
            actor.Model2C = (ushort)((uint)unchecked(scale * 3) >> 2);                        // model +0x2c
            actor.ScaleX = actor.ScaleY = actor.ScaleZ = (short)scale;
            vm.Host.ActorChanged(vm.Actor, ActorChange.Scale);                                // 80072254
            vm.Advance(4);
        });
        Register(0x108, static vm =>                                                          // fe 08, 8008d180: x, y, z scales
        {
            var actor = vm.Host.Actor(vm.Actor);
            actor.ScaleX = (short)vm.ImmediateOrVariable(2); actor.ScaleY = (short)vm.ImmediateOrVariable(4); actor.ScaleZ = (short)vm.ImmediateOrVariable(6);
            actor.Model2C = 0xc00;
            vm.Host.ActorChanged(vm.Actor, ActorChange.Scale);
            vm.Advance(8);
        });
        Register(0x104, static vm => { vm.Host.Actor(vm.Actor).Model82 = (ushort)(vm.ImmediateOrVariable(2) << 1); vm.Advance(4); });   // fe 04, 8008d26c: model +0x82
        Register(0x109, static vm =>                                                          // fe 09, 8008d078: +4 bit 0x800
        {
            if (vm.ImmediateOrVariable(2) != 0) vm.Entity.Flags4 |= 0x800; else vm.Entity.Flags4 &= ~0x800u;
            vm.Advance(4);
        });
        Register(0xf8, static vm =>                                                           // 8008e59c: set / clear entity flag bits
        {
            uint bits = (uint)vm.U16(2);                                                      // 800acdb8(2)
            var entity = vm.Entity;
            switch (vm.U8(1))                                                                 // table 8006fc88
            {
                case 0: entity.Flags0 |= bits; break;
                case 1: entity.Flags0 |= bits << 16; break;
                case 2: entity.Flags4 |= bits; break;
                case 3: entity.Flags4 |= bits << 16; break;
                case 4: entity.Flags0 &= ~bits; break;
                case 5: entity.Flags0 &= ~(bits << 16); break;
                case 6: entity.Flags4 &= ~bits; break;
                case 7: entity.Flags4 &= ~(bits << 16); break;
            }
            vm.Advance(4);
        });
        Register(0xf9, static vm =>                                                           // 8008de64: +0x75 = the actor of +1
        {
            int target = vm.ActorOperand(1);
            if (target != 0xff) vm.Host.Actor(vm.Actor).Linked = (byte)target;
            vm.Advance(2);
        });
        Register(0xf6, static vm =>                                                           // 8008e8c8: the fixed facing (+0 bit 0x8000) and +4 bit 0x80000
        {
            var entity = vm.Entity; var actor = vm.Host.Actor(vm.Actor);
            switch (vm.U8(1))
            {
                case 0:
                    entity.Flags0 &= ~0x8000u;
                    if ((entity.Flags4 & 0x80000) != 0) { actor.ModelSpeed = 0; actor.Object14 = 0; actor.ObjectC = 0; entity.Flags4 &= ~0x80000u; }   // model +0x18, +0x14, +0x0c
                    break;
                case 1: entity.Flags0 |= 0x8000; actor.Direction11C = actor.Direction106; break;
                case 2: entity.Flags4 |= 0x80000; break;
            }
            vm.Advance(2);
        });
        Register(0x139, static vm => { vm.Host.SurfacePushScale = (short)vm.ImmediateOrVariable(2); vm.Advance(4); });   // fe 39, 8008d230: 800b218c
        // 80 (80092664 -> 800924d4): byte (+2: 0..3) of the walk surface's material word +1 (800afb20) takes the operand
        // (800acdec +3; byte 0 ORs it in whole); other bytes change nothing.
        Register(0x80, static vm => { vm.Host.SetSurfaceMaterial(vm.U8(1), vm.U8(2), vm.ImmediateOrVariable(3)); vm.Advance(5); });
        Register(0x7f, static vm => { vm.Host.SurfacePushHeading = (ushort)vm.ImmediateOrVariable(1); vm.Advance(3); });    // 80095300: 800b2178
        Register(0x54, static vm => { vm.WalkAt3D(); vm.Entity.Current.State = 0xffff; if (vm.WalkTo3D(0xffff)) vm.Advance(5); });     // 800975c0: to the actor of +1 at height +2
        Register(0x55, static vm =>                                                           // 8009749c: the same, at most +5 frames
        {
            vm.WalkAt3D(); var slot = vm.Entity.Current;
            if (slot.State == 0xffff) slot.State = (ushort)vm.ImmediateOrVariable(5);
            if (vm.WalkTo3D(vm.ImmediateOrVariable(5))) vm.Advance(7);
        });
    }

    /// <summary>50 / 51 / 45 on the walk's first frame (slot mode 0): mode <paramref name="mode"/> and +0xd0 / +0xd4 / +0xd8 =
    /// the actor's whole position (800976d8..80097708, 80097894..800978b8; 45 ors the mode in).</summary>
    private void WalkFrom3D(int mode)
    {
        var slot = Entity.Current;
        if (((slot.Flags >> 23) & 3) != 0) return;
        slot.Flags = mode == 3 ? slot.Flags | 0x1800000 : (slot.Flags & 0xfe7fffff) | ((uint)mode << 23);
        var at = Host.ActorPosition(Actor);
        Host.Actor(Actor).Step = new((short)(at.X >> 16), (short)(at.Y >> 16), (short)(at.Z >> 16));
    }

    /// <summary>54 / 55 every frame: slot mode 2 and +0xd0 / +0xd4 / +0xd8 = the whole position of the actor of byte +1, read
    /// straight from its field entity (800974e8..8009753c: no 8009cdb4 mapping).</summary>
    private void WalkAt3D()
    {
        var slot = Entity.Current;
        slot.Flags = (slot.Flags & 0xfe7fffff) | 0x1000000;
        int target = U8(1);
        if (target >= Entities.Length) throw Error($"3-D walk to actor {target} of {Entities.Length} (80097510 reads the field entity table at the raw byte)");
        var at = Host.ActorPosition(target);
        Host.Actor(Actor).Step = new((short)(at.X >> 16), (short)(at.Y >> 16), (short)(at.Z >> 16));
    }

    private static int Root(int a, int b, int c) => Xeno.Battling.BattlingMath.Length(new Xeno.Battling.BattlingVector(a, b, c));   // 80099a04

    /// <summary>
    /// 80097a50(<paramref name="arrival"/>). The model's speed word (model +0x18) = 0x8000000 / +0x76 with +4 bit 0x2000, else
    /// 0x4000000 / +0x76 (every call); arrival radius |speed &gt;&gt; 15| + 1. The target by slot mode (bits 23..24): 0 x +1,
    /// z +3, y +6 (flags +5: 0x80 / 0x40 / 0x20); 1 the same added to +0xd0 / +0xd8 / +0xd4; 2 +0xd0 / +0xd8 and y +2 (flags
    /// +4), the radius widened by both actors' +0x1e (the actor of byte +1 through 8009cdb4; 0xff ends the walk at once
    /// with nothing changed); 3 x = (+0xd0 + cos * 32) &gt;&gt; 12, z = +0xd8 + (-sin * 32 &gt;&gt; 12) of direction +1, y +0xd4
    /// + operand +3 (flags +7). The step = -(VectorNormal(position - target) * (speed &gt;&gt; 8)) &gt;&gt; 4 goes to +0x40 / +0x48
    /// (+0x44 = 0) and +0xec = (y + step y) &gt;&gt; 16. While the slot's count is nonzero and the 3-D distance exceeds the
    /// radius: the count falls, +0 |= 0x40000, the frame yields and, when the step moves at least a unit in x or z, +0x104 /
    /// +0x106 = its heading | 0x8000 (false). Otherwise (true) such a step turns the actor (to +0x106, or +0x11c with +0
    /// bit 0x8000, | 0x8000; with <paramref name="arrival"/> 0 to the step's heading) and the slot's mode and count reset.
    /// +0 |= 0x400000 either way.
    /// </summary>
    public bool WalkTo3D(int arrival)
    {
        var entity = Entity; var actor = Host.Actor(Actor); var slot = entity.Current;
        actor.ModelSpeed = ((entity.Flags4 & 0x2000) != 0 ? 0x8000000 : 0x4000000) / Speed(actor);
        int radius = Root(actor.ModelSpeed >> 15) + 1, widen = 0, x, y, z;
        switch ((slot.Flags >> 23) & 3)
        {
            case 0: { int flags = U8(5); x = Operand(1, flags, 0x80); z = Operand(3, flags, 0x40); y = Operand(6, flags, 0x20); break; }
            case 1: { int flags = U8(5); x = unchecked(Operand(1, flags, 0x80) + actor.Step.X); z = unchecked(Operand(3, flags, 0x40) + actor.Step.Z); y = unchecked(Operand(6, flags, 0x20) + actor.Step.Y); break; }
            case 2:
            {
                int target = ActorOperand(1);
                if (target == 0xff) return true;                                    // 80097c90: returns 0, nothing changed
                Target(target, "3-D walk to actor");
                widen = Root(Host.Actor(target).Radius + actor.Radius);                      // 80097cc0..80097cd8
                x = actor.Step.X; z = actor.Step.Z; y = Operand(2, U8(4), 0x80);
                break;
            }
            default:
            {
                int angle = ImmediateOrVariable(1) & 0xfff;
                x = unchecked(actor.Step.X + (Xeno.Battling.BattlingMath.Cos(angle) << 5)) >> 12;
                z = unchecked(actor.Step.Z + (-(Xeno.Battling.BattlingMath.Sin(angle) << 5) >> 12));
                y = unchecked(actor.Step.Y + Operand(3, U8(7), 0x80));
                break;
            }
        }
        var position = Host.ActorPosition(Actor);
        int x0 = (short)(position.X >> 16), y0 = (short)(position.Y >> 16), z0 = (short)(position.Z >> 16);
        Xeno.Battling.BattlingMath.Normalize(unchecked(x0 - x), unchecked(y0 - y), unchecked(z0 - z), out var normal);   // 80048d7c
        int speed = actor.ModelSpeed >> 8;
        var step = new Fixed3(unchecked(-((normal.X * speed) >> 4)), unchecked(-((normal.Y * speed) >> 4)), unchecked(-((normal.Z * speed) >> 4)));
        actor.Motion40 = new(step.X, 0, step.Z);
        int distance = Root(unchecked(x - x0), unchecked(y - y0), unchecked(z - z0));
        bool turns = (step.X >> 16) != 0 || (step.Z >> 16) != 0;                     // +0x42 / +0x4a
        entity.Flags0 |= 0x400000;
        ushort Heading() => (ushort)((-Host.Ratan2(step.Z, step.X) & 0xfff) | 0x8000);   // 8007b694
        actor.Elevation = (short)(unchecked(position.Y + step.Y) >> 16);
        if (slot.State != 0 && radius + widen < distance)
        {
            if (turns) { actor.Direction = actor.Direction106 = Heading(); Host.ActorChanged(Actor, ActorChange.Direction); }
            entity.Flags0 |= 0x40000;
            Yielded = true;
            slot.State = (ushort)(slot.State - 1);
            return false;
        }
        if (turns)
        {
            actor.Direction = actor.Direction106 = arrival != 0 ? (ushort)(((entity.Flags0 & 0x8000) != 0 ? actor.Direction11C : actor.Direction106) | 0x8000) : Heading();
            Host.ActorChanged(Actor, ActorChange.Direction);
        }
        slot.Flags &= 0xfe7fffff; slot.State = 0xffff;
        return true;
    }
}
