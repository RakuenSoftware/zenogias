// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>The number forms of the main menu's panels: the play-time window and the party panel's figures.</summary>
public static class MainMenuPanel
{
    public const int Blank=-1,TimeDigits=7,NumberDigits=9,PartyDigits=7;
    private static readonly uint[] TimeUnits=[21600000,2160000,216000,36000,3600,600,60];

    /// <summary>
    /// 801c7f34 (called by the frame routine 801c7bf4): the counter in 1/60 s as hundreds, tens and units of hours, tens and
    /// units of minutes, tens and units of seconds (work+0x2ec..0x304). The hundreds digit is not held below 10.
    /// </summary>
    public static void TimeOfPlay(uint ticks,Span<int> digits)
    {
        for(int digit=0;digit<TimeDigits;digit++){digits[digit]=(int)(ticks/TimeUnits[digit]);ticks%=TimeUnits[digit];}
    }
    /// <summary>The play-time window 801d5cf8: HHH:MM:SS with two separators (glyph 0xee).</summary>
    public static string TimeOfPlay(uint ticks)
    {
        Span<int> digits=stackalloc int[TimeDigits];TimeOfPlay(ticks,digits);
        return $"{digits[0]}{digits[1]}{digits[2]}:{digits[3]}{digits[4]}:{digits[5]}{digits[6]}";
    }

    /// <summary>
    /// 801c80b8: nine decimal digits of an unsigned word (work+0x31c..0x324), leading zeros blanked. The blanking walks from
    /// the second digit and blanks the one before each zero, so a first digit followed by a zero is blanked as well.
    /// </summary>
    public static void Number(uint value,Span<int> digits)
    {
        uint unit=100000000;
        for(int digit=0;digit<NumberDigits;digit++){digits[digit]=(int)(value/unit);value%=unit;unit/=10;}
        for(int digit=1;digit<NumberDigits;digit++)
        {
            if(digits[digit]==0){digits[digit-1]=Blank;continue;}
            if(digits[digit-1]==0)digits[digit-1]=Blank;
            return;
        }
    }
    /// <summary>The last <paramref name="shown"/> of the nine digits as drawn (801d55b4 draws seven from work+0x31e).</summary>
    public static string Number(uint value,int shown)
    {
        Span<int> digits=stackalloc int[NumberDigits];Number(value,digits);
        Span<char> text=stackalloc char[shown];
        for(int index=0;index<shown;index++){int digit=digits[NumberDigits-shown+index];text[index]=digit==Blank?' ':(char)('0'+digit);}
        return new string(text).TrimStart();
    }
    /// <summary>801d55b4: a party member's experience to the next level and ether level, words +0x44 and +0x48, seven digits each.</summary>
    public static (string Physical,string Ether) ExperienceToNext(CharacterState member) =>
        (Number(unchecked((uint)member.PhysicalExpRemaining),PartyDigits),Number(unchecked((uint)member.EtherExpRemaining),PartyDigits));
}
