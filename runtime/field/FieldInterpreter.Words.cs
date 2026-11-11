namespace Xeno.Field;

/// <summary>
/// Opcodes that read or write one state word each: fe 38 (8008e1b4) the distance between two actors, fe 9f (800883d4) a
/// character's party lock bit, d5 (80092628) the pad mask.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterWords()
    {
        // fe 38 var a b (8008e1b4): the variable at +1 (800acdb8, 800a3074) takes the x/z distance of actors a and b
        // (8009cdb4 at +3 / +4; their whole x +0x22 and z +0x2a through 80099a4c), 0 when either is none (0xff); 6 bytes.
        Register(0x138, static vm =>
        {
            int a = vm.ActorOperand(4), b = vm.ActorOperand(5), distance = 0;
            if (a != 0xff && b != 0xff)
            {
                vm.Target(a, "fe 38"); vm.Target(b, "fe 38");
                var at = vm.Host.ActorPosition(a); var there = vm.Host.ActorPosition(b);
                distance = Root((short)(at.X >> 16) - (short)(there.X >> 16), (short)(at.Z >> 16) - (short)(there.Z >> 16));
            }
            vm.Set(vm.U16(2), distance);
            vm.Advance(6);
        });
        // fe 9f mode character (800883d4): the character (800acdec +2, 8008cf3c; none 0xff does nothing) is locked in the
        // party (campaign +0x2318 bit set) for mode 0, released for any other; 5 bytes.
        Register(0x19f, static vm =>
        {
            int character = vm.CharacterOperand(vm.ImmediateOrVariable(3));
            if (character != 0xff)
            {
                int bit = 1 << (character & 31);
                vm.Host.PartyLockBits = (vm.U8(2) == 0 ? vm.Host.PartyLockBits | bit : vm.Host.PartyLockBits & ~bit) & 0xffff;
            }
            vm.Advance(5);
        });
        // d5 mask (80092628): 800b217a = the u16 at +1 (800acdb8, raw); 3 bytes.
        Register(0xd5, static vm => { vm.Host.ButtonMask = vm.U16(1); vm.Advance(3); });
    }
}
