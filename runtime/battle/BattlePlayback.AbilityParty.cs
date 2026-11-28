// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battle;

/// <summary>The party resource change inside 800b7c34 and its matching driver-state-8 restore (800ba310).</summary>
public sealed partial class BattlePlayback
{
    private enum AbilityPartyStep { None, Exit, ExitFrame, Effect, Reload }
    private AbilityPartyStep _abilityPartyStep;
    private int _abilityPartyKind, _abilityPartyActor = -1;
    private bool _abilityExitBusy;
    private bool _abilityPartyCastStarted;
    private long _abilityPartyFrame;
    private Action? _abilityPartyReady;

    /// <summary>800c362c: the loaded ability's party-resource kind, cleared by 800bfb80 after restoration.</summary>
    public int AbilityPartyKind => _abilityPartyKind;
    private bool AbilityPartyHeld => _abilityPartyStep is AbilityPartyStep.Exit or AbilityPartyStep.ExitFrame or AbilityPartyStep.Reload
        || (_abilityPartyStep == AbilityPartyStep.Effect && _abilityPartyCastStarted);

    private void ClearParty(int resource, int kind, Action ready)
    {
        _abilityPartyKind = kind;
        _abilityPartyCastStarted = false;
        _abilityPartyActor = Vm.Actor?.Slot ?? -1;
        // The kept slot is the acting party slot (800c3e1c), or none (-1) for kind 1.
        int owner = _abilityPartyActor;
        int keep = kind == 1 ? -1 : owner >= 0 ? owner
            : throw new BattleEffectException($"800b7db4: ability resource {resource:x} (kind {kind}) without an actor (800c3e1c).");
        FrameCamera(0);
        if (kind != 1) Gears?.ReleaseTexturePlaces(keep); // 800b7df4 delay slot, before 800bb080
        // 800bb080 only ends a table record whose +48 is zero: a Gear body, not an ordinary sprite's primary bank.
        for (int slot = 0; slot < 3; slot++)
        {
            if (slot == keep || Bodies[slot] is not { Primary: null } body) continue;
            _eventDrawings.Remove(body); Vm.Release(body);
            Bodies[slot] = null; Sprites[slot] = null;
        }
        // 800b14cc starts animation 5 without changing the action's actor/target registers (800aa934 directly).
        for (int slot = 0; slot < 3; slot++)
            if (slot != keep && Gears?.Gear(slot) is { } controller) Gears.Vm.Start(controller, 5);
        _abilityPartyReady = ready;
        _abilityPartyStep = AbilityPartyStep.Exit;
    }

    // 800b1530 samples +34/+38 before its call to 800be790, not after that frame's controller update.
    private void ObserveAbilityPartyExit()
    {
        if (_abilityPartyStep != AbilityPartyStep.Exit) return;
        int keep = _abilityPartyKind == 1 ? -1 : _abilityPartyActor;
        _abilityExitBusy = false;
        for (int slot = 0; slot < 3; slot++)
            if (slot != keep && Gears?.Gear(slot) is { } controller && (controller.U8(0x34) != 0 || controller.U8(0x38) != 0))
                _abilityExitBusy = true;
    }

    private void AdvanceAbilityParty()
    {
        switch (_abilityPartyStep)
        {
            case AbilityPartyStep.Exit:
                if (_abilityExitBusy) return;
                // Even an empty list runs one frame in the loop, then one extra frame (800b1580/800b1590).
                _abilityPartyStep = AbilityPartyStep.ExitFrame;
                return;
            case AbilityPartyStep.ExitFrame:
            {
                int keep = _abilityPartyKind == 1 ? -1 : _abilityPartyActor;
                for (int slot = 0; slot < 3; slot++) if (slot != keep) Gears?.Vm.Release(slot);
                if (_abilityPartyKind == 1) Gears?.ReleaseTexturePlaces(-1); // 800b7dac, after 800bb080 returns
                _abilityPartyStep = AbilityPartyStep.Effect;
                var ready = _abilityPartyReady; _abilityPartyReady = null; ready?.Invoke();
                return;
            }
            case AbilityPartyStep.Effect:
                // Driver state 8: 800bf720 equals 80059464, and the effect raised 800c3624.
                if (!Vm.SignalRaised || Vm.PendingTasks != 0) return;
                FreeBundle();
                _abilityPartyFrame = Frames; _abilityPartyStep = AbilityPartyStep.Reload;
                return;
            case AbilityPartyStep.Reload:
                if (Frames - _abilityPartyFrame < 2) return; // 800bfac4 / 800bfacc
                for (int slot = 0; slot < 3; slot++)
                {
                    var member = _encounter.State[slot];
                    // Original record +8 and +6, not the active-roster membership or current HP.
                    if (!member.Mounted || (uint)member.Character.Gear.Id >= 0x11 || (_abilityPartyKind == 2 && slot == _abilityPartyActor)) continue;
                    if (Gears == null) CreateGears();
                    Gears!.Board(slot); GearBody(slot);
                }
                // The loader reads synchronously here, as in Board; no fabricated CD delay or roster/resource update.
                _abilityPartyKind = 0; _abilityPartyStep = AbilityPartyStep.None; _abilityPartyCastStarted = false;
                return;
        }
    }
}
