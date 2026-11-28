// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Tests;

/// <summary>Spend earned AP on two or more listed, learned native Combo rows; never estimates damage.</summary>
public static class RouteFootComboPolicy
{
    public readonly record struct Choice(int Row,int Cost,bool Installed);
    public static int Plan(ReadOnlySpan<Choice> choices,int learned,int stock,Span<int> rows)
    {
        int limit=Math.Min(7,rows.Length);if(limit<2 || stock<=0)return 0;
        var first=Best(choices,learned,stock/2);if(first.Row<0)return 0;
        int count=0,remaining=stock;
        while(count<limit)
        {
            var next=count==0?first:Best(choices,learned,remaining);if(next.Row<0)break;
            rows[count++]=next.Row;remaining-=next.Cost;
        }
        return count>=2?count:0;
    }
    private static Choice Best(ReadOnlySpan<Choice> choices,int learned,int budget)
    {
        var best=new Choice(-1,-1,false);
        foreach(var candidate in choices)
        {
            if(candidate.Row is <0 or >6 || !candidate.Installed || (learned&(0x8000>>candidate.Row))==0 || candidate.Cost<=0 || candidate.Cost>budget)continue;
            if(candidate.Cost>best.Cost || candidate.Cost==best.Cost && candidate.Row>best.Row)best=candidate;
        }
        return best;
    }
}
