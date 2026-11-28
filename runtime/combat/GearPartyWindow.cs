// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>One glyph of the original party window: glyph id, screen position and shade level (0 normal, 1 yellow, 2 red).</summary>
public readonly record struct PartyWindowGlyph(int Glyph,int X,int Y,int Shade);

/// <summary>
/// The mounted rows of the original party window, drawn every frame by 80076418 -> 800742a0 for each filled party slot.
/// Positions come from the overlay at install time: 800c3076 (HP digit columns, 24 halfwords per slot) and 800c3254
/// (three slot offsets per layout). The layout is the loader's 800d3280 (801e419c..801e4284): filled party slots - 1.
/// <list type="bullet">
/// <item>80072f38 + 80072da8: Gear HP (entity +104h) in five big digits (glyph 67h + digit, y 16) whose first digit is
/// HP / 10000 unbounded; leading zeros are blank and zero draws one digit. 80072938 shades them yellow (level 1, HP at
/// most a quarter of the maximum) or red (level 2, at most an eighth).</item>
/// <item>80073380 + 8008aaa0: fuel (entity +dch) in four small digits (glyph 83h + digit, y 37, 6 apart from offset +4ah +
/// 96 * slot); digits are the value modulo 10000, shown from the first non-zero power of ten.</item>
/// </list>
/// </summary>
public static class GearPartyWindow
{
    public const int HpColumns=72,LayoutOffsets=9;

    public static int Layout(BattleState battle)
    {
        int filled=0;for(int slot=0;slot<3;slot++)if(battle[slot].Filled)filled++;
        return Math.Max(0,filled-1);
    }

    /// <summary>Append one slot's mounted rows; returns false for an unrepresentable value.</summary>
    public static bool Append(Span<PartyWindowGlyph> output,ref int count,ReadOnlySpan<int> hpColumns,ReadOnlySpan<int> offsets,int layout,int slot,long hp,long maxHp,long fuel)
    {
        if(hpColumns.Length!=HpColumns || offsets.Length!=LayoutOffsets || (uint)layout>2 || (uint)slot>2 || hp<0 || hp>int.MaxValue || maxHp<0 || maxHp>int.MaxValue || fuel<0 || fuel>32767)return false; // 80073380 sign-extends the halfword for 8008aaa0.
        int offset=offsets[layout*3+slot];
        int shade=hp<=maxHp/8?2:hp<=maxHp/4?1:0;
        for(int index=0;index<5;index++)
        {
            int power=index switch{0=>10000,1=>1000,2=>100,3=>10,_=>1};
            if(index<4 && hp<power)continue;
            int digit=index==0?(int)(hp/10000):(int)(hp/power%10);
            if(digit>0xff-0x67 || count>=output.Length)return false;
            output[count++]=new(0x67+digit,hpColumns[slot*24+index]+offset,16,shade);
        }
        for(int index=0;index<4;index++)
        {
            int power=index switch{0=>1000,1=>100,2=>10,_=>1};
            if(index<3 && fuel<power)continue;
            if(count>=output.Length)return false;
            output[count++]=new(0x83+(int)(fuel/power%10),offset+0x4a+96*slot+6*index,37,0);
        }
        return true;
    }
}
