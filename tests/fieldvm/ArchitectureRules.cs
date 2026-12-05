// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// RUNTIME_PLAN "no special handling": interpreter and decoder code never branches on a field, actor, battle or
/// formation number and keeps no allowlists. Scans the source with comments and strings removed and fails on:
/// a comparison or pattern test of a field/actor/battle/formation/stage/map identifier against a number (0xff, the
/// retail "no actor" value, excepted); a switch on such an identifier; an allowlist-style name.
/// Runs after every build of the test project (FieldVmTests.csproj) and in the unit run.
/// </summary>
internal static class ArchitectureRules
{
    private const string Subject = @"\b[A-Za-z_]*(?:[Ff]ield|[Aa]ctor|[Bb]attle|[Ff]ormation|[Ss]tage|[Mm]ap)[A-Za-z_]*\b(?:\s*\[[^\]]*\])?";
    private const string Number = @"(?:0x[0-9A-Fa-f]+|\d+)";
    private static readonly Regex[] Rules =
    [
        new($@"{Subject}\s*(?:==|!=|<=|>=|<|>)\s*(?!0xff\b|0xFF\b){Number}\b"),
        new($@"\b(?!0xff\b|0xFF\b){Number}\s*(?:==|!=|<=|>=|<|>)\s*{Subject}"),
        new($@"{Subject}\s+is\s+(?:not\s+)?\(?\s*(?!0xff\b){Number}"),
        new($@"switch\s*\(\s*{Subject}\s*\)"),
        new($@"{Subject}\s+switch\b"),
        new(@"\b(?:Verified|Allowed|Allowlist|Whitelist|Supported)(?:Fields|Actors|Battles|Formations|Stages)\b"),
        new(@"\b(?:Fields|Actors|Battles|Formations)\s*\.\s*Contains\s*\("),
    ];

    /// <summary>The interpreter, decoder and archive code.</summary>
    public static IEnumerable<string> Sources(string root) =>
        Directory.EnumerateFiles(Path.Combine(root, "gameplay", "runtime", "field"), "*.cs", SearchOption.AllDirectories)
            .Append(Path.Combine(root, "gameplay", "runtime", "disc", "FieldArchive.cs"));

    public static int Run(string root)
    {
        if (!SelfTest()) { Console.WriteLine("architecture rules: self-test failed"); return 1; }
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
                        Console.WriteLine($"ARCHITECTURE {Path.GetRelativePath(root, path)}:{index + 1}: field/actor/battle-number condition or allowlist: {lines[index].Trim()}");
                    }
        }
        Console.WriteLine($"architecture rules: {files} interpreter/decoder files, {violations} violations");
        return violations == 0 ? 0 : 1;
    }

    /// <summary>The rules catch what they are meant to catch and pass the retail sentinel.</summary>
    private static bool SelfTest()
    {
        string[] bad = ["if (field == 490) return;", "if (Actor != 3) x();", "bool b = 12 == actorIndex;", "if (battle is 4 or 5)", "switch (Field) { }", "var VerifiedFields = new[] {1};", "x = field switch { 2 => 1 };"];
        string[] good = ["if (target == 0xff) return;", "int actors = Entities.Length;", "if ((uint)actor >= (uint)Entities.Length) throw", "for (int slot = 0; slot < 3; slot++)"];
        return bad.All(line => Rules.Any(rule => rule.IsMatch(Strip(line)))) && good.All(line => !Rules.Any(rule => rule.IsMatch(Strip(line))));
    }

    /// <summary>Removes comments, string and character literals (keeping line breaks).</summary>
    private static string Strip(string source)
    {
        var text = Regex.Replace(source, @"/\*.*?\*/", match => new string('\n', match.Value.Count(c => c == '\n')), RegexOptions.Singleline);
        text = Regex.Replace(text, @"//[^\n]*", "");
        text = Regex.Replace(text, @"\$?@?""(?:[^""\\\n]|\\.)*""", "\"\"");
        text = Regex.Replace(text, @"'(?:[^'\\\n]|\\.)'", "' '");
        return text;
    }
}
