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
        Register(0x8c, static vm => { vm.GiveItem(vm.ImmediateOrVariable(1)); vm.Advance(3); });
        Register(0x79, static vm => { vm.Host.RestoreCharacters(ether: false); vm.Advance(1); });   // 80097264
        Register(0x7a, static vm => { vm.Host.RestoreCharacters(ether: true); vm.Advance(1); });    // 800972ac
        // ba / bb bit (800965a8 / 800965f4): recruited bit (operand byte) set / cleared in the u16 at +0x1d30; 2 bytes.
        Register(0xba, static vm => { vm.Host.RecruitedBits = (vm.Host.RecruitedBits | 1 << (vm.U8(1) & 31)) & 0xffff; vm.Advance(2); });
        Register(0xbb, static vm => { vm.Host.RecruitedBits = vm.Host.RecruitedBits & ~(1 << (vm.U8(1) & 31)) & 0xffff; vm.Advance(2); });
        // fe a1 character gear (80088360): character record +0xa0 = the low byte of the second operand; 6 bytes.
        Register(0x1a1, static vm => { vm.Host.AssignGear(vm.ImmediateOrVariable(2), vm.ImmediateOrVariable(4)); vm.Advance(6); });
        // fe a2 (8008825c): waits (PC kept) while the music step 8004f308 is -1, else 2 bytes; the frame ends either way.
        Register(0x1a2, static vm => { vm.Yielded = true; if (vm.Host.Sound.PendingMusic != -1) vm.Advance(2); });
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
        int slots = Host.ItemSlots(category);
        for (int index = 0; index < slots; index++)
        {
            var (held, count) = Host.ItemSlot(category, index);
            if (held != id || count == 0) continue;
            if (count < 99) Host.SetItemSlot(category, index, held, count + 1);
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
