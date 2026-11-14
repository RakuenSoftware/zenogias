using System;
using Xeno.Combat;
using Wol.Engine.Combat;

namespace Xeno.Tests;

/// <summary>Alternate a foot member's offensive turns, remembering only committed casts and visible hit numbers.</summary>
public sealed class RouteFootEtherPolicy
{
    private readonly int[] _offensiveTurns = new int[3];
    private readonly int[,] _ineffective = new int[3,16];
    private readonly long[] _serial = new long[BattleState.SlotCount];
    private BattleEncounter? _encounter;
    private int _armedSlot = -1, _armedAbility, _armedRecord, _castSlot = -1, _castAbility, _castMask;
    private long _cast;
    private bool _positive;

    public bool EtherTurn(int slot) => ++_offensiveTurns[slot] % 2 == 0;
    public bool Allowed(int slot, int ability) => _ineffective[slot,ability] < 2;
    public void Completed(int slot, int ability, bool positive) => _ineffective[slot,ability] = positive ? 0 : _ineffective[slot,ability] + 1;
    public static bool Affordable(long ep, int cost, int healingReserve) => cost >= 0 && ep >= cost + healingReserve;
    public static bool ValidTarget(int target, int mask) => target is >=3 and <BattleState.SlotCount && (mask & 7) == 0 && (mask & (1 << target)) != 0;
    public static bool OpponentOnly(int descriptor) => (descriptor & 0xf000) == 0x1000;

    public void Disarm() => _armedSlot = -1;
    public void Arm(int slot, int ability, int record) { _armedSlot = slot; _armedAbility = ability; _armedRecord = record; }
    public void Observe(BattleEncounter encounter)
    {
        if (!ReferenceEquals(_encounter, encounter))
        {
            _encounter = encounter; Array.Clear(_offensiveTurns); Array.Clear(_ineffective); Array.Clear(_serial);
            _armedSlot = _castSlot = -1;
        }
        var queue = encounter.State.Queue;
        if (_castSlot < 0 && queue.Actor?.Slot == _armedSlot && queue.Program == BattleProgram.PlayerTechnique &&
            queue.Playback.Phase == SequencePhase.Playing && queue.Playback.Current.Kind == BattleActionKind.Attack &&
            queue.Playback.Current.DamageRecord == _armedRecord)
        {
            _castSlot = _armedSlot; _castAbility = _armedAbility; _castMask = queue.Playback.Current.TargetMask; _cast = queue.Running; _positive = false; _armedSlot = -1;
        }
        for (int slot = 3; slot < BattleState.SlotCount; slot++)
        {
            ref readonly var popup = ref encounter.State.Displays[slot];
            if (popup.Serial <= _serial[slot]) continue;
            _serial[slot] = popup.Serial;
            if (_castSlot >= 0 && queue.Running == _cast && queue.Actor?.Slot == _castSlot &&
                queue.Program == BattleProgram.PlayerTechnique && (_castMask & (1 << slot)) != 0 && (popup.Kind is 0 or 5) && popup.Amount > 0) _positive = true;
        }
        if (_castSlot >= 0 && queue.Completed >= _cast)
        {
            Completed(_castSlot, _castAbility, _positive); _castSlot = -1;
        }
    }
}
