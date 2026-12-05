// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>
/// The two debug items of the field Items screen (item 33 "Debug Item", factor 1, and item 34 "Debug Skill", factor 2), run
/// by 801e3510 from the item effect 801e31c0. Both write fixed values into typed state.
/// </summary>
public static class FieldDebugItems
{
    /// <summary>801e5058: every bank gets ids 1..n with ten of each. Bank 0's loop writes from +0x2028, two slots in.</summary>
    public static void Fill(InventoryState inventory)
    {
        ReadOnlySpan<(int Bank,int First,int Count)> fills=[(1,1,0x47),(2,1,0x95),(0,3,0x4b),(3,1,0x47),(4,1,0x68)];
        foreach(var (bank,first,count) in fills)
        {
            var stacks=inventory.Categories[bank];
            if(first+count>stacks.Length)throw new InvalidOperationException($"Inventory bank {bank} is shorter than the debug fill.");
            for(int item=1;item<=count;item++)stacks[first+item-1]=new() {Item=item,Quantity=10};
        }
    }

    /// <summary>801e5178 for characters 0..10: ability record words +0, +2, +4, +6, AP per turn +0x17 and Gear options +0x1a.</summary>
    private static readonly (int Learned0,int Learned1,int Learned2,int Learned3,int Ap,int Options)[] Records=
    [
        (0xfff8,0xff00,0xfff0,0xfe00,7,0xe000),(0xffe0,0xfff0,0xfff0,0xfff0,7,0xc000),(0xffe0,0xffe0,0xfff0,0xff00,7,0x8000),
        (0xffe0,0xffc0,0xfff0,0xff00,7,0xf000),(0xffc0,0xffc0,0xfff0,0xffc0,7,0xe000),(0xffc0,0xf000,0xfff0,0xf000,7,0x8000),
        (0xffc0,0xff00,0xfff0,0xff00,7,0x8000),(0x0000,0xff00,0x0000,0xff00,7,0x0000),(0x0000,0xf800,0xfff0,0x0000,7,0xe000),
        (0xffe0,0xffe0,0xfff0,0xffe0,7,0x8000),(0xffc0,0xff00,0xfff0,0xff00,7,0x8000)
    ];
    /// <summary>
    /// 801e5178: the eleven ability records get fixed words, and the recruited halfword (save +0x1d30) becomes 0x7ff: every
    /// character is recruited and the field guest's bit 11 is cleared.
    /// </summary>
    public static void Learn(XenoWorld world)
    {
        for(int id=0;id<Records.Length;id++)
        {
            var member=world.Roster.Get(id);var record=Records[id];
            member.Abilities0=record.Learned0;member.Abilities1=record.Learned1;member.Abilities2=record.Learned2;member.Abilities3=record.Learned3;
            member.ApPerTurn=record.Ap;member.GearCommandFlags=record.Options;member.Available=true;
        }
        world.GuestRecruited=false;
    }
}
