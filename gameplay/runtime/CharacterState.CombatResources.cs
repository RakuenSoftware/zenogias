// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

public sealed partial class CharacterState
{
    private long _combatMaxHpDelta, _combatMaxEpDelta;

    // 800980b0..8009820c: each bonus unit adds 5% of the saved maximum. The initial ushort
    // sum is capped; subsequent entity writes retain the complete ushort, without recapping.
    public long CombatMaxHp
    {
        get => !InEncounter ? MaxHp : unchecked((ushort)((_foldCombatBonuses
            ? Math.Min(999L, unchecked((ushort)(MaxHp + unchecked((ushort)MaxHp) * unchecked((byte)Bonus30) / 20)))
            : MaxHp) + _combatMaxHpDelta));
        set { if (InEncounter) _combatMaxHpDelta = unchecked((ushort)(_combatMaxHpDelta + value - CombatMaxHp)); else MaxHp = value; }
    }

    public long CombatMaxEp
    {
        get => !InEncounter ? MaxEp : unchecked((ushort)((_foldCombatBonuses
            ? Math.Min(99L, unchecked((ushort)(MaxEp + unchecked((ushort)MaxEp) * unchecked((byte)Bonus31) / 20)))
            : MaxEp) + _combatMaxEpDelta));
        set { if (InEncounter) _combatMaxEpDelta = unchecked((ushort)(_combatMaxEpDelta + value - CombatMaxEp)); else MaxEp = value; }
    }
}
