// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battle;

/// <summary>
/// The battle event's scripted ability cast (event op 46, 801e8600): 801e9700(caster, ability) and 801e9760(caster,
/// target). Both routines draw whole battle frames inside themselves (800be790) until their waits end; the event host
/// holds the event interpreter meanwhile (<see cref="EventCastRunning"/>), the battle view running tasks, camera and view.
/// </summary>
public sealed partial class BattlePlayback
{
    private enum EventCastStep { None, Pose, Load, Settle, Play }
    private EventCastStep _eventCastStep;
    private BattleEffectTask? _eventCaster;
    private int _eventCastAbility;
    private bool _eventCastPosed;

    /// <summary>While the cast plays, no action driver has set a record (800c360c keeps the event's 1, set by its sprite
    /// drawings 801e9430 and Gear actions 800aa384): the drawings' hit cues (8b, 800bd2e4) and result reads (f8) take record
    /// 0, which OP46's 80085388 cleared.</summary>
    private bool EventCastRecord => _eventCastStep == EventCastStep.Play;
    /// <summary>True while 801e9700 / 801e9760 run their frame loops.</summary>
    public bool EventCastRunning => _eventCastStep != EventCastStep.None;

    /// <summary>
    /// 801e9700: the caster's body (800c3eb0 + 8c8ch + slot*4) gets +af = 11h when its frame base +34 is nonzero, else 0;
    /// then 800bf600(ability, body): a body without a primary bank (+48 = 0, a Gear body) only loads the ability resource
    /// (800b7c34); otherwise 800c3ce8 = 0, a nonzero +af plays as the pose with the cycle callback 800bf5e8 (800c3ce8 += 1),
    /// the resource loads, and the frames run until the pose cycled, when the callback is cleared (80021bf8(body, 0)).
    /// 801e9760 follows once that returned (<see cref="AdvanceEventCast"/>).
    /// </summary>
    public void StartEventCast(int slot, int ability)
    {
        // 801e8600..801e861c: [800c3eac]+2dah = 0 and 80085388 (record 0's amounts 0, types ffh) before the two routines.
        if (_encounter.State.Queue.Playback.AwaitingPlayback) throw new BattleEffectException("Battle event OP46 clears the pending damage records (80085388) while an action still awaits its drawing.");
        _encounter.State.Records.SetIndex(0); _encounter.State.Records.Clear();
        if (_eventCastStep != EventCastStep.None) throw new BattleEffectException("801e9700: a scripted cast began while another one runs.");
        var body = (uint)slot < (uint)Bodies.Length ? Bodies[slot] : null;
        if (body == null) throw new BattleEffectException($"801e9700: participant {slot} has no body (800c3eb0 + 8c8ch).");
        _eventCaster = body; _eventCastAbility = ability; _eventCastPosed = false;
        int pose = body.U16(0x34) != 0 ? 0x11 : 0;                                   // 801e972c..801e9744
        body.Set8(0xaf, pose);
        if (body.Primary == null) { _eventCastStep = EventCastStep.Load; LoadAbility(ability, () => _eventCastStep = EventCastStep.Settle); return; }
        if (pose != 0)
        {
            body.Cycle = ended => { if (ReferenceEquals(ended, body)) _eventCastPosed = true; };   // 800bf650 -> 80021bf8(body, 800bf5e8)
            Vm.StartAnimation(body, pose);                                                   // 800bf660 -> 800245d8(body, +af)
        }
        _eventCastStep = EventCastStep.Load;
        LoadAbility(ability, () => _eventCastStep = pose != 0 ? EventCastStep.Pose : EventCastStep.Settle);   // 800bf668 -> 800b7c34
    }

    /// <summary>
    /// After each battle frame of a scripted cast. 800bf680..800bf6a8: the pose wait, then 80021bf8(body, 0). 801e9760:
    /// 800d3634 = ffffh and 800beeb4(ffffh, 800d363c, body) lists every body (each body's +74 = the caster; an empty list
    /// holds the caster), the caster's +74 = the first listed; frames run until 800bf720 equals 80059464 (no counted task
    /// pending); then 80059464 = 0 and 800591ac = 1, the cast 800b7e94 on the actor register 800c3e1c, which, when the actor
    /// plays the ability itself, takes the cycle callback 800b9b30, otherwise a body with a frame base plays 12h
    /// (800245d8); the camera frames ffffh (800bc404); frames run until nothing counted is pending, and both words clear.
    /// </summary>
    private void AdvanceEventCast()
    {
        var body = _eventCaster;
        switch (_eventCastStep)
        {
            case EventCastStep.Pose:
                if (!_eventCastPosed) return;
                body!.Cycle = null;                                                          // 800bf6a8
                _eventCastStep = EventCastStep.Settle; goto case EventCastStep.Settle;
            case EventCastStep.Settle:
                Vm.TargetMask = 0xffff; Vm.Targets.Clear();                                  // 801e97a0
                for (int slot = 0; slot < Bodies.Length; slot++)
                    if (Bodies[slot] is { } listed) { listed.Target = body; Vm.Targets.Add(listed); }   // 800beeb4
                if (Vm.Targets.Count == 0) Vm.Targets.Add(body!);                             // 801e97b8..801e97c0
                body!.Target = Vm.Targets[0];                                                // 801e97cc
                if (Vm.PendingTasks != 0) return;                                            // 801e97d0..801e97f0
                Vm.OpenTaskCount();                                                          // 801e97f8..801e9804
                if (Vm.Actor == null) throw new BattleEffectException($"801e9800: the scripted cast of ability {_eventCastAbility:x} (800b7e94) finds no actor in 800c3e1c.");
                if (Cast()) body.Cycle = ended => { };                                       // 801e9814: 80021bf8(body, 800b9b30)
                else if (body.U16(0x34) != 0) Vm.StartAnimation(body, 0x12);                 // 801e9824..801e9834
                FrameCamera(0xffff);                                                         // 801e9844
                _eventCastStep = EventCastStep.Play;
                return;
            case EventCastStep.Play:
                if (Vm.PendingTasks != 0) return;                                            // 801e984c..801e986c
                Vm.CloseTaskCount();                                                         // 801e9874..801e9878
                _eventCastStep = EventCastStep.None; _eventCaster = null;
                return;
        }
    }
}
