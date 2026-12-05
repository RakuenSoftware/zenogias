// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// 800a31e8, the field frame's record step (80077dac calls it after the pad read 80074700, before the camera and the
/// scripts; 56 calls it before it freezes the record). Everything it writes, in its order, each word in its owner.
/// </summary>
public sealed partial class FieldInterpreter
{
    /// <summary>[8005a39c]+0x1932 / +0x1938: the save record's variables 2 and 8 (<see cref="IFieldHost.RecordVariables"/>).
    /// 800a30fc reads them for the resume words before it copies the bank into the record (800a31a8..800a31d0), so the
    /// resume words lag the bank by one record step; fe 56 writes +0x1932 itself (80093964).</summary>
    public int RecordEntryCopy { get => Host.RecordVariables.Read(2, false); set => Host.RecordVariables.Write(2, value); }
    public int RecordCameraCopy { get => Host.RecordVariables.Read(8, false); set => Host.RecordVariables.Write(8, value); }

    /// <summary>
    /// 800a31e8: nothing while the record is frozen (800b02c8 == 1, 800a3200). Otherwise:
    /// <list type="bullet">
    /// <item>the buttons pressed since the last 33: 800afc6c |= the held word 800afe9c (800a320c..800a322c);</item>
    /// <item>[8005a39c]+0x1d34 + slot = the party characters 80062590 (800a3230..800a3250): the campaign's one roster is
    /// that record, so there is nothing to copy;</item>
    /// <item>800a30fc (<see cref="StoreRecord"/>), which ends with the bank's copy into the record: the words this step
    /// writes after it (the clock 0xa, the Gear places 0x2a..0x3b, 0xc, 0xe, 0x1e..0x22) reach the record at the next
    /// step, so a save made between two steps writes the earlier ones;</item>
    /// <item>the game clock (800a325c..800a336c, <see cref="StepGameClock"/>) into variable 0xa;</item>
    /// <item>8009fee4 for each party slot whose member sits in its Gear (+0x22b1 + slot == 1, 800a327c..800a32ac): the
    /// Gear's place in variables 0x2a + 6 * slot..;</item>
    /// <item>variable 0xc = play-time minutes &lt;&lt; 8 | seconds (80059420 / 80059418), variable 0xe = hours (80059484);</item>
    /// <item>variables 0x1e / 0x20 / 0x22 = the controlled actor's (800b226c) x, z and y (script entity +0x22 / +0x2a /
    /// +0x26).</item>
    /// </list>
    /// </summary>
    public void RecordFrame()
    {
        if (Host.Control.RecordFrozen) return;
        Host.AccumulatedButtons = (Host.AccumulatedButtons | Host.Buttons) & 0xffff;
        StoreRecord();
        int ticks = Host.ClockTicks;
        if (StepGameClock(Host.ClockMode, ref ticks, Get(0xa), out int clock)) Set(0xa, clock);
        Host.ClockTicks = ticks;
        for (int slot = 0; slot < 3; slot++) if (Host.PartySlotInGear(slot)) RecordGearPlace(slot);
        var (hours, minutes, seconds) = Host.PlayClock;
        Set(0xc, (minutes & 0xff) << 8 | seconds & 0xff);
        Set(0xe, hours & 0xff);
        var at = Host.ActorPosition(Host.ControlledActor);
        Set(0x1e, (short)(at.X >> 16));
        Set(0x20, (short)(at.Z >> 16));
        Set(0x22, (short)(at.Y >> 16));
    }

    /// <summary>
    /// 800a30fc: the resume words (+0x231a = the field 8004f34c, +0x2322 = the music 8004f324, +0x2320 = the record's
    /// variable 2, +0x231c = the record's variable 8 &lt;&lt; 9); then variable 0x44 = 8005941c, 0x46 = 800594d0 (the
    /// result byte), 6 = the controlled actor's facing octant (8009744c), 8 = the camera octant (8009a514), 0x24 = the
    /// camera pitch 800af9fc, 0x3c = the field 8004f34c, and 800a30b4's 0x3e / 0x40 / 0x42 = the party characters
    /// 80062590..; last the bank goes into the record (+0x1930, 800a31a8). The main loop's field change calls it by
    /// itself (80078530, before 800a5c40), not gated by the frozen byte.
    /// </summary>
    public void StoreRecord()
    {
        var resume = Host.Menus.Resume;
        resume.Field = Host.Control.Field & 0xffff; resume.Music = Host.Sound.RequestedMusic & 0xffff;
        resume.Entry = RecordEntryCopy & 0xffff; resume.Camera = (RecordCameraCopy << 9) & 0xffff;
        Set(0x44, Host.BattleCounter & 0xffff);
        Set(0x46, Host.ResultByte & 0xff);
        Set(6, FacingOctant());
        Set(8, CameraOctant());
        Set(0x24, (short)Host.Camera.Pitch);
        Set(0x3c, Host.Control.Field & 0xffff);
        for (int slot = 0; slot < 3; slot++) Set(0x3e + 2 * slot, Host.PartyCharacter(slot) & 0xffff);
        Variables.Store(Host.RecordVariables);
    }

    /// <summary>8009744c: the controlled actor's (800b226c) facing octant, (((s16)+0x106 + 0x100) &gt;&gt; 9) + 2 &amp; 7.</summary>
    private int FacingOctant() => ((((short)Host.Actor(Host.ControlledActor).Direction106 + 0x100) >> 9) + 2) & 7;

    /// <summary>
    /// 800a325c..800a336c, one record step of the game clock 94 / 95 set: the frame counter 8004f318 counts; on its 31st
    /// frame it starts over and, unless the mode word 8004f328 has 0x80 (stopped), the minutes (high byte) and seconds (low
    /// byte) of <paramref name="current"/> step: up (the incremented seconds compared with 0x3d, so a minute holds 61
    /// steps; 800a3310 compares the seconds byte with 0xff3b, which never holds) or, with mode bit 4, down (0:00 stays and
    /// is written). Returns whether it wrote the word. (800a326c also clears 8004f2f4, which nothing in the executable,
    /// the field, battle or world-map overlays reads.)
    /// </summary>
    public static bool StepGameClock(int mode, ref int ticks, int current, out int word)
    {
        word = 0;
        if (++ticks < 0x1f) return false;
        ticks = 0;
        if ((mode & 0x80) != 0) return false;
        int seconds = current & 0xff, minutes = current >> 8 & 0xff;
        if ((mode & 4) == 0)
        {
            if (++seconds >= 0x3d) { seconds = 0; minutes++; }
        }
        else if (seconds != 0) seconds--;
        else if (minutes != 0) { seconds = 0x3b; minutes--; }
        word = (minutes << 8 | seconds & 0xff) & 0xffff; return true;
    }
}
