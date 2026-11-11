using System;
using System.Buffers.Binary;

namespace Xeno.Sound;

/// <summary>
/// Battle and menu sound requests on the one sound service: the routines the field overlay, the executable's battle
/// entry and the battle / menu overlays call. A set sound is named as retail names it: the registered set's identifier
/// (its handle +0x14) in the high half and the sound number in the low byte.
/// </summary>
public sealed partial class XenoSound
{
    private const int BattleEntryDirectory = 0xc, BattleEventDirectory = 0x20;
    /// <summary>800b2290's field-start value (80070a28): the field's battle piece unless a script changes it.</summary>
    public const int DefaultBattleMusic = 0x1d;

    /// <summary>800b2290: the field's battle piece, 0x1d at field start (80070a28; <see cref="EnterField"/>).</summary>
    public int BattleMusic { get; set; } = DefaultBattleMusic;
    /// <summary>800afc78: the field piece requested when the battle started (800783cc), requested again on return.</summary>
    public int FieldMusicBeforeBattle { get; private set; } = 0xff;
    private uint _entrySet, _eventSet;
    private int _entryIdentifier, _eventIdentifier;
    private byte[]? _entryTable;

    /// <summary>The executable's battle entry sound table (8004f388): three sounds per entry mode, 0xff none.</summary>
    private ReadOnlySpan<byte> EntryTable
    {
        get
        {
            if (_entryTable == null)
            {
                byte[] exe = _disc.Executable(); uint load = BinaryPrimitives.ReadUInt32LittleEndian(exe.AsSpan(0x18));
                _entryTable = exe.AsSpan((int)(0x8004f388 - load + 0x800), 3 * 6).ToArray();
            }
            return _entryTable;
        }
    }

    /// <summary>
    /// 800783a0..80078410, a field battle starting: the battle piece (800b2290) is requested unless it already plays
    /// (8004f338); a playing piece is held (8004f348 = 1) for the field's return, released (8001b66c), and the battle
    /// piece requested (8004f324, 8004f308 = -1, 80085b20(music, 1)), then stepped in like a field change.
    /// </summary>
    public void StartBattleMusic(int music)
    {
        FieldMusicBeforeBattle = RequestedMusic;
        if (CurrentMusic == music) return;
        if (CurrentMusic != -1) HoldMusic();
        ReleaseMusic();
        PendingMusic = -1; RequestedMusic = music;
        RequestMusic(music);
        for (int step = 0; step < 8 && PendingMusic == -1; step++) FieldFrame();
        if (PendingMusic == -1) throw new InvalidOperationException($"Battle music {music} did not start.");
    }

    /// <summary>
    /// 800790b0..80079104, the field after a battle: unless its piece (8004f324) still plays, the battle piece is released,
    /// a held piece is marked to resume (8004f348 = 1 when 8004f2fc is set) and the field piece requested (80085b20), so the
    /// step resumes the held piece over 0xf0 ticks (80085e74 -> 80039b68) or starts the piece afresh.
    /// </summary>
    public void EndBattleMusic() => EndBattleMusic(FieldMusicBeforeBattle);
    public void EndBattleMusic(int fieldMusic)
    {
        if (CurrentMusic == fieldMusic) return;
        ReleaseMusic();
        PendingMusic = -1;
        if (_held != 0) _holdNext = true;
        RequestedMusic = fieldMusic;
        RequestMusic(fieldMusic);
        for (int step = 0; step < 8 && PendingMusic == -1; step++) FieldFrame();
        if (PendingMusic == -1) throw new InvalidOperationException($"Field music {fieldMusic} did not return.");
    }

    /// <summary>
    /// 8001bbac (from the battle transition 800b80b4): directory 0xc file 2 is registered as the entry set (80038428) and
    /// the entry mode's sounds from 8004f388 play on the reserved channel (80039db8); mode 4 plays none (8001bcc0).
    /// </summary>
    public void BattleEntry(int mode)
    {
        if (mode is < 0 or > 5) throw new ArgumentOutOfRangeException(nameof(mode), "Battle entry modes 0..5 (8005954c).");
        if (_entrySet == 0)
        {
            byte[] set = File(BattleEntryDirectory, 2);
            _entrySet = Driver.RegisterSoundSet(set); _entryIdentifier = BinaryPrimitives.ReadUInt16LittleEndian(set.AsSpan(0x14));
        }
        if (mode == 4) return;
        for (int i = 0; i < 3; i++)
        {
            int sound = EntryTable[mode * 3 + i];
            if (sound != 0xff) Driver.PlayReservedSound(_entryIdentifier << 16 | sound);
        }
    }

    /// <summary>
    /// The battle event sound set (directory 0x20 file 4, on the resident bank 0; the battle overlay's sound helper
    /// 8008aa40 plays its sound n through 80039db8). The set's loader lies outside the disassembled overlays: its file is
    /// the one the converter documented (audio_assets.py, battle_sound).
    /// </summary>
    public void EnterBattle()
    {
        if (_eventSet != 0) return;
        byte[] set = File(BattleEventDirectory, 4);
        _eventSet = Driver.RegisterSoundSet(set); _eventIdentifier = BinaryPrimitives.ReadUInt16LittleEndian(set.AsSpan(0x14));
    }

    /// <summary>8008aa40: battle event sound <paramref name="sound"/> on the reserved channel (80039db8).</summary>
    public void PlayBattleSound(int sound)
    {
        if (_eventSet == 0) throw new InvalidOperationException("Battle sound before the battle set was registered (EnterBattle).");
        Driver.PlayReservedSound(_eventIdentifier << 16 | sound & 0xff);
    }

    /// <summary>800b4260 / 801cb038: a set sound on a free channel (80039e60), as the battle effect programs and the menu play them.</summary>
    public void PlaySetSound(int identifier, int sound) => Driver.PlaySetSound(identifier << 16 | sound & 0xffff);

    /// <summary>Battle end: the battle's sets are unregistered (8003852c) after every sound stops (80039ff8).</summary>
    public void LeaveBattle()
    {
        Driver.StopAllSounds();
        if (_eventSet != 0) { Driver.UnregisterSoundSet(_eventSet); _eventSet = 0; }
        if (_entrySet != 0) { Driver.UnregisterSoundSet(_entrySet); _entrySet = 0; }
    }
}
