// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// Field lifecycle and control words the scene/control opcodes read and write, in retail units:
/// 800b2176 the player-control hold (fe 54 sets -1, fe 53 clears it; the pad controller reads it), and the field
/// lifecycle words 800adbdc (field running) and 800adbe4 that the field main loop sets to -1 when a field starts
/// (80077fc8..80077fe4) and the field-change opcodes and the exit clear (56 800930b8, fe 84 800934d4, 71 80093630,
/// 80079514). The menu and compass switches 800b21d0 / 800b21d1 are <c>XenoFieldState</c>'s and are reached through
/// the host.
/// </summary>
public sealed class FieldControl
{
    /// <summary>800b2176 (s16): nonzero holds the player's control.</summary>
    public int PlayerHold;
    /// <summary>800adbdc: the field runs (cleared when it changes or exits).</summary>
    public int Running = -1;
    /// <summary>800adbe0: cleared, with 800adbdc, by the battle launches 71 (80093638) and fe 84 (800934dc).</summary>
    public int Prepared = -1;
    /// <summary>800adbe4: cleared by 56 (800930b8) while it hands over to the next field.</summary>
    public int Ready = -1;
    /// <summary>800adbec: -1 while the field stays; 98 / 12 clear it to leave for <see cref="Field"/>.</summary>
    public int Exit = -1;
    /// <summary>8004f34c: the field number (with its 0x4000 / 0x8000 graphics flags); 98 writes the destination.</summary>
    public int Field;
    /// <summary>800b0048 / 800afd14: the leaving style 12 selects (800a5c40 serves modes 0..6) and its frames; mode 2
    /// over 0x20 frames at field start (80070868 / 80070874) and again after each change (800a63bc).</summary>
    public int TransitionMode = 2, TransitionTicks = 0x20;
    /// <summary>800adb88: a battle was requested (71 / fe 84 store 1, the only value written besides 0); cleared only by field init (800707e8). fe 7f waits
    /// while it is set.</summary>
    public bool BattleRequested;
    /// <summary>800adc18: 4 at field init (8007088c), lowered once a frame to 0 by the music step 80078b5c (80078b9c..80078bb4);
    /// while it is not 0, fe 02 takes every actor as on screen.</summary>
    public int StartFrames = 4;
    /// <summary>800c3a5c / 800c3a60: the margins (x, y) beyond the 320 x 224 screen within which 800aaa74 (called by the actor
    /// draw pass 800750cc) still counts a model's projected corners as on screen; fe 8e writes them, field init 800706a8 /
    /// 800706b0 clears them. (800aaa74 is not ported yet: no reader on the disc path.)</summary>
    public int ScreenMarginX, ScreenMarginY;
    /// <summary>800b21d4 (s16): the ordering-table boundary of the draw (0x720 at field entry, 80070984; fe 6a writes it).
    /// 80075864..800758b4 link the slots below it into the drawn list; the slots past it are linked into the second list
    /// (+0x40d0) only while 800adb4c is set (a field with an object of flag 0x8000, 8007469c), otherwise they are not
    /// drawn.</summary>
    public int DrawBoundary = 0x720;
    /// <summary>800b21ae / 800b21b0 / 800b21b2 (s16): the per-frame steps fe 1d writes (0 at field entry, 80070740..80070750).
    /// The draw (800749e4..80074a44) adds them to the words 800b21bc (+= 800b21ae), 800b21c0 (+= 800b21b2) and 800b21c4
    /// (+= 800b21b0) every frame (0 at field entry, 800706b8..800706c8).</summary>
    public readonly short[] TurnSteps = new short[3];
    public readonly int[] Turns = new int[3];
    /// <summary>800b21d2: fe 70 stores its operand - 0x80, fe 1d sets bit 0x80 (0 at field entry, 80070798).</summary>
    public byte TurnFlags;
    /// <summary>800749e4..80074a44: the draw's step of <see cref="Turns"/>.</summary>
    public void TurnFrame() { Turns[0] += TurnSteps[0]; Turns[1] += TurnSteps[2]; Turns[2] += TurnSteps[1]; }
    /// <summary>800b233c (s16): fe 8d writes it (0 at field entry, 80070840); nothing in the field overlay reads it.</summary>
    public short Word233C;
    /// <summary>The view distance (scene units of 64 field units) up to which <see cref="DrawBoundary"/>'s slots reach: the
    /// ordering-table slot is the view depth / 16, so slot N ends at (N + 1) / 4; the whole table (4095) has no limit.</summary>
    public static float? DrawDistance(int boundary) => boundary == 4095 ? null : (boundary + 1) / 4f;

    /// <summary>800adb34: 1 while the particle pass (800a9688, from the draw 80075614) does nothing: no group ages, emits,
    /// moves or is drawn. The field mode's start sets it (80078d64 -> 800a915c) and clears it after the main loop's start
    /// frames (8007923c -> 800a91f0); a field change sets it before the load (800a5c84) and clears it after the new
    /// field's first frames (800a63b4), except in style 6, which leaves it set.</summary>
    public bool ParticlesSuspended;
    /// <summary>The frames left until 800a91f0 clears <see cref="ParticlesSuspended"/> (-1: none pending).</summary>
    public int ParticleResumeFrames = -1;

    /// <summary>
    /// The frames the field main loop's start runs before it resumes the particles (80079120..80079220): 8 when the result
    /// byte 800594d0 is 1 (80079120: 800791f4), none when the battle's return byte 8005942c is 1 (80079134: 800791e4 fades
    /// in and goes on), else 0x20 (80079150..800791dc, with the fade in).
    /// </summary>
    public static int MainLoopStartFrames(int resultByte, int returnByte) => resultByte == 1 ? 8 : returnByte == 1 ? 0 : 0x20;

    /// <summary>One field frame of the pending resume: true on the frame after which 800a91f0 runs.</summary>
    public bool CountParticleResume()
    {
        if (ParticleResumeFrames < 0) return false;
        if (ParticleResumeFrames > 0) ParticleResumeFrames--;
        if (ParticleResumeFrames != 0) return false;
        ParticleResumeFrames = -1; ParticlesSuspended = false;
        return true;
    }

    /// <summary>80078b98..80078bb4: the frame's countdown of <see cref="StartFrames"/>.</summary>
    public void CountStartFrame() { if (StartFrames != 0) StartFrames--; }

    /// <summary>
    /// The field main loop's exits after a frame (80078558..800786ec), on a frame whose draw buffer (800adb08) is 1 with
    /// nothing busy (80078bc8 == 0): reason 1 when 56 cleared 800adbe4 (the world map), else 2 when fe bf cleared 800adbe8
    /// (the Battling program: 8004f310 counts, 800a3f4c keeps the field), else 3 when fe 83 cleared 800adbd8 (the next game
    /// mode); 0 stays. Each reason is handed to 8007954c.
    /// </summary>
    public int MainLoopExit(int drawBuffer, bool busy)
    {
        if (drawBuffer != 1 || busy) return 0;
        if (Ready == 0) return 1;
        if (BattlingExit == 0) { BattlingEntries++; return 2; }
        if (ModuleExit == 0) return 3;
        return 0;
    }

    /// <summary>8004f310: the field's departures for the Battling program (80078648..8007865c); cleared by 8007954c reason
    /// 3 (80079690) and when the field mode starts afresh (8007906c).</summary>
    public int BattlingEntries;

    /// <summary>The field main loop starts again over a field kept beneath a battle or the Battling program (8004f30c set,
    /// field init 800707e8 / 80077fc8..80077fec): 800adbe8, 800adbe4, 800adbe0, 800adbdc and 800adbd8 are -1 once more and
    /// 800adb88 is clear, so fe 7f lets the script go on.</summary>
    public void Restart()
    {
        BattlingExit = -1; Ready = -1; Prepared = -1; Running = -1; ModuleExit = -1;
        BattleRequested = false;
    }
    /// <summary>800adbd8: -1 while the field stays (80077fec at field start); fe 83 clears it, and the field main loop then
    /// leaves the field mode (80078684: on a frame whose draw buffer is 1 and nothing is busy, 80078bc8) for
    /// <see cref="NextMode"/> (8007954c reason 3).</summary>
    public int ModuleExit = -1;
    /// <summary>800b0064: the game mode fe 83 names (0 at field start, 800707f4); 8007954c reason 3 hands its low 7 bits to
    /// 8001996c (the executable's mode table 8001808c: 1 the field overlay 80077e88, 3 the world map 80070cfc) and calls
    /// 8001bb50 first when bit 0x80 is set.</summary>
    public int NextMode;
    /// <summary>800b2358: fe e0's byte (0 at field start, 80070910). While it is set the start button does not pause the
    /// field (80078228).</summary>
    public int PauseDisabled;
    /// <summary>800b02c8: the save record is frozen (0 at field start, 80070820): 800a31e8 no longer writes the running
    /// field into the record (800a30fc: resume words, then the variable bank copy). 56 (800931cc) and the load screen's
    /// result (80079ee4 / 80079f3c) set it.</summary>
    public bool RecordFrozen;
    /// <summary>800adbe8: -1 while the field stays (80077fcc at field start); fe bf clears it, and the field main loop then
    /// leaves for the Battling program (800785e8..80078660: 800a3f4c, with nothing busy, 80078bc8).</summary>
    public int BattlingExit = -1;
    /// <summary>800b2350: fe 68 keeps the controlled actor's script entity +0 here on its walk's first frame (while the word
    /// is 0) and clears it on arrival (80092d10..80092ddc); 0 at field start (80070900).</summary>
    public uint WalkKeptFlags;
    /// <summary>800adb05: the field is not drawn (0 at field start, 800708e0). Party organisation's tail sets it
    /// (8007a364) while the field leaves to reload the party: the draw 800752c8 returns at once and 80073d5c skips the actor
    /// pass, so nothing of the old field is drawn again.</summary>
    public bool DrawHeld;
}
