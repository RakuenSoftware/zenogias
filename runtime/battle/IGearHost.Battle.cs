namespace Xeno.Battle;

/// <summary>
/// The battle state the Gear handlers read and change (battle overlay addresses). A field host answers as the field
/// mecha module's copy does (its table maps these opcodes to the no-op continuation 801e5974 or to its own state).
/// </summary>
public partial interface IGearHost
{
    /// <summary>800bf6f8: 80059464 - (800d2d68 != 0); nonzero while the battle's pending message/event state holds the
    /// Gear (02 03 2f 3a wait on it).</summary>
    int Pending();
    /// <summary>02/03 tail 800ab1d8: 80059464 = 0, 800591ac = 0, then 80080c6c(slot): the slot's action playback ends
    /// (the battle host acknowledges the playback receipt of that combatant's action).</summary>
    void EndAction(int slot);
    /// <summary>04 800ab1fc: loads the Gear effect bundle directory file 800c3530[index] + argument (800284b4/80028470 save
    /// and set the read mode, 800288ec size, 80031bdc buffer, 800295d8 read); returns the bundle kept at +0c.</summary>
    object LoadBundle(int index, int argument);
    /// <summary>800286cc: a disc read is still in progress (05 6c wait on it).</summary>
    bool DiscBusy();
    /// <summary>05: +18 set: the loaded bundle was prepared (its sprite bank at +18).</summary>
    bool BundlePrepared(GearController controller);
    /// <summary>05 800ab2c4..800ab41c: prepare the loaded bundle (+0c): part 2 kept at +b4, its seds registered
    /// (8003864c/80038428; +63 = 1 when registered), its wds (8002dde4), its sprite bank to +18 (800445d0, 80031f70),
    /// its texture uploaded at (380h,100h)/(0,1d0h) (80022224).</summary>
    void PrepareBundle(GearController controller);
    /// <summary>06 800b0060: releases the bundle: its seds unregistered when +63 (8003852c), the buffer freed, +0c/+18 = 0.</summary>
    void ReleaseBundle(GearController controller);
    /// <summary>07 800ab45c: 8002a498(0) (the sound driver's stop of the effect channels).</summary>
    void StopEffectSounds();
    /// <summary>0f 800ab58c: the battle camera back to mode 1 unless locked (800bcad0 -> 800bc2f0(1), lock 800c37c8), the
    /// effect emitter slots 800c3bac[9] released (800b00f4 -> 800a23e8, 800b00d0) and 800c3df8 = 0.</summary>
    void ResetEffects();
    /// <summary>800c3e30 (u16): the current action's target mask (bit n = slot n).</summary>
    int Targets { get; }
    /// <summary>800c3d40: the slot of the Gear whose action runs.</summary>
    int ActingGear { get; }
    /// <summary>800d3368[slot]: the slot's Gear controller, null when none.</summary>
    GearController? Gear(int slot);
    /// <summary>800c3eb0 + slot*1ch, +0e/+12/+10 (u16): the combatant's home x, y, z.</summary>
    (int X, int Y, int Z) Home(int slot);
    /// <summary>800885d0(slot): 800d301c[(800c3eb4[slot*1ch] + 18h) * 4] (61 jumps when nonzero).</summary>
    int StationFlag(int slot);
    /// <summary>800c4000 + (800c360c - 1) * 48h + slot: the result kind of the current action record for the slot.</summary>
    int ActionResult(int slot);
    /// <summary>800aa7dc(kind): the kind byte (+2f) of the next action record not f7h (ffh read as feh).</summary>
    int NextActionKind(int kind);
    /// <summary>800d36b8 (byte): 33 jumps while it is set.</summary>
    bool JumpFlag { get; }
    /// <summary>800c48e8 (u16): 3b jumps when the Gear's slot bit is set.</summary>
    int SlotMask { get; }
    /// <summary>800bf6cc: while an action runs (800c3610) its hit display / damage publication (800bd2e4); 3f and
    /// timeline record 6.</summary>
    void HitCue();
    /// <summary>u16 at the arena configuration (800658c8) + offset (5a 59: points +47c/+482 per 12-byte entry).</summary>
    int ArenaWord(int offset);
    /// <summary>Kernel ratan2 8004b32c(a, b).</summary>
    int Atan2(int a, int b);
    /// <summary>800d39e4: the battle message the next 73 shows (71 sets it).</summary>
    int MessageId { get; set; }
    /// <summary>73: 800b8054(id): 800591b4 = id, 800591b1 = 0 (the battle message starts).</summary>
    void ShowMessage(int id);
    /// <summary>800591b1 (byte): the message started by 73 is done (72 waits on it).</summary>
    bool MessageDone { get; }
    /// <summary>74 800bf998: 800d2d4c and 800d36bc count up; at 800d2d4c == 2 800a9ff0(0bh) releases slot 0bh's Gear.</summary>
    void ProgramEnded();
    /// <summary>Sub-timeline records the battle draws (800ae2a4, table 8007075c): type 1 (14h bytes, 800ae34c effect spawn),
    /// 2 (12h, ribbon slot; 6 when disabled), 3/4 (1ch emitter 800a3484; 6 disabled), 5 (8, sound 8003a2e4),
    /// 8 (0ah, target reactions 800aa564/800aa454), 9 (1ch, 800a3640; 6 disabled). The record starts at
    /// <paramref name="offset"/> of <paramref name="data"/>: s16 frame, type byte, then its fields.</summary>
    void TimelineEvent(GearController controller, int type, byte[] data, int offset);
}
