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
            else if (vm.Host.DialogueWindowOpen(vm.Actor)) vm.Host.CloseDialogueWindow(vm.Actor);
            vm.Advance(2);
            vm.Yielded = true;
        });
    }
}
