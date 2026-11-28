// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>The Gear command panel (80089af8), its latch (8009a2d4) and the cockpit decoration (80088b80) against the
/// primitives retail 80074ab8 adds (tests/validate_gear_command_panel.py).</summary>
internal static class GearCommandPanelContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));var root=fixture.RootElement;
        int latches=0;
        foreach(var test in root.GetProperty("latch").EnumerateArray())
        {
            int I(string name)=>test.GetProperty(name).GetInt32();
            if(!GearCommandPanel.Latch(out var values,I("slot"),I("status7c"),I("status80"),I("fuel"),I("max_fuel"),I("engine_output"),I("power_scale"),I("power_trait0"),I("power_trait2"),I("command_loadout"),I("agility"),I("defence_loss"),test.GetProperty("hp").GetUInt32(),test.GetProperty("max_hp").GetUInt32(),I("hyper_gauge"),test.GetProperty("advanced").GetBoolean(),I("pilot_level"),I("gear_id"),I("attack_level")))
                throw new Exception("Native panel latch rejected a retail case: "+test);
            var expected=new GearPanelValues(I("status_icons"),I("booster")!=0,I("level"),I("offence"),I("chance"),I("loss_out"),I("agility_out"));
            if(values!=expected)throw new Exception($"Native panel latch differs from retail 8009a2d4: {test} native={values}");
            // Bit 4000h of Gear +80h is the mode-4 entry (8009a6cc; unconverted, pilot level 50), not the Booster.
            var (status80,status84)=XenogearsCombatRules.EmptyTankBooster(I("fuel"),I("status80"),I("status84"));
            if((status80&~0x4000,status84)!=(I("status80_out")&~0x4000,I("status84_out")))throw new Exception("Native turn-setup Booster differs from retail 8009a5ec: "+test);
            latches++;
        }
        Console.WriteLine($"XENO_NATIVE_GEAR_PANEL_LATCH_PASS cases={latches}");

        var output=new CockpitGlyph[GearCockpit.Capacity];var fuel=new PartyWindowGlyph[GearFuelLine.Capacity];int cases=0,drawn=0;
        foreach(var test in root.GetProperty("panel").EnumerateArray())
        {
            int I(string name)=>test.GetProperty(name).GetInt32();
            var values=new GearPanelValues(I("status_icons"),I("booster")!=0,I("level"),I("offence"),I("chance"),I("defence_loss"),I("agility"));
            if(!GearCommandPanel.TryBuild(values,out var panel))throw new Exception("Native panel rejected a retail case: "+test);
            int fuelCount=0;if(!GearFuelLine.Append(fuel,ref fuelCount,I("fuel"),I("max_fuel")))throw new Exception("Native fuel line rejected a retail case: "+test);
            int frame=0;
            foreach(var expected in test.GetProperty("frames").EnumerateArray())
            {
                int count=0;
                if(!GearCockpit.Append(output,ref count,expected.GetProperty("panel").GetInt32()!=0,expected.GetProperty("decorated").GetInt32()!=0,panel,fuel.AsSpan(0,fuelCount),null))throw new Exception("Native cockpit frame failed: "+test);
                Compare(expected,output.AsSpan(0,count),$"panel {values} frame {frame}");
                drawn+=count;frame++;
            }
            cases++;
        }
        Console.WriteLine($"XENO_NATIVE_GEAR_COMMAND_PANEL_PASS cases={cases} glyphs={drawn}");

        int runs=0,frames=0,initial=0;drawn=0;
        foreach(var run in root.GetProperty("decoration").EnumerateArray())
        {
            // The decoration's own generator (not XenoWorld.RandomSeed) starts at the run's seed; retail's 8005a1fc must follow it.
            uint start=run.GetProperty("seed").GetUInt32();var decoration=new GearCockpitDecoration(start);decoration.BeginTurn();int frame=0;
            if(start==GearCockpitDecoration.InitialSeed)initial++;
            foreach(var expected in run.GetProperty("frames").EnumerateArray())
            {
                if(expected.GetProperty("turn").GetBoolean())decoration.BeginTurn();
                bool decorated=expected.GetProperty("decorated").GetInt32()!=0;
                if(decorated)decoration.Update();
                int count=0;
                if(!GearCockpit.Append(output,ref count,false,decorated,null,default,decoration))throw new Exception("Native decoration frame failed.");
                Compare(expected,output.AsSpan(0,count),$"decoration seed {run.GetProperty("seed")} frame {frame}");
                if(decoration.Seed!=expected.GetProperty("seed").GetUInt32())throw new Exception($"Native decoration seed differs from retail 80088b80 at seed {run.GetProperty("seed")} frame {frame}: {decoration.Seed:x8} != {expected.GetProperty("seed").GetUInt32():x8}");
                drawn+=count;frame++;frames++;
            }
            runs++;
        }
        if(initial==0)throw new Exception("The decoration fixture has no run from the decoration's own initial seed.");
        Console.WriteLine($"XENO_NATIVE_GEAR_COCKPIT_DECORATION_PASS runs={runs} frames={frames} glyphs={drawn} own_seed={GearCockpitDecoration.InitialSeed}");
    }

    private static void Compare(JsonElement expected,ReadOnlySpan<CockpitGlyph> native,string label)
    {
        var retail=expected.GetProperty("glyphs").EnumerateArray().Select(static row=>new CockpitGlyph(row[0].GetInt32(),row[1].GetInt32(),row[2].GetInt32(),row[3].GetInt32())).ToArray();
        if(!retail.AsSpan().SequenceEqual(native))throw new Exception($"Native cockpit differs from retail 80074ab8 ({label}): retail=[{string.Join(",",retail)}] native=[{string.Join(",",native.ToArray())}]");
    }
}
