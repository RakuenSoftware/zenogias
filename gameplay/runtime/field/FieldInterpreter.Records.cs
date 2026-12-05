// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// Opcodes that read or write campaign records and words (the save record at [8005a39c]) and the executable's game
/// clock: 7c / 7e (EP), fe ad / fe b4 (a party member's HP / EP), fe db (one character restored), fe d0 / fe e1 (record
/// copies), fe d1 (+0x22b6), fe bb / fe d5 / fe d6 / fe b9 (world-map words), 94 / 95 (the clock), fe bf / fe c0 (the
/// Battling program's request and result).
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterRecords()
    {
        // 7c / 7e amount flags (80096f18 / 80097108, the same code): the party slots of mask 800aea2c[flags & 3] whose
        // character (80062590) is not 0xff gain amount EP (80096920: +0x50 += amount as a u16, then at most +0x52, compared
        // unsigned); amount s16 at +1 (8009cf78, flags +3 bit 0x80) or the variable; 4 bytes.
        Register(0x7c, static vm => vm.GainEp());
        Register(0x7e, static vm => vm.GainEp());
        // fe ad var slot (80096b58) / fe b4 var slot (80096c40): with a character in party slot "slot" (80062590, byte +3)
        // the variable at +1 (800acdb8, 800a3074) takes its HP (+0x4c) / EP (+0x50); an empty slot (0xff) writes nothing; 5 bytes.
        Register(0x1ad, static vm => { int character = vm.Host.PartyCharacter(vm.U8(4)); if (character != 0xff) vm.Set(vm.U16(2), vm.Host.CharacterHp(character)); vm.Advance(5); });
        Register(0x1b4, static vm => { int character = vm.Host.PartyCharacter(vm.U8(4)); if (character != 0xff) vm.Set(vm.U16(2), vm.Host.CharacterEp(character)); vm.Advance(5); });
        // fe db character (80097200): the character's (800acdec +1) HP = max (+0x4c = +0x4e) and EP = max (+0x50 = +0x52); 4 bytes.
        Register(0x1db, static vm => { vm.Host.RestoreCharacter(vm.RecordOperand(vm.ImmediateOrVariable(2), 11, "fe db")); vm.Advance(4); });
        // fe d0 source destination (8008764c): character record destination = character record source (0xa4 bytes at +0x26c
        // and the 0x20-byte record at +0x16c0; both 800acdec); destination 9 / 10 sets +0x22b6 bit 0x2000 / 0x1000; 6 bytes.
        Register(0x1d0, static vm =>
        {
            int source = vm.RecordOperand(vm.ImmediateOrVariable(2), 11, "fe d0"), destination = vm.RecordOperand(vm.ImmediateOrVariable(4), 11, "fe d0");
            vm.Host.OverwriteCharacter(source, destination);
            vm.Advance(6);
        });
        // fe e1 source destination (80087580): Gear record destination (+0x978 + 0xa4 * id, 800acdec +3) = Gear record source
        // (800acdec +1), 0xa4 bytes; 6 bytes.
        Register(0x1e1, static vm =>
        {
            int source = vm.RecordOperand(vm.ImmediateOrVariable(2), 20, "fe e1"), destination = vm.RecordOperand(vm.ImmediateOrVariable(4), 20, "fe e1");
            vm.Host.OverwriteGear(source, destination);
            vm.Advance(6);
        });
        // fe d1 (8008754c): campaign +0x22b6 |= 0x4000; 2 bytes.
        Register(0x1d1, static vm => { vm.Host.AdvancedDeathblows = true; vm.Advance(2); });
        // fe bb var (80087d30): the variable at +1 (800acdb8) takes campaign +0x1834 (u16), the world map's travel flags; 4 bytes.
        Register(0x1bb, static vm => { vm.Set(vm.U16(2), vm.Host.TravelFlags); vm.Advance(4); });
        // fe d5 x z (80087960): the variables at +1 / +3 take campaign +0x1844 / +0x1846 (the Thames); 6 bytes.
        Register(0x1d5, static vm => { vm.Set(vm.U16(2), vm.Host.ThamesX); vm.Set(vm.U16(4), vm.Host.ThamesZ); vm.Advance(6); });
        // fe d6 x z (800879d0): the variables at +1 / +3 take campaign +0x184e / +0x1852 (the second drifting object); 6 bytes.
        Register(0x1d6, static vm => { vm.Set(vm.U16(2), vm.Host.DriftX); vm.Set(vm.U16(4), vm.Host.DriftZ); vm.Advance(6); });
        // fe b9 x y z heading (80087b5c): the variables at +1, +3, +5, +7 take campaign +0x182c..+0x1832 (the saved
        // Yggdrasil); 10 bytes.
        Register(0x1b9, static vm => { for (int word = 0; word < 4; word++) vm.Set(vm.U16(2 + 2 * word), vm.Host.SavedYggdrasil(word)); vm.Advance(10); });
        // 94 minutes seconds (800945d4): the clock's frame counter 8004f318 = 0, its mode 8004f328 = 0xff (stopped); variable
        // 0xa (800a3074) = (minutes << 8 & 0xff00) | (seconds & 0xff), both 800acdec; 5 bytes.
        Register(0x94, static vm =>
        {
            vm.Host.ClockTicks = 0; vm.Host.ClockMode = 0xff;
            int minutes = vm.ImmediateOrVariable(1), seconds = vm.ImmediateOrVariable(3);
            vm.Set(0xa, minutes << 8 & 0xff00 | seconds & 0xff);
            vm.Advance(5);
        });
        // 95 mode (80094650): the clock's mode 8004f328 = byte +1; 2 bytes.
        Register(0x95, static vm => { vm.Host.ClockMode = vm.U8(1); vm.Advance(2); });
        // fe bf launch rule player opponent rounds level (80087848): waits (yield, PC kept) while 800adbdc or 800adbe4 is
        // clear, 800adb2c is set or 8004f308 is -1 (800adb90 is not tested); otherwise 80050618 = 0 (800379b4(0)), the six
        // operands (800acdec +1..+0xb) go to 8005061c..80050621 as bytes, 800adb88 = 1 (fe 7f waits on it) and 800adbe8 = 0
        // (the main loop leaves for the Battling program); 14 bytes.
        Register(0x1bf, static vm =>
        {
            var control = vm.Host.Control;
            if (control.Running == 0 || control.Ready == 0 || vm.Host.MusicStreaming || vm.Host.Sound.PendingMusic == -1) { vm.Yielded = true; return; }
            vm.Host.RequestBattling(vm.ImmediateOrVariable(2), vm.ImmediateOrVariable(4), vm.ImmediateOrVariable(6), vm.ImmediateOrVariable(8), vm.ImmediateOrVariable(10), vm.ImmediateOrVariable(12));
            control.BattleRequested = true;
            control.BattlingExit = 0;
            vm.Advance(14);
        });
        // fe c0 var (80087800): the variable at +1 (800acdb8) takes the Battling result byte 80050622; 4 bytes.
        Register(0x1c0, static vm => { vm.Set(vm.U16(2), vm.Host.BattlingResult & 0xff); vm.Advance(4); });
    }

    /// <summary>7c / 7e: the party slots of mask 800aea2c[flags &amp; 3] gain EP (80096920).</summary>
    private void GainEp()
    {
        int amount = Operand(1, U8(3), 0x80);
        int mask = (short)Host.OverlayHalf(PartySlotMasks + 2 * (U8(3) & 3));
        for (int slot = 0; slot < 3; slot++, mask >>= 1)
        {
            int character = Host.PartyCharacter(slot);
            if (character == 0xff || (mask & 1) == 0) continue;
            int ep = (Host.CharacterEp(character) + amount) & 0xffff, max = Host.CharacterMaxEp(character) & 0xffff;
            Host.SetCharacterEp(character, max < ep ? max : ep);
        }
        Advance(4);
    }

    /// <summary>A record number an opcode indexes the campaign's records with. Retail has no bound (a number past the
    /// records reads and writes the bytes beyond them); the runtime refuses it.</summary>
    private int RecordOperand(int value, int count, string opcode)
    {
        if ((uint)value >= (uint)count) throw Error($"{opcode}: record {value} lies outside the campaign's {count} records (retail would address the bytes past them)");
        return value;
    }
}
