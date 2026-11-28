// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>Replays owned-retail Battling round results (80075060, 8008f4f4) through BattlingRules, and the
/// converter's fe c0 lowering through the typed result register.</summary>
public static class BattlingContracts
{
    public static void Run(string file)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(file));
        var root = fixture.RootElement; int fractions = 0, results = 0;
        foreach (var sample in root.GetProperty("fractions").EnumerateArray())
        {
            short hp = sample[0].GetInt16(), maximum = sample[1].GetInt16(); int numerator = sample[2].GetInt32();
            if (BattlingRules.HpAbove(hp, maximum, numerator) != (sample[3].GetInt32() != 0)) throw new Exception($"The HP fraction differs from retail 8008f4f4 for hp={hp} max={maximum} numerator={numerator}.");
            fractions++;
        }
        foreach (var sample in root.GetProperty("results").EnumerateArray())
        {
            var tally = new BattlingRoundTally(sample[1].GetInt16(), sample[2].GetInt16(), sample[3].GetInt16(), sample[4].GetInt16(), sample[5].GetInt32(), sample[6].GetInt32(), sample[7].GetInt32(), sample[8].GetInt32());
            byte actual = BattlingRules.RoundResult(sample[0].GetInt32() != 0, tally), expected = sample[9].GetByte();
            if (actual != expected) throw new Exception($"The round result differs from retail 80075060: {actual:x} != {expected:x} for {sample.GetRawText()}.");
            results++;
        }
        Console.WriteLine($"XENO_TYPED_BATTLING_RESULT_PASS fraction_cases={fractions} result_cases={results}");
    }
}
