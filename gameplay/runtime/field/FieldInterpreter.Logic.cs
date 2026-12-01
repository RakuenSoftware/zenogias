// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The interpreter's own opcodes: control flow, calls, requests between actors, waits and variable arithmetic.
/// Each handler follows the retail handler named in its comment.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterLogic()
    {
        Register(0x00, static vm => vm.EndSlot());                                  // 800a1b70
        Register(0x01, static vm => vm.JumpTo(vm.U16(1)));                         // 800a1e74
        // a6 n (80097410): PC += 3 + 3 * n (n through 800acdec): the n-th of the three-byte instructions that follow (a jump
        // table: the static decoder reads on into entry 0).
        Register(0xa6, static vm => vm.Advance(3 + 3 * vm.ImmediateOrVariable(1)));
        Register(0x02, static vm => vm.If());                                      // 800a1bd0
        Register(0x04, static vm => vm.RestartMainScripts());                      // 800a1a8c
        Register(0x05, static vm => vm.Call(3));                                   // 800a17f4
        Register(0x06, static vm => vm.Call(5));                                   // 800a1730
        Register(0x07, static vm => vm.Request(RequestMode.Start));                // 8009eb78
        Register(0x08, static vm => vm.Request(RequestMode.UntilRunning));         // 8009ed68
        Register(0x09, static vm => vm.Request(RequestMode.UntilDone));            // 8009f0a0
        Register(0x0d, static vm => vm.Return());                                  // 800a18b8
        foreach (int nop in new[] { 0x13, 0xfd, 0xff }) Register(nop, static vm => vm.Advance(1)); // 800a2fc0
        Register(0x26, static vm => vm.Wait());                                    // 8009dd34
        Register(0x35, static vm => vm.Store(vm.Operand(3, vm.U8(5), 0x40), 6));  // 8009d9a4
        Register(0x36, static vm => vm.Store(1, 3));                               // 8009d960
        Register(0x37, static vm => vm.Store(0, 3));                               // 8009d91c
        Register(0x38, static vm => vm.Store(vm.Get(vm.U16(1)) + vm.Operand(3, vm.U8(5), 0x40), 6)); // 8009d890
        Register(0x39, static vm => vm.Store(vm.Get(vm.U16(1)) - vm.Operand(3, vm.U8(5), 0x40), 6)); // 8009d804
        Register(0x3a, static vm => vm.Store(vm.Get(vm.U16(1)) | 1 << vm.Operand(3, vm.U8(5), 0x40), 6)); // 8009d644
        Register(0x3b, static vm => vm.Store(vm.Get(vm.U16(1)) & ~(1 << vm.Operand(3, vm.U8(5), 0x40)), 6)); // 8009d408
        // fe 0a / fe 0b packed (8008d684 / 8008d700): bit (packed &amp; 15) of the variable packed &gt;&gt; 4 set / cleared; 4 bytes.
        Register(0x10a, static vm => { int packed = vm.U16(2), variable = packed >> 4; vm.Set(variable, vm.Get(variable) | 1 << (packed & 15)); vm.Advance(4); });
        Register(0x10b, static vm => { int packed = vm.U16(2), variable = packed >> 4; vm.Set(variable, vm.Get(variable) & ~(1 << (packed & 15))); vm.Advance(4); });
        // fe 30..fe 33 mask target (8008e3e8 / 8008e414 / 8008e440 / 8008e46c -> 8008e148): the running entity's halfword
        // +0 / +2 / +4 / +6 (flags0 low / high, flags4 low / high) shares a bit with the u16 at +2: PC + 6, else PC = u16 at
        // +4. fe 34..fe 37 mask actor target (8008e298 / 8008e2ec / 8008e340 / 8008e394 -> 8008e0dc): the same on the
        // entity of the actor operand at +4 (8009cdb4); PC + 7, else PC = u16 at +5.
        for (int half = 0; half < 4; half++)
        {
            int word = half;
            Register(0x130 + half, vm => vm.FlagBranch(vm.Entity, word, 6, 4));
            Register(0x134 + half, vm =>
            {
                int actor = vm.ActorOperand(4);
                if ((uint)actor >= (uint)vm.Entities.Length) throw vm.Error($"fe {0x34 + word:x2}: actor {actor} has no entity (retail reads past the actor table)");
                vm.FlagBranch(vm.Entities[actor], word, 7, 5);
            });
        }
        Register(0xdf, static vm => { int divisor = vm.Operand(3, vm.U8(5), 0x40); vm.Store(vm.Get(vm.U16(1)) / (divisor == 0 ? 1 : divisor), 6); }); // 8009d768: 0 divides by 1
        Register(0xde, static vm => vm.Store(unchecked(vm.Get(vm.U16(1)) * vm.Operand(3, vm.U8(5), 0x40)), 6)); // 8009d6d8
        // 6d / 6e var angle amplitude flags (8009a6ac / 8009a768): var = (rsin / rcos(angle) * amplitude) >> 12 (8003f8b0 /
        // 8003f8cc); angle +3 (flags 0x40), amplitude +5 (0x20); 8 bytes.
        Register(0x6d, static vm => vm.Store(unchecked(Xeno.Battling.BattlingMath.Sin(vm.Operand(3, vm.U8(7), 0x40)) * vm.Operand(5, vm.U8(7), 0x20)) >> 12, 8));
        Register(0x6e, static vm => vm.Store(unchecked(Xeno.Battling.BattlingMath.Cos(vm.Operand(3, vm.U8(7), 0x40)) * vm.Operand(5, vm.U8(7), 0x20)) >> 12, 8));
        Register(0x3c, static vm => vm.Store(vm.Get(vm.U16(1)) + 1, 3));         // 8009d340
        Register(0x3d, static vm => vm.Store(vm.Get(vm.U16(1)) - 1, 3));         // 8009d3a4
        Register(0x3e, static vm => vm.Store(vm.Get(vm.U16(1)) & vm.Operand(3, vm.U8(5), 0x40), 6)); // 8009d5b8
        Register(0x3f, static vm => vm.Store(vm.Get(vm.U16(1)) | vm.Operand(3, vm.U8(5), 0x40), 6)); // 8009d52c
        Register(0x40, static vm => vm.Store(vm.Get(vm.U16(1)) ^ vm.Operand(3, vm.U8(5), 0x40), 6)); // 8009d4a0
        Register(0x41, static vm => vm.Store(vm.Get(vm.U16(1)) << vm.ImmediateOrVariable(3), 5)); // 8009d2d0 (sllv)
        Register(0x42, static vm => vm.Store(vm.Get(vm.U16(1)) >> vm.ImmediateOrVariable(3), 5)); // 8009d260 (srav)
        // 49 base var index mode (80093d48): the variable at +3 (800acdb8, 800a3074) takes the halfword of the script at
        // (base +1 (raw u16) + index +5 (800acdec)) & 0xffff, unsigned when byte +7 is 0 and sign-extended otherwise; 8 bytes.
        Register(0x49, static vm =>
        {
            int at = (vm.U16(1) + vm.ImmediateOrVariable(5)) & 0xffff;
            if (at + 1 >= vm.Code.Length) throw vm.Error($"49 reads the script halfword at 0x{at:x4}, past the script's 0x{vm.Code.Length:x} bytes");
            int word = vm.Code[at] | vm.Code[at + 1] << 8;
            vm.Set(vm.U16(3), vm.U8(7) == 0 ? word : (short)word);
            vm.Advance(8);
        });
        Register(0x43, static vm => { int variable = vm.U16(1); vm.Set(variable, vm.Host.KernelRandom()); vm.Advance(3); });   // 8009d198: rand()
        // a8 (8009d1f0): rand() first, then the limit operand: variable = rand * (limit + 1) >> 15.
        Register(0xa8, static vm => { int draw = vm.Host.KernelRandom(); vm.Set(vm.U16(1), (int)((long)draw * (vm.ImmediateOrVariable(3) + 1)) >> 15); vm.Advance(5); });
        Register(0x92, static vm => vm.ResetSlots());                              // 800a19b0
        // fb (8008d780): bit (u16 +1 & 0xf) of the variable at byte offset u16 +1 >> 4 (800a3018): set falls through 5
        // bytes, clear jumps to u16 +3.
        Register(0xfb, static vm => vm.Branch((vm.Get(vm.U16(1) >> 4 & ~1) & (1 << (vm.U16(1) & 0xf))) != 0, 5, 3));
        Register(0x84, static vm => vm.Branch(vm.Get(0) < vm.ImmediateOrVariable(1), 5, 3));  // 80096644
        Register(0x85, static vm => vm.Branch(vm.ImmediateOrVariable(1) < vm.Get(0), 5, 3));  // 800966b4
        Register(0x86, static vm => vm.Branch(vm.Get(0) == vm.ImmediateOrVariable(1), 5, 3)); // 80096724
        Register(0x87, static vm => { vm.Budget += 0x20; vm.Set(0, vm.ImmediateOrVariable(1)); vm.Advance(3); });   // 80096790: variable 0 = operand
        Register(0x88, static vm => { vm.Set(vm.U16(1), vm.Get(0)); vm.Advance(3); });                          // 800967e8: variable (u16 +1) = variable 0
        Register(0x1f, static vm => vm.MovementClasses());                         // 8009e1a0
        Register(0x20, static vm => vm.ScriptFlags());                             // 8009e10c
        Register(0x2a, static vm => vm.Flag0(0x20000, true, 1));                  // 8009da1c
        Register(0x2b, static vm => vm.Flag0(0x20000, false, 1));                 // 8009da44
        Register(0xcd, static vm => vm.Flag0(0x800000, true, 1));                 // 8009da70
        Register(0xce, static vm => vm.Flag0(0x800000, false, 1));                // 8009da98
        Register(0xc6, static vm => { vm.Budget += 0x20; vm.Advance(1); });        // 800a1e9c: 0x20 more instructions this run
        Register(0x31, static vm => vm.Branch((vm.U16(1) & vm.Host.Buttons & 0xffff) != 0, 5, 3));            // 800961a0 -> 80096078
        Register(0x32, static vm => vm.Branch((vm.U16(1) & vm.Host.AccumulatedButtons & 0xffff) != 0, 5, 3)); // 800961c8
        Register(0x33, static vm => { vm.Host.AccumulatedButtons = 0; vm.Advance(1); });                       // 800961f0
        Register(0xe2, static vm => vm.Branch(vm.U16(1) == (vm.Host.Buttons & 0xffff), 5, 3));                // 80096150 -> 800960e4
        Register(0xe3, static vm => vm.Branch(vm.U16(1) == (vm.Host.AccumulatedButtons & 0xffff), 5, 3));     // 80096178
        Register(0x107, static vm => vm.Flag4Switch(0x400));                       // 8008d604
        Register(0xbc, static vm => { vm.DefaultDrawing(); vm.Advance(1); });      // 800a0d3c
    }

    /// <summary>Sets or clears bits of entity +0 and advances.</summary>
    private void Flag0(uint bits, bool set, int length)
    {
        Entity.Flags0 = set ? Entity.Flags0 | bits : Entity.Flags0 & ~bits;
        Advance(length);
    }

    /// <summary>fe 07-style switch (8008d604): byte after the fe opcode 0 clears, 1 sets entity +4 bits; other values leave them.</summary>
    private void Flag4Switch(uint bits)
    {
        int mode = U8(2);
        if (mode == 0) Entity.Flags4 &= ~bits;
        else if (mode == 1) Entity.Flags4 |= bits;
        Advance(3);
    }

    /// <summary>1f (8009e1a0): byte +1 bits 0..2 into +4 bits 0..2, bits 4..6 into +4 bits 3..5 (the actor's movement classes).</summary>
    private void MovementClasses()
    {
        int value = U8(1);
        uint flags = (Entity.Flags4 & ~7u) | (uint)(value & 7);
        Entity.Flags4 = (flags & ~0x38u) | (uint)((value >> 1) & 0x38);
        Advance(2);
    }

    /// <summary>
    /// 20 (8009e10c): operand 800acdec +1 mapped into entity +0 (mask 0xf7ffff43 cleared first): bit 0 -> 0x80,
    /// 2 -> 0x20, 3 -> 0x10, 4 -> 8, 5 -> 4, 6 -> 0x8000000.
    /// </summary>
    private void ScriptFlags()
    {
        int value = ImmediateOrVariable(1);
        uint bits = (uint)(value & 1) << 7;
        if ((value & 4) != 0) bits |= 0x20;
        if ((value & 8) != 0) bits |= 0x10;
        if ((value & 0x10) != 0) bits |= 8;
        if ((value & 0x20) != 0) bits |= 4;
        if ((value & 0x40) != 0) bits |= 0x8000000;
        Entity.Flags0 = (Entity.Flags0 & 0xf7ffff43) | bits;
        Advance(3);
    }

    /// <summary>Stores into the variable named by u16 at +1 and advances.</summary>
    /// <summary>8008e148 / 8008e0dc: halfword <paramref name="word"/> (0..3: +0 / +2 / +4 / +6) of the entity's flag words
    /// against the mask u16 at +2.</summary>
    private void FlagBranch(FieldScriptEntity entity, int word, int length, int target)
    {
        uint flags = word < 2 ? entity.Flags0 : entity.Flags4;
        int half = (int)(flags >> ((word & 1) * 16)) & 0xffff;
        if ((half & U16(2)) != 0) Advance(length); else JumpTo(U16(target));
    }

    private void Store(int value, int length)
    {
        Set(U16(1), value);
        Advance(length);
    }

    /// <summary>True: PC += length; false: PC = u16 at +targetOffset (the retail branch form).</summary>
    private void Branch(bool condition, int length, int targetOffset)
    {
        if (condition) Advance(length);
        else JumpTo(U16(targetOffset));
    }

    /// <summary>
    /// 02 (800a1bd0): control byte +5. High nibble: 0x00 variable/variable, 0x40 variable/literal, 0x80
    /// literal/variable, 0xc0 literal/literal; any other high nibble compares 0 with 0. A literal compared with a
    /// variable takes that variable's signedness (800a2fe0). Low nibble: 0 ==, 1 !=, 2 &gt;, 3 &lt;, 4 &gt;=, 5 &lt;=,
    /// 6 and 9 a&amp;b, 7 !=, 8 a|b, 10 ~a&amp;b, other false. True falls through 8 bytes, false jumps to u16 +6.
    /// </summary>
    private void If()
    {
        int control = U8(5);
        int a = 0, b = 0;
        switch (control & 0xf0)
        {
            case 0x00:
                a = Get(U16(1)); b = Get(U16(3));
                b = Script.IsUnsigned(U16(1)) ? b & 0xffff : (short)b;
                break;
            case 0x40:
                a = Get(U16(1)); b = S16(3);
                b = Script.IsUnsigned(U16(1)) ? b & 0xffff : (short)b;
                break;
            case 0x80:
                a = S16(1); b = Get(U16(3));
                a = Script.IsUnsigned(U16(3)) ? a & 0xffff : (short)a;
                break;
            case 0xc0:
                a = S16(1); b = S16(3);
                break;
        }
        bool result = (control & 0xf) switch
        {
            0 => a == b,
            1 => a != b,
            2 => a > b,
            3 => a < b,
            4 => a >= b,
            5 => a <= b,
            6 or 9 => (a & b) != 0,
            7 => a != b,
            8 => (a | b) != 0,
            10 => (~a & b) != 0,
            _ => false,
        };
        Branch(result, 8, 6);
    }

    /// <summary>04 (800a1a8c): every slot at priority 7 restarts at entry 1; the running slot ends and the frame yields.</summary>
    /// <summary>92 (800a19b0): every slot reset (as 800a2364), running and waited slot 0, +0x84 = 0, call depth 0, the
    /// actor's frame ends; the PC stays, so entry 1 restarts on the next frame.</summary>
    private void ResetSlots()
    {
        var entity = Entity;
        foreach (var slot in entity.Slots) slot.Reset();
        entity.CurrentSlot = 0; entity.WaitedSlot = 0; entity.WindowFlags = 0; entity.Depth = 0;
        Yielded = true;
    }

    private void RestartMainScripts()
    {
        var entity = Entity;
        for (int slot = 0; slot < FieldScriptEntity.SlotCount; slot++)
            if (entity.Slots[slot].Priority == 7) entity.Slots[slot].Pc = (ushort)Script.Entry(Actor, 1);
        var current = entity.Current;
        current.Flags |= 0x3c0000;
        current.Script = 0xff;
        Yielded = true;
    }

    /// <summary>05/06 (800a17f4/800a1730): push PC+length at the call depth (+0x12c bits 6..8, 4 deep), jump to u16 +1.</summary>
    private void Call(int length)
    {
        var entity = Entity;
        if (entity.Depth == FieldScriptEntity.StackDepth)
        {
            // 800a1810 / 800a1870 -> 800a18a4: the optional debug print is followed only by
            // 800b00c0 = 1. Keep this actor's PC, stack and running slot for the next frame.
            CallStackOverflows++;
            LastCallStackOverflow = (Actor, entity.Pc);
            Yielded = true;
            return;
        }
        entity.Stack[entity.Depth] = (ushort)(entity.Pc + length);
        entity.Pc = (ushort)U16(1);
        entity.Depth = entity.Depth + 1;
    }

    /// <summary>0d (800a18b8): pop the call stack; with an empty stack the slot ends as with 00.</summary>
    private void Return()
    {
        var entity = Entity;
        if (entity.Depth == 0) { EndSlot(); return; }
        entity.Depth = entity.Depth - 1;
        entity.Pc = entity.Stack[entity.Depth];
    }

    /// <summary>
    /// 26 (8009dd34): the slot counter (+0x8e) is loaded with the operand (800acdec +1) when zero, otherwise counts
    /// down; the instruction completes when the counter is zero. Always ends the frame.
    /// </summary>
    private void Wait()
    {
        var slot = Entity.Current;
        slot.Counter = slot.Counter == 0 ? (byte)ImmediateOrVariable(1) : (byte)(slot.Counter - 1);
        if (slot.Counter == 0) Advance(3);
        Yielded = true;
    }

    private enum RequestMode { Start, UntilRunning, UntilDone }

    /// <summary>
    /// 07/08/09: request script (byte +2 &amp; 0x1f) of actor (byte +1, 8009cdb4) at priority byte+2 &gt;&gt; 5.
    /// 07 (8009eb78) only starts it. 08 (8009ed68) waits until the target runs that slot or the slot is free again;
    /// 09 (8009f0a0) waits until the slot is free again. A script the target already holds (8009eb48) is not started;
    /// with no free slot (priority 0xf and not reserved) the instruction repeats. An empty party slot (0xff) or a
    /// target with +4 bit 0x100000 skips the request (the latter also clears the waiting state).
    /// </summary>
    private void Request(RequestMode mode)
    {
        int target = ActorOperand(1);
        if (target == 0xff) { Advance(3); return; }
        if ((uint)target >= (uint)Entities.Length) throw Error($"request names actor {target} of {Entities.Length}");
        var other = Entities[target];
        var self = Entity;
        if ((other.Flags4 & 0x100000) != 0)
        {
            self.Current.Status = 0;
            other.Slots[self.WaitedSlot].Reserved = false;
            Advance(3);
            return;
        }
        int script = U8(2) & 0x1f, priority = U8(2) >> 5;
        int status = mode == RequestMode.Start ? 0 : self.Current.Status;
        if (status == 0)
        {
            if (Holds(other, script)) { Advance(3); return; }
            int free = -1;
            for (int slot = 0; slot < FieldScriptEntity.SlotCount; slot++)
                if (other.Slots[slot].IsFree && !other.Slots[slot].Reserved) { free = slot; break; }
            if (free < 0) return; // repeats (8009eca4, 8009eedc, 8009f230)
            var started = other.Slots[free];
            started.Pc = (ushort)Script.Entry(target, script);
            started.Priority = priority;
            if (mode == RequestMode.Start)
            {
                started.Script = (byte)script;
                Advance(3);
                return;
            }
            // Retail marks the slot the requester waited on before (the old +0xcf), then records the new one.
            other.Slots[self.WaitedSlot].Reserved = true;
            started.Script = (byte)script;
            self.WaitedSlot = (byte)free;
            self.Current.Status = 1;
            return;
        }
        bool reached = other.CurrentSlot == self.WaitedSlot || other.Slots[self.WaitedSlot].IsFree;
        if (mode == RequestMode.UntilRunning)
        {
            if (status != 1) return; // 8009ee64: other states repeat
            if (!reached) { Yielded = true; return; }
            Advance(3);
            self.Current.Status = 0;
            other.Slots[self.WaitedSlot].Reserved = false;
            return;
        }
        if (status == 1)
        {
            if (reached) self.Current.Status = 2; // 8009f268: checked again by the next execution
            else Yielded = true;
            return;
        }
        if (status == 2)
        {
            if (!other.Slots[self.WaitedSlot].IsFree) { Yielded = true; return; }
            self.Current.Status = 0;
            other.Slots[self.WaitedSlot].Reserved = false;
            Advance(3);
        }
    }

    /// <summary>8009eb48: whether any slot of the entity runs script <paramref name="script"/>.</summary>
    private static bool Holds(FieldScriptEntity entity, int script)
    {
        foreach (var slot in entity.Slots) if (slot.Script == script) return true;
        return false;
    }

    /// <summary>bc (800a0d3c): the default drawing (bank member 0 of the field's sprite banks, 80076ac0(actor, 0, .., 0, 0,
    /// 0x80, 1)); +0 |= 0x100, +4 |= 0x800.</summary>
    private void DefaultDrawing()
    {
        var setup = new FieldSpriteSetup(0, 0, 0, 0, 0x80, 1);
        DrawSprite(Actor, setup); Host.Actor(Actor).Drawing = setup; Host.Actor(Actor).DrawnAsMember = false;
        Entity.Flags0 |= 0x100; Entity.Flags4 |= 0x800;
    }
}
