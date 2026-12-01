// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battling;

/// <summary>What the lobby script reads through field fe c0 after a bout (byte 80050622).</summary>
public static class BattlingResult
{
    /// <summary>80079c04 clears the byte when a bout is set up.</summary>
    public const byte None=0;
    /// <summary>800724c0: the player gave up and the Gear self-destructed.</summary>
    public const byte GaveUp=0x7f;
}

/// <summary>The values 80075060 reads to classify a decided round, all from the two fighter records (player 1
/// at 8009872c, its opponent through +0xd8): HP +0xb4 and maximum +0xbc; the HP player 1 lost to overheating by
/// ether shots (+0x1654) and by boosting (+0x1658), both accumulated by 80073e2c; and player 1's counts of
/// ether shots fired (+0x165c, 80076a70) and attack presses (+0x1660, 80076a28).</summary>
public readonly record struct BattlingRoundTally(
    short PlayerHp, short PlayerMaxHp, short OpponentHp, short OpponentMaxHp,
    int ShotOverheatDamage, int BoostOverheatDamage, int AttackPresses, int ShotsFired);

public static class BattlingRules
{
    /// <summary>8008f4f4: whether a fighter's HP (+0xb4) exceeds numerator/255 of its maximum (+0xbc). The retail
    /// multiply is 32-bit and the division by 255 truncates toward zero.</summary>
    public static bool HpAbove(short hp, short maxHp, int numerator)=>unchecked(maxHp*numerator)/255<hp;

    /// <summary>80075060. A player-1 win is 2 with more than 224/255 of its HP left, else 1 with more than 16/255,
    /// else 3. A loss without a single ether shot fired is 0x88 when no attack was pressed either and 0x82
    /// otherwise. Any other loss is the first of: 0x83 shot overheating cost more than 176/255 of the player's
    /// maximum HP, 0x84 boost overheating cost more than 160/255, 0x85 both together cost more than 176/255,
    /// 0x86 the opponent kept more than 224/255 of its HP, 0x81 the opponent kept more than 16/255, else 0x87.</summary>
    public static byte RoundResult(bool playerWon, in BattlingRoundTally tally)
    {
        if (playerWon) return HpAbove(tally.PlayerHp,tally.PlayerMaxHp,0xe0)?(byte)2:HpAbove(tally.PlayerHp,tally.PlayerMaxHp,0x10)?(byte)1:(byte)3;
        if (tally.ShotsFired==0) return tally.AttackPresses==0?(byte)0x88:(byte)0x82;
        int most=tally.PlayerMaxHp*176/255;
        if (most<tally.ShotOverheatDamage) return 0x83;
        if (tally.PlayerMaxHp*160/255<tally.BoostOverheatDamage) return 0x84;
        if (most<unchecked(tally.BoostOverheatDamage+tally.ShotOverheatDamage)) return 0x85;
        if (HpAbove(tally.OpponentHp,tally.OpponentMaxHp,0xe0)) return 0x86;
        return HpAbove(tally.OpponentHp,tally.OpponentMaxHp,0x10)?(byte)0x81:(byte)0x87;
    }
}
