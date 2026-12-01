// SPDX-License-Identifier: AGPL-3.0-only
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
        // fe 8b var (80089b54): the variable at +1 (800acdb8) takes the party slot whose actor (8005a444) is the running one,
        // 0xff for none; 4 bytes.
        Register(0x18b, static vm =>
        {
            int slot = 0xff;
            for (int at = 0; at < 3; at++) if (vm.Host.PartyActor(at) == vm.Actor) { slot = at; break; }
            vm.Set(vm.U16(2), slot);
            vm.Advance(4);
        });
        // fe 05 actor layer target (80095cc4): the actor (8009cdb4 +1) stands on walk layer "layer" (800acdec +2 against
        // its +0x10) -> PC + 7; none (0xff) or another layer -> PC = target.
        Register(0x105, static vm =>
        {
            int target = vm.ActorOperand(2);
            if (target != 0xff)
            {
                vm.Target(target, "fe 05");
                if (vm.ImmediateOrVariable(3) == (short)vm.Host.ActorLayer(target)) { vm.Advance(7); return; }
            }
            vm.JumpTo(vm.U16(5));
        });
        // ca var y x flags (8009a824): the variable at +1 (800acdb8, 800a3074) takes ratan2(y, x) (8004b32c, s16) of y +3
        // (8009cfbc, flags +7 bit 0x40) and x +5 (8009d000, 0x20); 8 bytes.
        Register(0xca, static vm =>
        {
            int flags = vm.U8(7);
            vm.Set(vm.U16(1), (short)vm.Host.Ratan2(vm.Operand(3, flags, 0x40), vm.Operand(5, flags, 0x20)));
            vm.Advance(8);
        });
        // fe 8d n (8008f394): 800b233c = n (800acdec +1); 4 bytes.
        Register(0x18d, static vm => { vm.Host.Control.Word233C = (short)vm.ImmediateOrVariable(2); vm.Advance(4); });
        // fe bc flags (80087d80): campaign +0x1834 = s16 at +1 (flags +3 bit 0x80) or the variable; 5 bytes.
        Register(0x1bc, static vm => { vm.Host.TravelFlags = vm.Operand(2, vm.U8(4), 0x80) & 0xffff; vm.Advance(5); });
        // fe ba x y z heading flags (80087c34): campaign +0x182c, +0x182e, +0x1830, +0x1832 = the s16 at +1, +3, +5, +7
        // (8009cf78 / 8009cfbc / 8009d000 / 8009d044: flags +9 bits 0x80 / 0x40 / 0x20 / 0x10) or the variable, each
        // stored before the next is read; 11 bytes.
        Register(0x1ba, static vm =>
        {
            int flags = vm.U8(10);
            for (int index = 0; index < 4; index++) vm.Host.SetSavedYggdrasil(index, vm.Operand(2 + 2 * index, flags, 0x80 >> index));
            vm.Advance(11);
        });
        // fe de character bits (80087148): campaign +0x16da + 0x20 * character |= bits (both 800acdec, +1 and +3), the
        // character's Gear command flags. Retail has no bound: a character past the eleven records ORs into the cells
        // after them (+0x1820..), which this runtime refuses; 6 bytes.
        Register(0x1de, static vm =>
        {
            int character = vm.ImmediateOrVariable(2), bits = vm.ImmediateOrVariable(4);
            if ((uint)character > 10) throw vm.Error($"fe de: character {character} lies past the eleven ability records (campaign +0x16da + 0x20 * {character})");
            vm.Host.SetGearCommandFlags(character, vm.Host.GearCommandFlags(character) | bits);
            vm.Advance(6);
        });
        // fe 76 var x1 y1 z1 x2 y2 z2 flags (80098738): the variable at +1 (800acdb8, 800a3074) takes the length (80099a04:
        // SQR of the s16-truncated differences, square root) of (x2 - x1, y2 - y1, z2 - z1). The operands at +3 .. +0xd read
        // the flags at +0xf through 8009cfbc, 8009d000, 8009d000, 8009d044, 8009d088, 8009d088: bits 0x40, 0x20, 0x20, 0x10,
        // 8, 8 (z1 shares y1's bit, z2 y2's); 17 bytes.
        Register(0x176, static vm =>
        {
            int flags = vm.U8(16);
            int x1 = vm.Operand(4, flags, 0x40), y1 = vm.Operand(6, flags, 0x20), z1 = vm.Operand(8, flags, 0x20);
            int x2 = vm.Operand(10, flags, 0x10), y2 = vm.Operand(12, flags, 8), z2 = vm.Operand(14, flags, 8);
            vm.Set(vm.U16(2), Xeno.Battling.BattlingMath.Length(new Xeno.Battling.BattlingVector(x2 - x1, z2 - z1, y2 - y1)));
            vm.Advance(17);
        });
        // fe d2 (8008752c): nothing but the PC; 4 bytes.
        Register(0x1d2, static vm => vm.Advance(4));
        // d5 mask (80092628): 800b217a = the u16 at +1 (800acdb8, raw); 3 bytes.
        Register(0xd5, static vm => { vm.Host.ButtonMask = vm.U16(1); vm.Advance(3); });
    }
}
