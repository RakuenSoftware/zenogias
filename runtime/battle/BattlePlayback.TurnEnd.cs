using System;
using Xeno.Combat;

namespace Xeno.Battle;

/// <summary>
/// The turn routine's end poses, 800bfe48 (called at 80072238 after the turn's status 80071a38), on the sprite table
/// (800c3eb0 + slot * 1ch, sprites 800ccb3c): each on-foot sprite's status class (8009a0dc) names the pose it ends the turn
/// in (800c37d4: 0 stance, 1 15h dead, 2 0, 3 7, 4 stance, 5 14h low HP, 6 stance, 7 stance, 8 untouched).
/// <list type="number">
/// <item>A sprite lying in pose 5, 7, eh, fh or 15h (table 80070b08) that is not its class pose stands up (animation 10h)
/// and its slot's bit in 800d2e54 clears; the battle frames run until the sprites settle (800c0564).</item>
/// <item>A sprite not dead-posed (15h) standing 9 units or more off its home (x or z) walks home: +ac bit 6, destination
/// = home (y 0), animation 3; the frames run until they settle (800c0564).</item>
/// <item>+ac bit 6 clears on every sprite.</item>
/// <item>Each sprite takes its class pose (1 = its stance +b0; 15h only when its slot is in 800c3608, the defeated mask the
/// actions' records OR in, 800b94ac, and the actor's driver start clears, 800b8a74) unless hidden or already in it.</item>
/// </list>
/// 800c0564's settle test: a sprite is busy unless its class is 8, its pose is one of 0 1 5 7 e f 14 15 16 18 (table
/// 80070bb0), it is hidden, or its pose is its class pose or its stance. Not ported (counted): the facing reset 800baeb8
/// (its side byte +a comes from 80085310 in the turn routine), 800c0314 and the status drawings of 8009a1ac (800bfda8 /
/// 800bfd88, kinds 9..b); a mounted sprite (a Gear body, +8) is the Gear interpreter's.
/// </summary>
public sealed partial class BattlePlayback
{
    /// <summary>Whether the battle loop waits for the end poses (TurnEnd.Presented). Off until the party sprites' battle stance
    /// (+b0, which the views set to animation 0 from the converter's opening) is traced: with it, 800c0564's settle test never
    /// passes in the story battles (a party sprite holds animation 4, neither its class pose nor its stance; story-1.txt).
    /// XENO_TURN_END_POSES=1 turns it on.</summary>
    public static bool DrawsTurnEnd = Environment.GetEnvironmentVariable("XENO_TURN_END_POSES") == "1";
    /// <summary>800c3608: the defeated mask (pose 15h at the turn's end).</summary>
    public int DefeatedPoses;
    /// <summary>800d2e54: the slots whose bit the stand-up clears.</summary>
    public int Mask800d2e54;
    /// <summary>The turn-end steps not ported, counted (facing resets, 800c0314 calls, status-drawing changes).</summary>
    public int TurnEndFacingsSkipped, TurnEndStatusDrawingsSkipped;
    /// <summary>Turn ends drawn.</summary>
    public int TurnEnds { get; private set; }
    private static readonly int[] ClassPose = [1, 0x15, 0, 7, 1, 0x14, 1, 1, 0x16];
    private long _turnEndReceipt;
    private int _turnEndStep;

    /// <summary>8009a0dc(slot): the status class of the slot's battle record (status +7c, +80, +84 | +86, HP +4c, max +4e).</summary>
    public static int StatusClass(BattleParticipant p)
    {
        var c = p.Character; int s7c = c.Status7c, s80 = c.Status80;
        if ((s7c & 0x4000) != 0) return 8;
        if ((s7c & 0x8000) != 0) return 1;
        if ((s7c & 0x2000) != 0) return 2;
        if ((s80 & 0x1000) != 0) return 3;
        if ((s80 & 0x2000) != 0) return 4;
        if ((s7c & 0x800) != 0) return 5;
        if ((s7c & 0x1000) != 0) return 6;
        if ((s7c & 2) != 0) return 3;
        if (((c.Status84 | c.Status86) & 0x8000) != 0) return 7;
        return (ushort)c.Hp < ((ushort)c.MaxHp >> 3) ? 5 : 0;
    }

    /// <summary>The on-foot sprite of a slot the routine visits (sprite table entry set, record +8 clear), or null.</summary>
    private BattleEffectTask? OnFoot(int slot)
    {
        var p = _encounter.State[slot];
        return p.Filled && !p.Mounted ? Sprites[slot] : null;
    }

    private static bool LyingPose(int pose) => pose is 5 or 7 or 0xe or 0xf or 0x15;
    private static bool SettledPose(int pose) => pose is 0 or 1 or 5 or 7 or 0xe or 0xf or 0x14 or 0x15 or 0x16 or 0x18;

    /// <summary>800c0564: no on-foot sprite is still on its way to its pose.</summary>
    private bool Settled()
    {
        if (++_settleFrames > 0x800) throw new BattleEffectException($"800c0564: the turn's end poses do not settle after {_settleFrames} frames: {Busy()}.");
        var state = _encounter.State;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            if (OnFoot(slot) is not { } task) continue;
            int cls = StatusClass(state[slot]); if (cls == 8) continue;
            int pose = (sbyte)task.U8(0xaf);
            if ((uint)pose < 0x19 && SettledPose(pose)) continue;
            if (state[slot].Hidden) continue;
            if (pose == ClassPose[cls] || pose == (sbyte)task.U8(0xb0)) continue;
            return false;
        }
        _settleFrames = 0;
        return true;
    }
    private int _settleFrames;

    private string Busy()
    {
        var state = _encounter.State; var text = new System.Text.StringBuilder();
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
            if (OnFoot(slot) is { } task) text.Append($" slot {slot} pose {(sbyte)task.U8(0xaf):x} stance {(sbyte)task.U8(0xb0):x} class {StatusClass(state[slot])} cursor 0x{task.Cursor:x} at ({task.S16(2)},{task.S16(0xa)}) home {Home(slot)};");
        return text.ToString();
    }

    /// <summary>Starts the turn's end poses when the battle loop asks for them (the receipt), then steps them one battle frame at
    /// a time; true while they run.</summary>
    private bool AdvanceTurnEnd()
    {
        var turnEnd = _encounter.State.TurnEnd;
        if (turnEnd.Requested == turnEnd.Completed) return false;
        if (_turnEndReceipt != turnEnd.Requested) { _turnEndReceipt = turnEnd.Requested; _turnEndStep = 0; StandUp(); _turnEndStep = 1; }
        if (_turnEndStep == 1) { if (!Settled()) return true; WalkHome(); _turnEndStep = 2; }
        if (_turnEndStep == 2) { if (!Settled()) return true; FinishTurnEnd(); _turnEndStep = 3; }
        turnEnd.Completed = turnEnd.Requested; TurnEnds++;
        return false;
    }

    private void StandUp()
    {
        var state = _encounter.State;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            if (OnFoot(slot) is not { } task) continue;
            int cls = StatusClass(state[slot]); if (cls == 8) continue;
            int pose = (sbyte)task.U8(0xaf);
            if (!LyingPose(pose) || pose == ClassPose[cls]) continue;
            Vm.StartAnimation(task, 0x10);
            Mask800d2e54 &= ~(1 << slot);
        }
    }

    private void WalkHome()
    {
        var state = _encounter.State;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            if (OnFoot(slot) is not { } task) continue;
            if (StatusClass(state[slot]) == 8 || (sbyte)task.U8(0xaf) == 0x15) continue;
            var (hx, hz) = Home(slot);
            if (Math.Abs(task.S16(2) - (short)hx) < 9 && Math.Abs(task.S16(0xa) - (short)hz) < 9) continue;
            task.SpeedWord |= 0x40;
            task.Set16(0xa0, hx); task.Set16(0xa2, 0); task.Set16(0xa4, hz);
            Vm.StartAnimation(task, 3);
        }
    }

    private void FinishTurnEnd()
    {
        var state = _encounter.State;
        for (int slot = 0; slot < BattleState.SlotCount; slot++) if (Bodies[slot] is { } body) body.SpeedWord &= ~0x40u;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            if (OnFoot(slot) is not { } task) continue;
            if ((sbyte)task.U8(0xaf) != 0x15) TurnEndFacingsSkipped++;   // 800baeb8
            int cls = StatusClass(state[slot]);
            if (cls != 8)
            {
                int pose = ClassPose[cls];
                bool skip = pose == 0x15 && (DefeatedPoses >> slot & 1) == 0;
                if (pose == 1) pose = (sbyte)task.U8(0xb0);
                if (!skip && !state[slot].Hidden && (sbyte)task.U8(0xaf) != pose) Vm.StartAnimation(task, pose);
            }
        }
    }
}
