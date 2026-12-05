// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xeno.Tests.BattleVm;

/// <summary>
/// RUNTIME_PLAN "no special handling" for the battle interpreters (enemy AI, battle events): the same rules as
/// tests/fieldvm/ArchitectureRules.cs, extended with enemy-set, enemy-type and event numbers. Interpreter code never
/// compares a battle, formation, enemy set/type, event, field, actor or stage identifier with a number, switches on
/// one, or keeps an allowlist. Runs after every build of BattleVmTests.csproj and in the unit run.
/// </summary>
internal static class ArchitectureRules
{
    private const string Subject = @"\b[A-Za-z_]*(?:[Ff]ield|[Aa]ctor|[Bb]attle|[Ff]ormation|[Ss]tage|[Mm]ap|[Ee]nemySet|[Ee]nemyType|[Ee]vent(?:Number|Program)?\b|[Ss]etNumber)[A-Za-z_]*\b(?:\s*\[[^\]]*\])?";
    private const string Number = @"(?:0x[0-9A-Fa-f]+|\d+)";
    private static readonly Regex[] Rules =
    [
        new($@"{Subject}\s*(?:==|!=|<=|>=|<|>)\s*(?!0xff\b|0xFF\b){Number}\b"),
        new($@"\b(?!0xff\b|0xFF\b){Number}\s*(?:==|!=|<=|>=|<|>)\s*{Subject}"),
        new($@"{Subject}\s+is\s+(?:not\s+)?\(?\s*(?!0xff\b){Number}"),
        new($@"switch\s*\(\s*{Subject}\s*\)"),
        new($@"{Subject}\s+switch\b"),
        new(@"\b(?:Verified|Allowed|Allowlist|Whitelist|Supported)(?:Fields|Actors|Battles|Formations|Stages|Enemies|Events|Sets)\b"),
        new(@"\b(?:Fields|Actors|Battles|Formations|Enemies|Events|Sets)\s*\.\s*Contains\s*\("),
    ];

    /// <summary>The enemy AI and battle event interpreter sources.</summary>
    public static IEnumerable<string> Sources(string root)
    {
        foreach (string folder in new[] { Path.Combine(root, "gameplay", "runtime", "combat", "ai"), Path.Combine(root, "gameplay", "runtime", "battle") })
            if (Directory.Exists(folder))
                foreach (string path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)) yield return path;
    }

    public static int Run(string root)
    {
        if (!SelfTest()) { Console.WriteLine("battle architecture rules: self-test failed"); return 1; }
        int violations = 0, files = 0;
        foreach (string path in Sources(root))
        {
            files++;
            var lines = Strip(File.ReadAllText(path)).Split('\n');
            for (int index = 0; index < lines.Length; index++)
                foreach (var rule in Rules)
                    if (rule.IsMatch(lines[index]))
                    {
                        violations++;
                        Console.WriteLine($"ARCHITECTURE {Path.GetRelativePath(root, path)}:{index + 1}: battle/formation/enemy/event-number condition or allowlist: {lines[index].Trim()}");
                    }
        }
        Console.WriteLine($"battle architecture rules: {files} interpreter files, {violations} violations");
        return violations == 0 && files > 0 ? 0 : 1;
    }

    private static bool SelfTest()
    {
        string[] bad = ["if (formation == 12) return;", "if (EnemyType != 3) x();", "bool b = 70 == battleNumber;", "if (enemySet is 4 or 5)", "switch (Event) { }", "var VerifiedBattles = new[] {1};", "x = enemyType switch { 2 => 1 };", "if (EventNumber == 41) y();"];
        string[] good = ["if (target == 0xff) return;", "for (int slot = 3; slot < BattleState.SlotCount; slot++)", "if (op >= 0x80)", "int type = battle[slot].EnemyType;"];
        return bad.All(line => Rules.Any(rule => rule.IsMatch(Strip(line)))) && good.All(line => !Rules.Any(rule => rule.IsMatch(Strip(line))));
    }

    private static string Strip(string source)
    {
        var text = Regex.Replace(source, @"/\*.*?\*/", match => new string('\n', match.Value.Count(c => c == '\n')), RegexOptions.Singleline);
        text = Regex.Replace(text, @"//[^\n]*", "");
        text = Regex.Replace(text, @"\$?@?""(?:[^""\\\n]|\\.)*""", "\"\"");
        text = Regex.Replace(text, @"'(?:[^'\\\n]|\\.)'", "' '");
        return text;
    }
}
