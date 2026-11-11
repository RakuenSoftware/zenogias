namespace Xeno.Field;

/// <summary>
/// Opcodes on the actors' drawn objects and the draw pass's words: the sprite blend fe 5e (8008f2d8), the colour triples
/// fe 5f / fe 9a (8008f1c8 / 8008f0b4), the page tables fe a6 / fe a7 (800888a4 / 800889bc), the party sprite's signal
/// fe c1 (80088508), the ordering-table boundary fe 6a (8008a604) and the model turn fe 6f (8008b45c). The drawn object
/// is the sprite owner's (the host's sprite task over <see cref="FieldActor.Model"/>); the script entity words are this
/// interpreter's.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterDrawing()
    {
        // fe 5e mode (8008f2d8): 80023290(the running actor's drawn object, mode); 4 bytes.
        Register(0x15e, static vm => { vm.Host.SpriteBlend(vm.Actor, vm.ImmediateOrVariable(2)); vm.Advance(4); });
        // fe 5f flags r g b (8008f1c8): the running actor's colour triples (+0xfc.. with flags bit 0, +0xff.. with bit 1)
        // take the three operands (800acdec, low bytes); 9 bytes.
        Register(0x15f, static vm => { vm.SetColours(vm.Host.Actor(vm.Actor), vm.U8(2), 3); vm.Host.ActorChanged(vm.Actor, ActorChange.SpriteLook); vm.Advance(9); });
        // fe 9a flags actor r g b (8008f0b4): the same for the named actor (8009cdb4; 0xff, an empty party slot, none);
        // 10 bytes.
        Register(0x19a, static vm =>
        {
            int target = vm.ActorOperand(3);
            if (target != 0xff) { vm.Target(target, "fe 9a"); vm.SetColours(vm.Host.Actor(target), vm.U8(2), 4); vm.Host.ActorChanged(target, ActorChange.SpriteLook); }
            vm.Advance(10);
        });
        // fe a6 page (800888a4): the running actor's drawn object gets a page table of two entries (8002303c(object, 2, 0)),
        // entry 1 = (page &amp; 0xf) &lt;&lt; 6 and ((page &gt;&gt; 4) &lt;&lt; 8) + row; the script entity keeps the page in +0x12c bits 24..27,
        // the row word's low 9 bits in +0x130 bits 0..8, the table kind 1 in +0x12c bits 16..17 (bits 18..23 cleared); 6 bytes.
        Register(0x1a6, static vm =>
        {
            var (page, row) = vm.PageEntry(2);
            var entity = vm.Entity;
            entity.Flags12C = (entity.Flags12C & 0xf003ffffu) | (uint)page << 24;
            entity.Flags130 = (entity.Flags130 & ~0x1ffu) | (uint)(row & 0x1ff);
            entity.Flags12C = (entity.Flags12C & 0xfffcffffu) | 0x10000u;
            vm.Host.SpritePages(vm.Actor, [((short)(page << 6), (short)row)]);
            vm.Advance(6);
        });
        // fe a7 page row page row (800889bc): three entries (8002303c(object, 3, 0)), entries 1 and 2 as fe a6's; +0x12c bits
        // 24..27 the first page, +0x130 bits 0..8 / 15..18 / 19..27 the first row, the second page and the second row, kind 2
        // in +0x12c bits 16..17; 10 bytes.
        Register(0x1a7, static vm =>
        {
            var (page, row) = vm.PageEntry(2);
            var (page2, row2) = vm.PageEntry(6);
            var entity = vm.Entity;
            entity.Flags12C = (entity.Flags12C & 0xf003ffffu) | (uint)page << 24;
            entity.Flags130 = (entity.Flags130 & ~0x1ffu) | (uint)(row & 0x1ff);
            entity.Flags130 = (entity.Flags130 & 0xfff801ffu) | (uint)page2 << 15;
            entity.Flags130 = (entity.Flags130 & 0xf007ffffu) | (uint)(row2 & 0x1ff) << 19;
            entity.Flags12C = (entity.Flags12C & 0xfffcffffu) | 0x20000u;
            vm.Host.SpritePages(vm.Actor, [((short)(page << 6), (short)row), ((short)(page2 << 6), (short)row2)]);
            vm.Advance(10);
        });
        // fe c1 var var slot (80088508): four more instructions this run (800afc7c + 4); the actor of party slot "slot"
        // (800acdec(5), 8005a444): the first variable takes its drawn object's signal (travel record +0x7c, +0x0c), the second
        // the actor, and a signal other than 1 is cleared; an empty slot (0xff) writes 0 to both; 8 bytes.
        Register(0x1c1, static vm =>
        {
            vm.Budget += 4;
            int slot = vm.ImmediateOrVariable(6);
            if ((uint)slot > 2) throw vm.Error($"fe c1: party slot {slot} (retail reads 8005a444 + 4 * slot past the three slots)");
            int actor = vm.Host.PartyActor(slot);
            if (actor == 0xff) { vm.Set(vm.U16(2), 0); vm.Set(vm.U16(4), 0); vm.Advance(8); return; }
            vm.Target(actor, "fe c1");
            int signal = vm.Host.SpriteSignal(actor) & 0xffff;
            vm.Set(vm.U16(2), signal);
            vm.Set(vm.U16(4), actor);
            if (signal != 1) vm.Host.ClearSpriteSignal(actor);
            vm.Advance(8);
        });
        // fe c5 slot record (80086f7c): +0x128 = slot &lt;&lt; 12 | record (800acdec +1, +3; u16), the rig record the running
        // actor's model is drawn on; 6 bytes.
        Register(0x1c5, static vm =>
        {
            vm.Host.Actor(vm.Actor).RigRecord = (ushort)(vm.ImmediateOrVariable(2) << 12 | vm.ImmediateOrVariable(4));
            vm.Host.ActorChanged(vm.Actor, ActorChange.RigRecord);
            vm.Advance(6);
        });
        // fe 5b rate (8008b210): +0x11e, the running actor's turn rate in the facing pass (800acdec +1); 4 bytes.
        Register(0x15b, static vm => { vm.Host.Actor(vm.Actor).TurnRate11E = (short)vm.ImmediateOrVariable(2); vm.Advance(4); });
        // dd form lift flags (80091e00): +0x134 bits 5..6 = form &amp; 3 (8009cf78, flags +5 bit 0x80), +0xee = lift
        // (8009cfbc, 0x40); 6 bytes.
        Register(0xdd, static vm =>
        {
            int flags = vm.U8(5); var words = vm.Host.Actor(vm.Actor);
            words.SpriteDrawMode = vm.Operand(1, flags, 0x80) & 3;
            words.SpriteLift = (short)vm.Operand(3, flags, 0x40);
            vm.Host.ActorChanged(vm.Actor, ActorChange.SpriteLook);
            vm.Advance(6);
        });
        // fe 1d a b c flags (800984ec): the draw's turn steps 800b21ae (8009cf78, 0x80), 800b21b0 (8009cfbc, 0x40), 800b21b2
        // (8009d000, 0x20); 800b21d2 |= 0x80; 9 bytes.
        Register(0x11d, static vm =>
        {
            int flags = vm.U8(8); var control = vm.Host.Control;
            for (int word = 0; word < 3; word++) control.TurnSteps[word] = (short)vm.Operand(2 + 2 * word, flags, 0x80 >> word);
            control.TurnFlags |= 0x80;
            vm.Advance(9);
        });
        // fe 70 n (80089f54): 800b21d2 = n - 0x80 (800acdec +1, a byte); 4 bytes.
        Register(0x170, static vm => { vm.Host.Control.TurnFlags = (byte)(vm.ImmediateOrVariable(2) - 0x80); vm.Advance(4); });
        // fe ce n (800a0dc0): 800b234a = n (800acdec +1), the mecha module's frame word; 4 bytes.
        Register(0x1ce, static vm => { vm.Rigs.FrameWord = (short)vm.ImmediateOrVariable(2); vm.Advance(4); });
        // fe 46 mode (8008ae5c): +4 bit 0x20000 set for mode 0, cleared for any other; 3 bytes.
        Register(0x146, static vm => { if (vm.U8(2) == 0) vm.Entity.Flags4 |= 0x20000; else vm.Entity.Flags4 &= ~0x20000u; vm.Advance(3); });
        // fe 6a boundary (8008a604): the ordering-table boundary 800b21d4 (s16); 4 bytes.
        Register(0x16a, static vm => { vm.Host.Control.DrawBoundary = (short)vm.ImmediateOrVariable(2); vm.Advance(4); });
        // fe 6f x z y flags (8008b45c): the model turn angles 800b2184 (8009cf78, flags 0x80), 800b2188 (8009cfbc, 0x40) and
        // 800b2186 (8009d000, 0x20); 9 bytes.
        Register(0x16f, static vm =>
        {
            int flags = vm.U8(8);
            vm.ObjectTurnX = (short)vm.Operand(2, flags, 0x80);
            vm.ObjectTurnZ = (short)vm.Operand(4, flags, 0x40);
            vm.ObjectTurnY = (short)vm.Operand(6, flags, 0x20);
            vm.Advance(9);
        });
    }

    /// <summary>fe 5f / fe 9a: the three operands at <paramref name="at"/> (800acdec, stored as bytes) into the first colour
    /// triple when <paramref name="flags"/> has bit 0, into the second when it has bit 1 (read again).</summary>
    private void SetColours(FieldActor words, int flags, int at)
    {
        if ((flags & 1) != 0) for (int channel = 0; channel < 3; channel++) words.Colours[channel] = (byte)ImmediateOrVariable(at + 2 * channel);
        if ((flags & 2) != 0) for (int channel = 0; channel < 3; channel++) words.Colours[3 + channel] = (byte)ImmediateOrVariable(at + 2 * channel);
    }

    /// <summary>fe a6 / fe a7's operand pair at <paramref name="at"/>: the page (low four bits of the first, 800acdec) and
    /// the row word ((first &gt;&gt; 4) &lt;&lt; 8) + second.</summary>
    private (int Page, int Row) PageEntry(int at)
    {
        int first = ImmediateOrVariable(at);
        return (first & 0xf, ((first >> 4) << 8) + ImmediateOrVariable(at + 2));
    }
}
