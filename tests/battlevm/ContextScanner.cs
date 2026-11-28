// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.BattleVm;

/// <summary>
/// Writers of one context type in the enemy AI programs of a disc (directory 13, file 2s), followed as the routine loop
/// runs them (<see cref="Scanner.Reach"/>). A row's type byte (+0) is written by command 01 with a = 0 (8007a828, the
/// immediate b), 3d with a = 0 (8007bc40, b) or a = 7 (c lands on the next row's +0), and from a variable by 02 / 52 with
/// a = 0 (8007a874 / 8007d148) or 52 with a = 7. Each writer is printed with the program's formation use.
/// </summary>
internal static class ContextScanner
{
    public static int Run(string image, int wanted)
    {
        using var disc = XenoDisc.OpenImage(image);
        var used = Scanner.FormationTypes(disc);
        int count = (disc.Directories[14] - disc.Directories[13]) / 2, writers = 0, variable = 0;
        var where = new List<string>();
        for (int set = 0; set < count; set++)
        {
            byte[] file;
            try { file = disc.DirectoryFile(13, set * 2); } catch { continue; }
            if (file.Length < 0x32 + 8 * EnemyRecord.Size) continue;
            var script = new EnemyAiScript(file); var seen = new HashSet<int>();
            for (int type = 0; type < EnemyAiScript.Types; type++)
            {
                bool formation = used.Contains((set, type));
                foreach (int program in new[] { EnemyAiScript.Turn, EnemyAiScript.Reaction, EnemyAiScript.EndTurn })
                {
                    int start = script.Start(type, program);
                    if (start < 0 || !seen.Add(start)) continue;
                    if (!formation && script.Table(type) < 0x32 + EnemyRecord.Count * EnemyRecord.Size) continue;
                    foreach (var (pc, op, inside) in Scanner.Reach(file, start, Scanner.Limit(file, script.Table(type))))
                    {
                        if (!inside) continue;
                        int a = file[pc + 1], b = file[pc + 2], c = file[pc + 3];
                        bool immediate = op == 0x01 && a == 0 && b == wanted || op == 0x3d && (a == 0 && b == wanted || a == 7 && c == wanted);
                        bool fromVariable = op == 0x02 && a == 0 || op == 0x52 && a is 0 or 7;
                        if (!immediate && !fromVariable) continue;
                        if (immediate) writers++; else variable++;
                        where.Add($"{(immediate ? "type" : "variable")} {disc.DiscNumber}:{set}.{type} program {program} pc {pc:x} {Convert.ToHexStringLower(file, pc, 4)} formation={(formation ? "yes" : "no")}");
                    }
                }
            }
        }
        foreach (string line in where) Console.WriteLine("  " + line);
        Console.WriteLine($"BATTLEVM_CONTEXT_SCAN disc={disc.DiscNumber} type={wanted} immediate_writers={writers} variable_writers={variable}");
        return 0;
    }
}
