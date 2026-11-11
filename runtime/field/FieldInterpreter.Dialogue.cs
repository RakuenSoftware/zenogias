namespace Xeno.Field;

/// <summary>Dialogue window family (field overlay; dialogue entry 8009c5a8). One handler per opcode.</summary>
public sealed partial class FieldInterpreter
{
    private void RegisterDialogue()
    {
        // cf x y w h (8009ce48): the window style from byte operands: x*2 (+0x88), y (+0x8a), width*3 (+0x82), height (+0x83).
        Register(0xcf, vm =>
        {
            var entity = vm.Entity;
            entity.WindowX = (short)(vm.U8(1) * 2); entity.WindowY = (short)vm.U8(2);
            entity.WindowWidth = (byte)(vm.U8(3) * 3); entity.WindowHeight = (byte)vm.U8(4);
            vm.Advance(5);
        });
        // d0 x y w h flags (8009cee0): the same from five 800acdec operands, with the flags word (+0x84).
        Register(0xd0, vm =>
        {
            var entity = vm.Entity;
            entity.WindowX = (short)vm.ImmediateOrVariable(1); entity.WindowY = (short)vm.ImmediateOrVariable(3);
            entity.WindowWidth = (byte)(vm.ImmediateOrVariable(5) * 3); entity.WindowHeight = (byte)vm.ImmediateOrVariable(7);
            entity.WindowFlags = (uint)vm.ImmediateOrVariable(9);
            vm.Advance(11);
        });
        // f4 n (8009be9c): n != 0 clears the window style; n == 0 closes the actor's open window (8009cd18, +0x0c = 0).
        // Either way the instruction ends the actor's frame (800b00c0 = 1).
        Register(0xf4, vm =>
        {
            var entity = vm.Entity;
            if (vm.U8(1) != 0) { entity.WindowWidth = 0; entity.WindowX = 0; entity.WindowY = 0; entity.WindowHeight = 0; entity.WindowFlags = 0; }
            else if (vm.Host.DialogueWindow(vm.Actor) >= 0) vm.Host.CloseDialogueWindow(vm.Actor);
            vm.Advance(2);
            vm.Yielded = true;
        });
            // 9c (8009bb0c): wait for the actor's dialogue window. With no window: budget + 8, variable 0x14 = the choice (+0x81),
        // next instruction. With one: yield until the window actor's script entity has +4 bit 0x200; then, unless bit 0 of
        // the style flags (+0x84 high half, or its low half when the high one is 0) keeps the window, end the slot when its
        // priority is not 7 (800a1b70), start closing the window and yield.
        Register(0x9c, vm =>
        {
            int window = vm.Host.DialogueWindow(vm.Actor);
            if (window < 0) { vm.Budget += 8; vm.Set(0x14, vm.Entity.DialogueChoice); vm.Advance(1); return; }
            if ((uint)window >= (uint)vm.Entities.Length) throw vm.Error($"9c: dialogue window actor {window} has no script entity");
            vm.Yielded = true;
            if ((vm.Entities[window].Flags4 & 0x200) == 0) return;
            uint flags = vm.Entity.WindowFlags, kept = (flags >> 16) != 0 ? flags >> 16 : flags & 0xffff;
            if ((kept & 1) != 0) return;
            if (vm.Entity.Current.Priority != 7) vm.EndSlot(); // 800a1b70, the 00 handler
            vm.Host.CloseDialogueWindow(vm.Actor);
            vm.Yielded = true;
        });
        // fe0d portrait (8008cf9c): operand +2 (800acdec) through 8008cf3c: 0xfd/0xfe/0xff = the character of party slot
        // 0/1/2 (80062590..98), 0xfc = 0xff (none), else itself; stored as entity +0x80.
        Register(0x10d, vm =>
        {
            int value = vm.ImmediateOrVariable(2);
            int portrait = value switch { 0xff => vm.Host.PartyCharacter(2), 0xfe => vm.Host.PartyCharacter(1), 0xfd => vm.Host.PartyCharacter(0), 0xfc => 0xff, _ => value };
            vm.Entity.DialoguePortrait = (byte)portrait;
            vm.Advance(4);
        });
        // d6 mode (800925a0): transition mode (800b217c); modes 0, 1, 2 set its length to 8, 6, 4 frames (800b21d6).
        Register(0xd6, vm =>
        {
            int mode = vm.ImmediateOrVariable(1);
            vm.Host.DialogueTransition(mode, mode switch { 0 => 8, 1 => 6, 2 => 4, _ => -1 });
            vm.Advance(3);
        });
    }
}
