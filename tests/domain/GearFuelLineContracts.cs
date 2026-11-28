// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>The Gear command panel's fuel line against retail 800898f0 glyph draws.</summary>
internal static class GearFuelLineContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));
        var glyphs=new PartyWindowGlyph[GearFuelLine.Capacity];int cases=0,drawn=0;
        foreach(var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            int count=0;
            if(!GearFuelLine.Append(glyphs,ref count,test.GetProperty("fuel").GetInt64(),test.GetProperty("max_fuel").GetInt64()))throw new Exception("Native fuel line rejected a retail case: "+test);
            var expected=test.GetProperty("glyphs").EnumerateArray().Select(static row=>new PartyWindowGlyph(row[0].GetInt32(),row[1].GetInt32(),row[2].GetInt32(),0)).ToArray();
            if(!expected.SequenceEqual(glyphs.AsSpan(0,count).ToArray()))throw new Exception($"Native fuel line differs from retail 800898f0: {test} native=[{string.Join(",",glyphs.AsSpan(0,count).ToArray())}]");
            cases++;drawn+=count;
        }
        Console.WriteLine($"XENO_NATIVE_GEAR_FUEL_LINE_PASS cases={cases} glyphs={drawn}");
    }
}
