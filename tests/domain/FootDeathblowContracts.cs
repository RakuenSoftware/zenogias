// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>The installed on-foot Deathblow patterns against the retail trigger 80085eb4 (tests/validate_foot_deathblows.py), the patterns read from the disc.</summary>
internal static class FootDeathblowContracts
{
    /// <summary>The patterns as the battle source hands them to the encounter (BattleOverlayTables.DeathblowPatterns).</summary>
    private static FootDeathblowPatterns FromDisc()
    {
        using var disc=Xeno.Disc.XenoDisc.OpenImage(MenuCatalogSource.Image??throw new ArgumentException("--foot-deathblow-cases needs --disc-image=<disc1.bin>: the patterns are read from the disc."));
        var (patterns,rows)=new Xeno.Disc.BattleOverlayTables(disc).DeathblowPatterns();
        return FootDeathblowPatterns.Import(JsonSerializer.SerializeToElement(new{patterns,rows}));
    }
    public static void Run(string path)
    {
        using var source=JsonDocument.Parse(File.ReadAllText(path));var root=source.RootElement;
        var patterns=FromDisc();int cases=0,fired=0;Span<byte> codes=stackalloc byte[FootDeathblowPatterns.Width];
        foreach(var test in root.GetProperty("cases").EnumerateArray())
        {
            var input=test.GetProperty("codes");int count=input.GetArrayLength();if(count>codes.Length)throw new Exception("A retail Deathblow case exceeds the input buffer.");
            for(int index=0;index<count;index++)codes[index]=input[index].GetByte();
            // Only an X input (kind 4) reaches the trigger; the native command tests the 3-AP input alone.
            int row=test.GetProperty("kind").GetInt32()==4?patterns.Row(codes[..count],test.GetProperty("learned").GetInt32()):-1;
            bool expected=test.GetProperty("fires").GetBoolean();
            if((row>=0)!=expected || test.TryGetProperty("row",out var retailRow) && retailRow.ValueKind==JsonValueKind.Number && retailRow.GetInt32()!=row)throw new Exception($"On-foot Deathblow trigger differs from 80085eb4: codes={input} learned={test.GetProperty("learned").GetInt32()} native={row} retail={expected}.");
            cases++;if(expected)fired++;
        }
        if(FootDeathblowPatterns.InputCode(1)!=2 || FootDeathblowPatterns.InputCode(2)!=3 || FootDeathblowPatterns.InputCode(3)!=0)throw new Exception("On-foot input codes differ from 800861d0 (kind+fch).");
        Console.WriteLine($"XENO_FOOT_DEATHBLOW_CONTRACT_PASS cases={cases} fired={fired}");
    }
}
