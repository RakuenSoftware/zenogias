// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>One installed Special Option: slot record 37+option of the pilot's Gear.</summary>
public readonly record struct GearSpecialOption(int Option,int Record,int Animation,int Descriptor,int Cost,int Disable,bool Installed);

/// <summary>
/// The Gear Special Options modal (page 18h, 80083780 -> 8008cfb8) and its confirm 8008cde4.
/// <list type="bullet">
/// <item>8008cfb8 lists option i when the pilot's Gear command word (8006ed0e + character*32, the ability record's +1ah)
/// has bit 8000h>>i (80089c6c, table 800c3468) and the actor's command word (entity +7ah) has none of the option's
/// disable bits {4, 2, 1, 1000h} (800c324e..800c323a). A listed entry shows Gear*4+i's name (80033a8c) and the record's
/// fuel (+24h); the others are blank. The cursor starts on the first entry each time and stops at both ends (down
/// at 3, up at 0); 80090b90 draws glyph E0h+pointer at (8Ch, 58h+16*cursor), the pointer stepping down every third
/// frame from 4. 800939cc draws the help only for a listed entry, when the cursor lands on it.</item>
/// <item>8008cde4 refuses (sound 4Fh) when the Gear's fuel (+dch) is below the cost or the entry is not listed;
/// otherwise the target selector 80085084 opens with the record's halfword +0. A chosen target subtracts the cost
/// and returns to 80083780 with state +2e6 = 10h+i, where 8008add0 performs record 37+i. Cancelling the target
/// returns to the list.</item>
/// <item>80097d5c (battle setup): a Gear whose special-options byte (+4fh) is non-zero, other than Gear 12h, has option
/// 0's cost replaced by ((maxHp/10*options*2)/9 &amp; ffffh)/10*10. 8009e278 (Gear result kind 3, Fix Frame HP) gives
/// result 2 with options*maxHp/10.</item>
/// </list>
/// </summary>
public static class GearSpecialOptions
{
    public const int Count=4,CursorX=0x8c,CursorY=0x58,RowHeight=16,FirstRecord=37,RefusedSound=0x4f,StateBase=0x10;

    public static bool Learned(int word,int option)=>(uint)option<Count && (word&(0x8000>>option))!=0;

    /// <summary>8008cfb8 / 8008cde4: option listed for this pilot word (8006ed0e + character*20h) and actor command word: both
    /// read entity +7ah (8008d0c8, 8008cef0: 800ccd62 + slot*170h), not the battle command table built at 800802c0.</summary>
    public static bool Listed(int learned,int commands,int disable,int option)=>Learned(learned,option) && (commands&disable)==0;

    /// <summary>8008cde4's guard before the target selector opens.</summary>
    public static bool Accepts(long fuel,int cost,bool listed)=>listed && unchecked((ushort)fuel)>=unchecked((ushort)cost);

    /// <summary>8008cfb8 cursor codes: 1 down (stops at 3), 3 up (stops at 0).</summary>
    public static int Move(int cursor,int code)=>code==1?Math.Min(Count-1,cursor+1):code==3?Math.Max(0,cursor-1):cursor;

    /// <summary>The list byte 800930ac receives for a listed entry: Gear*4+i (byte).</summary>
    public static int Entry(int gear,int option)=>(gear*4+option)&255;

    /// <summary>80097d5c: option 0's fuel for a Gear with special options, or the stored cost.</summary>
    public static int FrameRepairCost(long maxHp,int specialOptions,int gear,int stored)
    {
        if((specialOptions&255)==0 || (gear&255)==0x12)return stored;
        uint value=unchecked((uint)maxHp)/10u;value=unchecked(value*(uint)(specialOptions&255)*2u)/9u;
        return (int)((value&0xffff)/10u*10u&0xffff);
    }

    /// <summary>8009e278: the Fix Frame HP result amount for the recipient Gear.</summary>
    public static uint FrameRepairAmount(int specialOptions,long maxHp)=>unchecked((uint)(specialOptions&255)*(uint)maxHp)/10u;
}
