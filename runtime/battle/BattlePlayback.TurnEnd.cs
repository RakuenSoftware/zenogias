// SPDX-License-Identifier: AGPL-3.0-only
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
/// <item>Per on-foot sprite: its facing by the side byte (800baeb8, unless lying dead), the defeated fall (800c0314), its
/// class pose (1 = its stance +b0; 15h only when its slot is in 800c3608, the defeated mask the actions' records OR in,
/// 800b94ac, and the actor's driver start clears, 800b8a74) unless hidden or already in it, and its status drawings
/// (8009a1ac: 800bfda8 / 800bfd88, kinds 9..b).</item>
/// </list>
/// 800c0564's settle test: a sprite is busy unless its class is 8, its pose is one of 0 1 5 7 e f 14 15 16 18 (table
/// 80070bb0), it is hidden, or its pose is its class pose or its stance. A mounted sprite (a Gear body, +8) is the Gear
/// interpreter's.
/// </summary>
public sealed partial class BattlePlayback
{
    /// <summary>800c3608: the defeated mask (pose 15h at the turn's end).</summary>
    public int DefeatedPoses;
    /// <summary>800d2e54: the slots whose bit the stand-up clears.</summary>
    public int Mask800d2e54;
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
        return (ushort)c.Hp < ((ushort)c.CombatMaxHp >> 3) ? 5 : 0;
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
        if (_turnEndReceipt != turnEnd.Requested) { _turnEndReceipt = turnEnd.Requested; _turnEndStep = turnEnd.ResultSlot >= 0 ? -2 : 0; if (_turnEndStep == -2) ShowResults(turnEnd.ResultSlot); }
        if (_turnEndStep < 0) { if (!ResultsShown(turnEnd.ResultSlot)) return true; turnEnd.ResultSlot = -1; _turnEndStep = 0; }
        if (_turnEndStep == 0) { StandUp(); _turnEndStep = 1; }
        if (_turnEndStep == 1) { if (!Settled()) return true; WalkHome(); _turnEndStep = 2; }
        if (_turnEndStep == 2)
        {
            if (!Settled()) return true;
            for (int slot = 0; slot < BattleState.SlotCount; slot++) if (Bodies[slot] is { } body) body.SpeedWord &= ~0x40u;   // 800c0070
            _turnEndSlot = 0; _turnEndStep = 3;
        }
        while (_turnEndStep is 3 or 4)
        {
            if (_turnEndSlot >= BattleState.SlotCount) { _turnEndStep = 5; break; }
            if (OnFoot(_turnEndSlot) is not { } task) { _turnEndSlot++; continue; }
            if (_turnEndStep == 3)
            {
                if ((sbyte)task.U8(0xaf) != 0x15) Face(_turnEndSlot);   // 800c0100
                Falls(); _turnEndStep = 4;   // 800c0108
            }
            if (Falling()) return true;
            Pose(_turnEndSlot, task); StatusDrawings(_turnEndSlot, task);
            _turnEndSlot++; _turnEndStep = 3;
        }
        turnEnd.Completed = turnEnd.Requested; TurnEnds++;
        return false;
    }
    private int _turnEndSlot;

    /// <summary>The pose the sprite had when the turn-end popup started (800be5a8, +af), restored at its end.</summary>
    private int _resultPose;

    /// <summary>800be538(slot, hp, ep, fuel), called by 80085b58 (80072220) before the end poses whenever 8009ada0 returned
    /// results: nothing at all when the slot has no drawing record (800ccb3c[slot] = 0, <see cref="Bodies"/>). Otherwise the
    /// record plays animation 0ah (800245d8: a Gear's body record has no set, +48 = 0, so the call only ends its program,
    /// +64 = 0, and +af keeps its value) and the three numbers start on it in one frame (800bd3ac with 800c3610 = 1: HP kind
    /// 0, EP kind 1, fuel kind 0ah, each only when nonzero); each one first ends the record's previous number
    /// (800bd3fc..800bd418: +0ch = 800bd7a0 unlinks and frees it), so the last is the one shown.</summary>
    private void ShowResults(int slot)
    {
        _turnEndStep = -1;
        var turnEnd = _encounter.State.TurnEnd;
        if (Bodies[slot] is not { } record) { turnEnd.ResultSlot = -1; _turnEndStep = 0; return; }
        _resultPose = (sbyte)record.U8(0xaf); Vm.StartAnimation(record, 0xa);
        // 800be598: 800c3780 = 1 while the popup runs (no total object, no total rebuild).
        var displays = _encounter.State.Displays; displays.Suppressed = true;
        var place = HitBody(slot)!.Value;
        foreach (var (kind, amount) in ResultNumbers(turnEnd.ResultHp, turnEnd.ResultEp, turnEnd.ResultFuel))
            if (!displays.Begin(slot, kind, amount & 0xffff, place))
                throw new BattleEffectException($"800bd3ac: slot {slot}'s turn-end number (kind {kind}) did not start.");
    }

    /// <summary>800be5c0..800be5fc: the numbers 800be538 starts on a drawing record, in order: HP (kind 0), EP (1), fuel (0ah),
    /// each only when nonzero.</summary>
    public static System.Collections.Generic.IEnumerable<(int Kind, int Amount)> ResultNumbers(int hp, int ep, int fuel)
    {
        if (hp != 0) yield return (0, hp);
        if (ep != 0) yield return (1, ep);
        if (fuel != 0) yield return (10, fuel);
    }

    /// <summary>800be604..800be654: battle frames run until the hit numbers are gone (800bf6f8), then while the record is still
    /// in animation 0ah (+af); then it takes back the value +af had (800245d8(record, saved +af)).</summary>
    private bool ResultsShown(int slot)
    {
        if (++_settleFrames > 0x800) throw new BattleEffectException($"800be604: the turn-end popup of slot {slot} does not end after {_settleFrames} frames.");
        if ((_encounter.State.Displays.ActiveMask & (1 << slot)) != 0) return false;
        if (Bodies[slot] is not { } record) { _settleFrames = 0; EndResults(); return true; }
        if ((sbyte)record.U8(0xaf) == 0xa) return false;
        _settleFrames = 0;
        Vm.StartAnimation(record, _resultPose);
        EndResults();
        return true;
    }

    /// <summary>800be65c: the total object ends (800be0dc), 800c3780 = 0.</summary>
    private void EndResults() { var displays = _encounter.State.Displays; displays.EndTotal(); displays.Suppressed = false; }

    /// <summary>800baeb8(slot): unless lying dead (15h), the sprite faces by its side byte (+0a): heading and view 800h when set,
    /// else 0 (800223b0, 80021fe0).</summary>
    private void Face(int slot)
    {
        var task = Sprites[slot]; if (task == null || (sbyte)task.U8(0xaf) == 0x15) return;
        int heading = _encounter.State[slot].Side ? 0x800 : 0;
        Vm.Direction(task, heading); Vm.SetHeading(task, heading);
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

    /// <summary>800c0110..800c01b0: the sprite takes its class pose (1 = its stance +b0; 15h only when its slot is in
    /// 800c3608) unless its class is 8, it is hidden, or it is already in it.</summary>
    private void Pose(int slot, BattleEffectTask task)
    {
        int cls = StatusClass(_encounter.State[slot]); if (cls == 8) return;
        int pose = ClassPose[cls];
        if (pose == 0x15 && (DefeatedPoses >> slot & 1) == 0) return;
        if (pose == 1) pose = (sbyte)task.U8(0xb0);
        if (!_encounter.State[slot].Hidden && (sbyte)task.U8(0xaf) != pose) Vm.StartAnimation(task, pose);
    }

    /// <summary>The status bits a sprite's drawings show (the sprite object +7c, +0c), per slot.</summary>
    private readonly int[] _statusShown = new int[BattleState.SlotCount];

    /// <summary>8009a1ac(slot): the status bits drawn over a sprite: 0 when +7c bit 15 is set; else 8000h for +80 bit 12, 4000h
    /// for +80 bit 13, 2000h for +7c bit 11, and (+8c | +8e) bits 8..15 shifted down by 3.</summary>
    public static int StatusBits(BattleParticipant p)
    {
        var c = p.Character;
        if ((c.Status7c & 0x8000) != 0) return 0;
        int bits = 0;
        if ((c.Status80 & 0x1000) != 0) bits |= 0x8000;
        if ((c.Status80 & 0x2000) != 0) bits |= 0x4000;
        if ((c.Status7c & 0x800) != 0) bits |= 0x2000;
        int timed = (c.Status8c | c.Status8e) & 0xffff;
        if ((timed & 0xf00) != 0) bits |= (timed & 0xf00) >> 3;
        if ((timed & 0xf000) != 0) bits |= (timed & 0xf000) >> 3;
        return bits & 0xffff;
    }

    /// <summary>800c01b8..800c02c8: the status bits (8009a1ac) replace +7c's +0c; each newly set bit 13 / 14 / 15 starts the
    /// status drawing 9 / a / b (800bfda8), each cleared one ends it (800bfd88); bits 5..12 have none (tables 80070b50,
    /// 80070b80).</summary>
    private void StatusDrawings(int slot, BattleEffectTask task)
    {
        int bits = StatusBits(_encounter.State[slot]), old = _statusShown[slot];
        _statusShown[slot] = bits;
        int set = bits & ~old, cleared = old & ~bits;
        for (int bit = 13; bit < 16; bit++)
        {
            if ((set >> bit & 1) != 0) StartStatusDrawing(task, bit - 4);
            if ((cleared >> bit & 1) != 0 && FindStatusDrawing(task, bit - 4) is { } drawing) Vm.Release(drawing);   // its +6c's +0c
        }
    }

    /// <summary>800bfc80(sprite, kind, 0): the sprite's running status drawing of that kind (a task of the common set 8006be10,
    /// owner +74 = the sprite, +af = kind, +b0 bit 8), or null.</summary>
    private BattleEffectTask? FindStatusDrawing(BattleEffectTask sprite, int kind)
    {
        foreach (var task in Vm.Tasks)
            if (!task.Released && task.Parent == sprite && ReferenceEquals(task.Code, Vm.CommonBank?.Data) && (sbyte)task.U8(0xaf) == kind) return task;
        return null;
    }

    /// <summary>800bfda8(sprite, kind): unless the sprite has no set (+48) or already shows it, a child of the sprite runs
    /// animation <paramref name="kind"/> of the common set (80023b84), with +af = kind, owner +74 = the sprite and +b0 bit 8.</summary>
    private void StartStatusDrawing(BattleEffectTask sprite, int kind)
    {
        if (sprite.Primary == null || FindStatusDrawing(sprite, kind) != null) return;
        var common = Vm.CommonBank ?? throw new BattleEffectException("800bfda8: a status drawing needs the common effect bank (8006be10, directory 44).");
        var child = Vm.Spawn(sprite, common.Data, common.AnimationHeader(kind));
        child.Set8(0xaf, kind); child.Target = sprite; child.Set32(0xb0, (int)(child.U32(0xb0) | 0x100u));
        StatusDrawingsStarted++;
    }
    /// <summary>Status drawings started (800bfda8).</summary>
    public int StatusDrawingsStarted { get; private set; }
}
