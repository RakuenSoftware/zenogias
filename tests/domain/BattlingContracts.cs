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
        // fe c0: the lobby reads the result byte into a field-local word.
        using var source = JsonDocument.Parse("{\"source\":{\"variable_signed\":{\"1028\":true}},\"world\":{\"vars\":{\"1028\":0}}}");
        var bindings = new XenoFieldBindings<int>(source.RootElement);
        var effects = root.GetProperty("result_effects");
        if (effects.GetArrayLength() != 1) throw new Exception("The fe c0 lowering changed its shape.");
        var read = bindings.BindEffect(effects[0]); var world = new XenoWorld(); int copied = 0;
        foreach (byte value in new byte[] { 0, 1, 2, 3, BattlingResult.GaveUp, 0x81, 0x88, 0xff })
        {
            bindings.Field.Battling.Result = value; bindings.Field.Variables.Write(0x404, -1); read(world);
            if (bindings.Field.Variables.Read(0x404, false) != value) throw new Exception($"fe c0 did not copy Battling result {value:x}.");
            copied++;
        }
        Console.WriteLine($"XENO_TYPED_BATTLING_RESULT_PASS fraction_cases={fractions} result_cases={results} result_register_reads={copied}");
    }
}
