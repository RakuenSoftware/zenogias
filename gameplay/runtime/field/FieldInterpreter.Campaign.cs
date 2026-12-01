// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// Campaign words the field scripts change directly ([8005a39c] + offset, the one campaign state through the host):
/// gold 8f / 90, HP / EP restores 79 / 7a, recruited bits ba / bb, the assigned Gear fe a1; and fe a2, the wait on the
/// music step.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterCampaign()
    {
        // 8f n (80095fb8): gold += n (800acdec), at most 9999999 (0x98967f, signed compare); 3 bytes.
        Register(0x8f, static vm =>
        {
            int gold = unchecked(vm.Host.Gold + vm.ImmediateOrVariable(1));
            vm.Host.Gold = 0x98967f < gold ? 0x98967f : gold;
            vm.Advance(3);
        });
        // 90 n (8009601c): gold -= n, not below 0; 3 bytes.
        Register(0x90, static vm =>
        {
            int gold = unchecked(vm.Host.Gold - vm.ImmediateOrVariable(1));
            vm.Host.Gold = gold < 0 ? 0 : gold;
            vm.Advance(3);
        });
        // 8c item (8009631c -> 8009635c): one more of the item (800acdec; category = item >> 8, id = its low byte).
        // 8b item target (800962c0): 80095124(item, 800acdec +1) is not -1 -> PC + 5, else PC = target. 80095124 returns 0
        // for an item past the five banks (item &gt;&gt; 8 unsigned 5 or more) and the bank's slot or -1 otherwise.
        Register(0x8b, static vm =>
        {
            int item = vm.ImmediateOrVariable(1);
            if ((uint)(item >> 8) >= 5 || vm.ItemSlotOf(item) != -1) vm.Advance(5); else vm.JumpTo(vm.U16(3));
        });
        Register(0x8c, static vm => { vm.GiveItem(vm.ImmediateOrVariable(1)); vm.Advance(3); });
        // 8e amount target (80095f24): gold (u32) at least the u32 at +1: PC + 7, else PC = u16 at +5.
        Register(0x8e, static vm =>
        {
            uint amount = (uint)(vm.U16(1) | vm.U16(3) << 16);
            if ((uint)vm.Host.Gold >= amount) vm.Advance(7); else vm.JumpTo(vm.U16(5));
        });
        // 34 item variable (80096214): the variable at +3 = the count of the item's slot (the first holding it with a count),
        // or 0; 5 bytes.
        Register(0x34, static vm =>
        {
            int item = vm.ImmediateOrVariable(1), slot = vm.ItemSlotOf(item);
            vm.Set(vm.U16(3), slot < 0 ? 0 : vm.Host.ItemSlot(item >> 8, slot).Count);
            vm.Advance(5);
        });
        // 8d item (8009640c): one fewer of it in its slot; at 0 the slot's id becomes 0xff; 3 bytes.
        Register(0x8d, static vm =>
        {
            int item = vm.ImmediateOrVariable(1), slot = vm.ItemSlotOf(item);
            if (slot >= 0)
            {
                var (held, count) = vm.Host.ItemSlot(item >> 8, slot);
                count = (count - 1) & 0xff;
                vm.Host.SetItemSlot(item >> 8, slot, count == 0 ? 0xff : held, count);
            }
            vm.Advance(3);
        });
        // 7b amount flags (800969fc): the party slots of mask 800aea2c[flags &amp; 3] (7, 1, 2, 4) whose character
        // (80062590) is not 0xff lose amount HP (+0x4c, u16), never below 1 (800968cc); amount s16 at +1 (flags 0x80) or the
        // variable; 4 bytes.
        Register(0x7b, static vm =>
        {
            int amount = vm.Operand(1, vm.U8(3), 0x80);
            int mask = (short)vm.Host.OverlayHalf(PartySlotMasks + 2 * (vm.U8(3) & 3));
            for (int slot = 0; slot < 3; slot++, mask >>= 1)
            {
                int character = vm.Host.PartyCharacter(slot);
                if (character == 0xff || (mask & 1) == 0) continue;
                int hp = (vm.Host.CharacterHp(character) & 0xffff) - amount;
                vm.Host.SetCharacterHp(character, hp > 0 ? hp : 1);
            }
            vm.Advance(4);
        });
        // fe c7 character var (800882b8): the variable at +3 (800acdb8, 800a3074) takes the character's Gear byte (campaign
        // +0x30c + 0xa4 * character; 8008cf3c of 800acdec +1), 0xff for none; 6 bytes.
        Register(0x1c7, static vm =>
        {
            int character = vm.CharacterOperand(vm.ImmediateOrVariable(2));
            vm.Set(vm.U16(4), character == 0xff ? 0xff : vm.Host.CharacterGear(character));
            vm.Advance(6);
        });
        // fe ac amount flags (8008dd6c): 7b for the Gears: the party slots of mask 800aea2c[flags &amp; 3] whose character is not
        // 0xff and whose Gear (8001acf0) is not 0xff: the Gear's HP (+0x60, s32) loses amount, never below 1 (8008dbf0);
        // amount s16 at +2 (flags +4 bit 0x80) or the variable; 5 bytes.
        Register(0x1ac, static vm =>
        {
            int amount = vm.Operand(2, vm.U8(4), 0x80);
            int mask = (short)vm.Host.OverlayHalf(PartySlotMasks + 2 * (vm.U8(4) & 3));
            for (int slot = 0; slot < 3; slot++, mask >>= 1)
            {
                int character = vm.Host.PartyCharacter(slot);
                if (character == 0xff || (mask & 1) == 0) continue;
                int gear = vm.Host.CharacterGear(character);
                if (gear == 0xff) continue;
                int hp = unchecked((int)(uint)vm.Host.GearHp(gear) - amount);
                vm.Host.SetGearHp(gear, (uint)(hp > 0 ? hp : 1));
            }
            vm.Advance(5);
        });
        // fe 3a / fe 3b character (8008ced0 / 8008ce64): bit (8008cf3c character, unless 0xff) set / cleared in the party
        // frame word +0x1d32; 4 bytes.
        Register(0x13a, static vm => { int c = vm.CharacterOperand(vm.ImmediateOrVariable(2)); if (c != 0xff) vm.Host.PartyFrameBits = (vm.Host.PartyFrameBits | 1 << (c & 31)) & 0xffff; vm.Advance(4); });
        Register(0x13b, static vm => { int c = vm.CharacterOperand(vm.ImmediateOrVariable(2)); if (c != 0xff) vm.Host.PartyFrameBits = vm.Host.PartyFrameBits & ~(1 << (c & 31)) & 0xffff; vm.Advance(4); });
        // fe 69 variable character (8008a6e0): the variable at +2 = record +0x77 + +0x78 of the character (8008cf3c of the
        // operand at +4), or 0 for none (0xff); 6 bytes. fe 6b value character (8008a640): record +0x78 = value - +0x77, not
        // below 0 (a byte); nothing for none; 6 bytes.
        Register(0x169, static vm =>
        {
            int character = vm.CharacterOperand(vm.ImmediateOrVariable(4));
            int weight = character == 0xff ? 0 : vm.Host.CharacterWeight(character).Base + vm.Host.CharacterWeight(character).Extra;
            vm.Set(vm.U16(2), weight); vm.Advance(6);
        });
        Register(0x16b, static vm =>
        {
            int character = vm.CharacterOperand(vm.ImmediateOrVariable(4));
            if (character != 0xff)
            {
                int extra = vm.ImmediateOrVariable(2) - vm.Host.CharacterWeight(character).Base;
                vm.Host.SetCharacterWeightExtra(character, extra < 0 ? 0 : extra);
            }
            vm.Advance(6);
        });
        Register(0x1a4, static vm => { vm.Host.RestoreGears(); vm.Advance(2); });                         // fe a4, 80088198
        Register(0x79, static vm => { vm.Host.RestoreCharacters(ether: false); vm.Advance(1); });   // 80097264
        Register(0x7a, static vm => { vm.Host.RestoreCharacters(ether: true); vm.Advance(1); });    // 800972ac
        // ba / bb bit (800965a8 / 800965f4): recruited bit (operand byte) set / cleared in the u16 at +0x1d30; 2 bytes.
        // b9 bit target (80096534): recruited bit "bit" of +0x1d30 set -> PC + 4, else PC = target.
        Register(0xb9, static vm => { if ((vm.Host.RecruitedBits >> (vm.U8(1) & 31) & 1) != 0) vm.Advance(4); else vm.JumpTo(vm.U16(2)); });
        Register(0xba, static vm => { vm.Host.RecruitedBits = (vm.Host.RecruitedBits | 1 << (vm.U8(1) & 31)) & 0xffff; vm.Advance(2); });
        Register(0xbb, static vm => { vm.Host.RecruitedBits = vm.Host.RecruitedBits & ~(1 << (vm.U8(1) & 31)) & 0xffff; vm.Advance(2); });
        // fe a1 character gear (80088360): character record +0xa0 = the low byte of the second operand; 6 bytes.
        Register(0x1a1, static vm => { vm.Host.AssignGear(vm.ImmediateOrVariable(2), vm.ImmediateOrVariable(4)); vm.Advance(6); });
        // fe a2 (8008825c): waits (PC kept) while the music step 8004f308 is -1, else 2 bytes; the frame ends either way.
        Register(0x1a2, static vm => { vm.Yielded = true; if (vm.Host.Sound.PendingMusic != -1) vm.Advance(2); });
    }

    /// <summary>Overlay table 800aea2c: the party-slot masks 7b selects with its flags (7, 1, 2, 4).</summary>
    private const int PartySlotMasks = unchecked((int)0x800aea2c);

    /// <summary>80095124 and its bank siblings: the first slot of the item's bank (item &gt;&gt; 8, 0..4) holding its id with a
    /// count, or -1.</summary>
    private int ItemSlotOf(int item)
    {
        int category = item >> 8, id = item & 0xff;
        if ((uint)category >= 5) return -1;
        for (int index = 0, slots = Host.ItemSlots(category); index < slots; index++)
        {
            var (held, count) = Host.ItemSlot(category, index);
            if (held == id && count != 0) return index;
        }
        return -1;
    }

    /// <summary>
    /// 8009635c(item): category = item &gt;&gt; 8 (0..4, else nothing happens). The first slot holding the id with a count
    /// (80094e8c and its bank siblings) gets one more while below 99; with none, the first slot whose count or id is 0
    /// (80094cfc ..) takes the id with count 1; a full bank takes nothing.
    /// </summary>
    private void GiveItem(int item)
    {
        int category = item >> 8, id = item & 0xff;
        if ((uint)category >= 5) return;
        int slots = Host.ItemSlots(category), found = ItemSlotOf(item);
        if (found >= 0)
        {
            int count = Host.ItemSlot(category, found).Count;
            if (count < 99) Host.SetItemSlot(category, found, id, count + 1);
            return;
        }
        for (int index = 0; index < slots; index++)
        {
            var (held, count) = Host.ItemSlot(category, index);
            if (count != 0 && held != 0) continue;
            Host.SetItemSlot(category, index, id, 1);
            return;
        }
    }
}
