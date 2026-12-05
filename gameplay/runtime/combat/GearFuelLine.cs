// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>
/// The fuel line of the original Gear command panel, built by 800898f0 at the Gear turn setup (8007ff14 ->
/// 800800a0) and drawn by 80074ab8 while the panel flag (work +c7h) is set; 800800e8 clears it when the command phase
/// closes. The setup skips it for character 7 (800d2d24[slot]==7).
/// <list type="bullet">
/// <item>Fuel (entity +dch, unsigned halfword) through 8008aaa0: the last four of its nine digits (800c3cf9..3cfc),
/// leading zeros blank (ffh), the ones digit always drawn. Glyph 92h+digit at x 32+8*i (right-aligned), y 204.</item>
/// <item>Maximum fuel (entity +deh) the same way, but left-aligned: x 72+8*n advances only per drawn digit
/// (80089a5c); then '/' (glyph 9ch) at x 65.</item>
/// </list>
/// </summary>
public static class GearFuelLine
{
    public const int Capacity=9;

    public static bool Visible(BattleState battle)=>Visible(battle,battle.Cycle.Slot);
    /// <summary>8007ff14's test for one slot: a mounted combatant that is not character 7 (800d2d24[slot] != 7).</summary>
    public static bool Visible(BattleState battle,int slot)
    {
        if(slot is <0 or >2)return false;
        var actor=battle[slot];return actor.Filled && actor.Mounted && actor.Character.Id!=7;
    }

    /// <summary>Append the line's glyphs in retail draw order; false for an unrepresentable value.</summary>
    public static bool Append(Span<PartyWindowGlyph> output,ref int count,long fuel,long maxFuel)
    {
        if(fuel is <0 or >0xffff || maxFuel is <0 or >0xffff || output.Length-count<Capacity)return false;
        Digits(output,ref count,fuel,32,false);Digits(output,ref count,maxFuel,72,true);
        output[count++]=new(0x9c,65,204,0);return true;
    }

    private static void Digits(Span<PartyWindowGlyph> output,ref int count,long value,int x,bool packed)
    {
        for(int index=0,column=0;index<4;index++)
        {
            int power=index switch{0=>1000,1=>100,2=>10,_=>1};
            if(index<3 && value<power)continue;
            output[count++]=new(0x92+(int)(value/power%10),x+8*(packed?column++:index),204,0);
        }
    }
}
