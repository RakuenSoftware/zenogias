namespace Xeno.Battling;

/// <summary>What the lobby script reads through field fe c0 after a bout (byte 80050622).</summary>
public static class BattlingResult
{
    /// <summary>80079c04 clears the byte when a bout is set up.</summary>
    public const byte None=0;
    /// <summary>800724c0: the player gave up and the Gear self-destructed.</summary>
    public const byte GaveUp=0x7f;
}

/// <summary>The values 80075060 reads to classify a decided round, all from the two fighter records
/// (player 1 at 8009872c, its opponent through +0xd8) and two program globals.</summary>
public readonly record struct BattlingRoundTally(
    short PlayerHp, short PlayerMaxHp, short OpponentHp, short OpponentMaxHp,
    int PlayerTally1654, int PlayerTally1658, int Global80099d8c, int Global80099d88);

public static class BattlingRules
{
    /// <summary>8008f4f4: whether a fighter's HP (+0xb4) exceeds numerator/255 of its maximum (+0xbc). The retail
    /// multiply is 32-bit and the division by 255 truncates toward zero.</summary>
    public static bool HpAbove(short hp, short maxHp, int numerator)=>unchecked(maxHp*numerator)/255<hp;

    /// <summary>80075060. A player-1 win is 2 with more than 224/255 of its HP left, else 1 with more than 16/255,
    /// else 3. A loss is 0x88 or 0x82 while global 80099d88 is clear (by global 80099d8c), otherwise the first of:
    /// 0x83 tally +0x1654 above 176/255 of the player's maximum HP, 0x84 tally +0x1658 above 160/255, 0x85 their
    /// sum above 176/255, 0x86 the opponent above 224/255 of its HP, 0x81 the opponent above 16/255, else 0x87.</summary>
    public static byte RoundResult(bool playerWon, in BattlingRoundTally tally)
    {
        if (playerWon) return HpAbove(tally.PlayerHp,tally.PlayerMaxHp,0xe0)?(byte)2:HpAbove(tally.PlayerHp,tally.PlayerMaxHp,0x10)?(byte)1:(byte)3;
        if (tally.Global80099d88==0) return tally.Global80099d8c==0?(byte)0x88:(byte)0x82;
        int most=tally.PlayerMaxHp*176/255;
        if (most<tally.PlayerTally1654) return 0x83;
        if (tally.PlayerMaxHp*160/255<tally.PlayerTally1658) return 0x84;
        if (most<unchecked(tally.PlayerTally1658+tally.PlayerTally1654)) return 0x85;
        if (HpAbove(tally.OpponentHp,tally.OpponentMaxHp,0xe0)) return 0x86;
        return HpAbove(tally.OpponentHp,tally.OpponentMaxHp,0x10)?(byte)0x81:(byte)0x87;
    }
}
