// SPDX-License-Identifier: AGPL-3.0-only
using System.Runtime.CompilerServices;

namespace Xeno.Tests;

/// <summary>How a player practises attack strings on foot: each turn tries the next string of a fixed rotation
/// (fierce first; strong first; three weak; weak then strong), falling back to the strongest input the remaining AP
/// buys. Only the pad inputs differ; proficiency and Deathblow learning stay with the converted rules
/// (XenogearsCombatRules: one point per input on its damage record, 801e3a78 unlocks).</summary>
public sealed class AttackStrings
{
    private static readonly int[][] Rotation = [[3], [2], [1, 1, 1], [1, 2]];
    private static readonly ConditionalWeakTable<Combat.BattleState, AttackStrings> Players = new();
    private static int _turns = -1; // the rotation carries over between battles, as a player's habits would
    private int _lastCount = -1, _lastSlot = -1;

    /// <summary>The ring button for the next on-foot attack input: 0x20 fierce (3 AP), 0x10 strong (2), 0x80 weak (1).</summary>
    public static int Button(Combat.BattleState state)
    {
        var player = Players.GetOrCreateValue(state); int count = state.InputCount, ap = state.RemainingAp;
        if (count == 0 && (player._lastCount != 0 || player._lastSlot != state.Cycle.Slot)) _turns++;
        player._lastCount = count; player._lastSlot = state.Cycle.Slot;
        var plan = Rotation[(_turns & int.MaxValue) % Rotation.Length];
        int cost = count < plan.Length && ap >= plan[count] ? plan[count] : ap >= 3 ? 3 : ap >= 2 ? 2 : 1;
        return cost == 3 ? 0x20 : cost == 2 ? 0x10 : 0x80;
    }
}
