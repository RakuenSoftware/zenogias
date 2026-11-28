// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>The Special Options modal against retail 8008cfb8 / 8008cde4 sessions, 80097d5c costs and 8009e278 results.</summary>
internal static class GearSpecialOptionContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));var root=fixture.RootElement;
        var disable=root.GetProperty("disable").EnumerateArray().Select(static value=>value.GetInt32()).ToArray();
        int cases=0,events=0;
        foreach(var test in root.GetProperty("cases").EnumerateArray())
        {
            int slot=test.GetProperty("slot").GetInt32(),learned=test.GetProperty("learned").GetInt32(),commands=test.GetProperty("disabled").GetInt32(),gear=test.GetProperty("gear").GetInt32(),fuel=test.GetProperty("fuel").GetInt32();
            var records=test.GetProperty("records").EnumerateArray().Select(static row=>(Descriptor:row[0].GetInt32(),Cost:row[1].GetInt32())).ToArray();
            var answers=new Queue<int>(test.GetProperty("answers").EnumerateArray().Select(static value=>value.GetInt32()));
            var log=new List<string>();var entries=new int[4];var costs=new int[4];
            for(int option=0;option<4;option++)
            {
                bool listed=GearSpecialOptions.Listed(learned,commands,disable[option],option);
                entries[option]=listed?GearSpecialOptions.Entry(gear,option):255;costs[option]=listed?records[option].Cost:0;
            }
            int cursor=0,last=-1,result=0,state=0,executing=0;var selection=new BattleSelection{Stage=BattleSelectionStage.List};
            foreach(var input in test.GetProperty("inputs").EnumerateArray())
            {
                if(cursor!=last){if(GearSpecialOptions.Listed(learned,commands,disable[cursor],cursor))log.Add($"help,{cursor}");last=cursor;}
                selection.AdvanceTick();log.Add($"cursor,{0xe0+selection.Pointer},{GearSpecialOptions.CursorX},{GearSpecialOptions.CursorY+GearSpecialOptions.RowHeight*cursor}");
                int code=input.GetInt32();
                if(code is 1 or 3){cursor=GearSpecialOptions.Move(cursor,code);continue;}
                if(code==5)break;
                if(code!=4)continue;
                if(!GearSpecialOptions.Accepts(fuel,records[cursor].Cost,GearSpecialOptions.Listed(learned,commands,disable[cursor],cursor))){log.Add($"sound,{GearSpecialOptions.RefusedSound}");continue;}
                executing=1;log.Add($"target,{records[cursor].Descriptor},{slot}");
                if(answers.Count>0 && answers.Dequeue()==1){fuel=(fuel-records[cursor].Cost)&0xffff;result=1;state=GearSpecialOptions.StateBase+cursor;break;}
                executing=0;
            }
            var expected=test.GetProperty("events").EnumerateArray().Select(static row=>string.Join(",",row.EnumerateArray().Select(static value=>value.ValueKind==JsonValueKind.String?value.GetString():value.GetInt32().ToString()))).ToArray();
            var listedExpected=test.GetProperty("listed");
            bool same=expected.SequenceEqual(log) && result==test.GetProperty("result").GetInt32() && fuel==test.GetProperty("fuel_after").GetInt32() && executing==test.GetProperty("executing").GetInt32()
                && (result==0 || state==test.GetProperty("option_state").GetInt32())
                && entries.SequenceEqual(listedExpected[0].EnumerateArray().Select(static value=>value.GetInt32())) && costs.SequenceEqual(listedExpected[1].EnumerateArray().Select(static value=>value.GetInt32()));
            if(!same)throw new Exception($"Special Options differ from retail 8008cfb8: {test}\nnative=[{string.Join(" ",log)}] result={result} fuel={fuel} state={state:x} entries=[{string.Join(",",entries)}] costs=[{string.Join(",",costs)}]");
            cases++;events+=log.Count;
        }
        int costCases=0;
        foreach(var test in root.GetProperty("costs").EnumerateArray())
        {
            const int sentinel=-1;int stored=GearSpecialOptions.FrameRepairCost(test.GetProperty("max_hp").GetInt64(),test.GetProperty("special_options").GetInt32(),test.GetProperty("gear").GetInt32(),sentinel);
            var expected=test.GetProperty("cost");
            if(expected.ValueKind==JsonValueKind.Null?stored!=sentinel:stored!=expected.GetInt32())throw new Exception($"Fix Frame HP cost differs from retail 80097d5c: {test} native={stored}");
            costCases++;
        }
        int repairs=0;
        foreach(var test in root.GetProperty("repairs").EnumerateArray())
        {
            uint amount=GearSpecialOptions.FrameRepairAmount(test.GetProperty("special_options").GetInt32(),test.GetProperty("max_hp").GetInt64());
            if(test.GetProperty("type").GetInt32()!=2 || amount!=test.GetProperty("amount").GetUInt32())throw new Exception($"Fix Frame HP result differs from retail 8009e278: {test} native={amount}");
            repairs++;
        }
        Console.WriteLine($"XENO_NATIVE_GEAR_SPECIAL_OPTIONS_PASS cases={cases} events={events} costs={costCases} repairs={repairs}");
    }
}
