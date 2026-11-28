// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;

namespace Xeno.Combat;

/// <summary>
/// The on-foot Deathblow trigger. Retail 80081e14 asks 80085eb4 about an X input (the 3-AP button): the turn's
/// input codes ([800c3eac]+2cch, 0 = X, 2 = the 1-AP and 3 = the 2-AP input, ffh after the [+2d6h] codes)
/// must equal one of thirteen seven-byte patterns (800c3160); pattern i selects deathblow row rows[i]
/// (800c31ac by command loadout, one table for all), which must be learned in ability word 0 (state +16c0h).
/// 800861d0 then sets the chain to row+8 and 80087af0 queues attack record row+7 and ends the input.
/// </summary>
public sealed class FootDeathblowPatterns
{
    public const int Count=13, Width=7;
    private readonly byte[] _patterns=new byte[Count*Width];
    private readonly byte[] _rows=new byte[Count];

    public static FootDeathblowPatterns Import(JsonElement source)
    {
        var table=new FootDeathblowPatterns();var patterns=source.GetProperty("patterns");var rows=source.GetProperty("rows");
        if(patterns.GetArrayLength()!=Count || rows.GetArrayLength()!=Count)throw new ArgumentException("Invalid original Deathblow pattern table.");
        int seen=0;
        for(int index=0;index<Count;index++)
        {
            var pattern=patterns[index];if(pattern.GetArrayLength()!=Width)throw new ArgumentException("Invalid original Deathblow pattern width.");
            bool ended=false;int length=0;
            for(int cell=0;cell<Width;cell++)
            {
                byte code=pattern[cell].GetByte();table._patterns[index*Width+cell]=code;
                if(code==255){ended=true;continue;}
                if(ended || code is not (0 or 2 or 3))throw new ArgumentException("Invalid original Deathblow input code.");
                length++;
            }
            if(length==0)throw new ArgumentException("An original Deathblow pattern has no inputs.");
            int row=rows[index].GetByte();if(row>=Count || (seen&(1<<row))!=0)throw new ArgumentException("Invalid original Deathblow row table.");
            seen|=1<<row;table._rows[index]=(byte)row;
        }
        return table;
    }

    /// <summary>The source code of a strength input: 0 for X (3 AP), 2 for the 1-AP and 3 for the 2-AP input (kind+fch).</summary>
    public static byte InputCode(int cost)=>cost switch { 1=>2, 2=>3, 3=>0, _=>throw new ArgumentOutOfRangeException(nameof(cost)) };

    /// <summary>The inputs before the X that select this row (the pattern whose row-table entry is it), as source codes; its
    /// length, or 0 when no pattern names the row. What the Deathblow list shows a player.</summary>
    public int Inputs(int row,Span<byte> codes)
    {
        for(int index=0;index<Count;index++)
        {
            if(_rows[index]!=row)continue;
            int length=0;
            for(int cell=0;cell<Width && _patterns[index*Width+cell]!=255;cell++)codes[length++]=_patterns[index*Width+cell];
            return length;
        }
        return 0;
    }

    /// <summary>The learned row an X input would trigger after these codes, or -1 (80085eb4 returning 0).</summary>
    public int Row(ReadOnlySpan<byte> codes,int learned)
    {
        if(codes.Length is 0 or >Width)return -1;
        for(int index=0;index<Count;index++)
        {
            var pattern=_patterns.AsSpan(index*Width,Width);bool equal=true;
            for(int cell=0;cell<Width && equal;cell++)equal=pattern[cell]==(cell<codes.Length?codes[cell]:255);
            if(!equal)continue;
            int row=_rows[index];return (learned&(0x8000>>row))!=0?row:-1;
        }
        return -1;
    }
}

/// <summary>An on-foot Deathblow row's record and drawing; a row whose drawing does not convert is installed as unavailable.</summary>
public readonly record struct BattleFootDeathblow(int DamageRecord,int Animation,bool Installed,int ComboCost=-1);
