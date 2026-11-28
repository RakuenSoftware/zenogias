// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Numerics;
using System.Text.Json;
using Xeno.Combat;

namespace Xeno.Tests;

internal static class DamageDisplayContracts
{
    private static int Word(float engine)=>(int)Math.Round(engine*64*65536);
    public static void Run(JsonElement source)
    {
        int cases=0,samples=0,gates=0;
        foreach (var test in source.GetProperty("cases").EnumerateArray())
        {
            var origin=test.GetProperty("origin");bool mirrored=test.GetProperty("mirrored").GetBoolean();
            // The sprite record's place words (16.16 retail units) from the engine units the cases give.
            var position=new HitBody(Word(origin[0].GetSingle()),Word(-origin[1].GetSingle()),Word(origin[2].GetSingle()),mirrored);
            var displays=new BattleDamageDisplays();
            if (!displays.Begin(3,test.GetProperty("kind").GetInt32(),test.GetProperty("amount").GetInt32(),position,driver:false)) throw new Exception("A source popup was rejected.");
            long firstSerial=displays[3].Serial;int tick=0;
            foreach (var expected in test.GetProperty("samples").EnumerateArray())
            {
                if (test.TryGetProperty("restart",out var restart) && tick==restart.GetProperty("tick").GetInt32())
                {
                    displays.Begin(3,restart.GetProperty("type").GetInt32(),restart.GetProperty("amount").GetInt32(),position,driver:false);
                    if (displays.Cancel(3,firstSerial)) throw new Exception("An old popup cancelled its replacement.");
                }
                else if (tick>0) displays.AdvanceTick();
                ref readonly var popup=ref displays[3];var point=expected.GetProperty("position");var color=expected.GetProperty("color");
                if (Vector3.Distance(new(popup.X/65536f/64f,-popup.Y/65536f/64f,popup.Z/65536f/64f),new(point[0].GetSingle(),point[1].GetSingle(),point[2].GetSingle()))>1e-3f || popup.Red!=color[0].GetInt32() || popup.Green!=color[1].GetInt32() || popup.Blue!=color[2].GetInt32() || ((popup.Code&2)!=0?.5f:1f)!=expected.GetProperty("opacity").GetSingle() || popup.Active!=expected.GetProperty("visible").GetBoolean()) throw new Exception($"Native popup differs from original at {test.GetProperty("name").GetString()} tick {tick}.");
                samples++;tick++;
            }
            if (displays.ActiveMask!=0) throw new Exception("An original popup failed to retire.");cases++;
        }
        Span<int> party=stackalloc int[3];
        foreach (var test in source.GetProperty("gate_cases").EnumerateArray())
        {
            var world=new XenoWorld();var packets=test.GetProperty("packets");int count=0;
            for (int slot=0;slot<3;slot++) if (packets[slot].GetProperty("filled").GetBoolean()) { world.Roster.AddInactive(new(slot));party[count++]=slot; }
            world.Roster.SetActive(party[..count]);foreach(var fielded in world.Roster.Active)fielded.Available=true;var battle=world.BeginBattle();
            for (int slot=0;slot<11;slot++)
            {
                var packet=packets[slot];if (slot>=3 && packet.GetProperty("filled").GetBoolean()) battle[slot].SetEnemy(new(20+slot));
                battle.Damage[slot]=new() { Type=packet.GetProperty("kind").GetInt32(),Amount=packet.GetProperty("amount").GetInt32() };
            }
            int expected=0;foreach (var slot in test.GetProperty("emitted").EnumerateArray()) expected|=1<<slot.GetInt32();
            int emitted=battle.Displays.Dispatch(battle,test.GetProperty("attacker").GetInt32(),battle.Damage,static _=>new HitBody(0,0,0,false),driver:false);
            if (emitted!=expected) throw new Exception("Native popup admission differs from original dispatch: "+test.GetProperty("name").GetString());
            for (int slot=0;slot<11;slot++)
            {
                long consumed=(emitted&(1<<slot))!=0?65535:battle.Damage[slot].Amount;
                if (consumed!=packets[slot].GetProperty("consumed").GetInt32()) throw new Exception("Native popup receipt differs from original packet consumption.");
                if (battle.Damage[slot].Amount!=packets[slot].GetProperty("amount").GetInt32()) throw new Exception("Presentation changed the published hit result.");
            }
            world.EndBattle();gates++;
        }
        var measured=new BattleDamageDisplays();long bytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<10000;repeat++)
            {
                if (!measured.Begin(3,repeat%12,123,new HitBody(0,0,0,(repeat&1)!=0),driver:false)) throw new Exception("Repeated popup failed.");
                for (int tick=0;tick<65;tick++) measured.AdvanceTick();
                if (measured.ActiveMask!=0) throw new Exception("Repeated popup did not retire.");
            }
            bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (bytes!=0) throw new Exception("Native damage popups allocated "+bytes+" bytes.");
        Console.WriteLine($"XENO_NATIVE_DAMAGE_DISPLAYS_PASS cases={cases} samples={samples} source_dispatch_cases={gates} runtime_bytes={bytes} lifetimes=10000 source_hz=60 source_motion=1 source_colors=1 replacement_receipts=1 immutable_hit_results=1 runtime_graphs=0");
    }
}
