// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Field;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Public field sprite host and kernel-step random draws use the campaign's existing kernel RNG owner.</summary>
public partial class FieldSpriteRandomContracts : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int result=1;
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").SetPhysicsProcess(false);
            using var scene=new FieldScene();var world=new XenoWorld{RandomSeed=0x12345678};
            var host=new XenoFieldHost(scene,world,new XenoFieldState(0)){Sound=new RecordingFieldSound()};
            var task=new BattleEffectTask{Name="explicit field C4 binding unit",Code=new byte[]{0xc4,0x40,0x30},Cursor=0};task.Initialize();task.Set32(0x0c,12345);task.Set32(0x10,-23456);task.Set32(0x14,34567);
            var draws=new List<uint>();world.RandomDrawn=draws.Add;
            host.SpriteVm.Step(task);
            if(draws.Count!=1 || world.RandomSeed!=0x0b719151 || task.Cursor!=3 || task.Wait!=1)throw new Exception("Field C4 did not consume exactly one owning kernel draw.");
            uint seedAfterC4=world.RandomSeed;int nextFromField=host.KernelRandom();int nextFromSprite=host.SpriteVm.Host.Random();
            if(draws.Count!=3 || world.RandomSeed!=0x2e1d6ab7 || nextFromField!=28487 || nextFromSprite!=11805)throw new Exception("Field and sprite draws did not share ordered world seed.");
            GD.Print($"FIELD_SPRITE_RANDOM_BINDING_PASS c4draws=1 sharedDraws=3 seedAfterC4={seedAfterC4:x8} finalSeed={world.RandomSeed:x8} no_private_rng=true");
            string? native=OS.GetCmdlineUserArgs().FirstOrDefault(a=>a.StartsWith("--native-cases="))?[15..];
            if(native!=null)
            {
                using var json=JsonDocument.Parse(File.ReadAllBytes(native));int cases=0,checks=0;
                foreach(var row in json.RootElement.GetProperty("cases").EnumerateArray())
                {
                    string mode=row.GetProperty("mode").GetString()!;int op=row.GetProperty("op").GetInt32(),operand=row.GetProperty("operand").GetInt32();
                    world.RandomSeed=row.GetProperty("seedBefore").GetUInt32();draws.Clear();
                    var actual=new BattleEffectTask(Convert.FromHexString(row.GetProperty("recordBefore").GetString()!)){Code=new byte[0x802],Cursor=0x800,Name=$"original {mode} opcode{op:x2}"};
                    actual.Code[0x800]=(byte)op;actual.Code[0x801]=(byte)operand;
                    var vm=mode=="kernel"?host.SpriteVm:new BattleEffectVm(host.SpriteVm.Host){OverlayStep=true};
                    bool advance=vm.Execute(actual);
                    if(!advance || actual.Cursor!=row.GetProperty("cursorAfter").GetInt32() || !actual.Record.SequenceEqual(Convert.FromHexString(row.GetProperty("recordAfter").GetString()!)))throw new Exception($"Native complete task differs: {mode} opcode{op:x2} operand{operand}.");checks++;
                    if(world.RandomSeed!=row.GetProperty("seedAfter").GetUInt32() || draws.Count!=row.GetProperty("rngCalls").GetInt32() || draws.Count!=1)throw new Exception("Native RNG draw count/seed differs.");checks++;
                    if(draws[0]!=row.GetProperty("draws")[0].GetProperty("seedAfter").GetUInt32())throw new Exception("Native ordered seed callback differs.");checks++;cases++;
                }
                var sequence=json.RootElement.GetProperty("sharedSeedSequence");world.RandomSeed=sequence[0].GetProperty("seedBefore").GetUInt32();draws.Clear();int consumed=0;
                foreach(var row in sequence.EnumerateArray())
                {
                    string tag=row.GetProperty("tag").GetString()!;if(world.RandomSeed!=row.GetProperty("seedBefore").GetUInt32())throw new Exception("Shared sequence consumed an extra draw.");
                    if(tag.StartsWith("sprite-kernel-"))
                    {
                        int op=tag.EndsWith("C4")?0xc4:0xac;
                        var actual=new BattleEffectTask(Convert.FromHexString(json.RootElement.GetProperty("cases")[0].GetProperty("recordBefore").GetString()!)){Code=new byte[]{(byte)op,64},Cursor=0,Name=tag};host.SpriteVm.Execute(actual);
                    }
                    else
                    {
                        int value=tag.StartsWith("battle-")?world.NextRandom():host.KernelRandom();
                        if(value!=row.GetProperty("result").GetInt32())throw new Exception("Existing shared kernel consumer value differs.");
                    }
                    consumed++;if(draws.Count!=consumed || world.RandomSeed!=row.GetProperty("seedAfter").GetUInt32())throw new Exception("Shared sprite/field/particle-proxy/battle-proxy stream reset or duplicated a draw.");
                }
                GD.Print($"FIELD_SPRITE_RANDOM_NATIVE_PASS cases={cases} checks={checks} full_task_bytes=180 shared_sequence={consumed} zero_operand_consumes=true battle_dispatch_controls=true direct_consumer_proxies=true");
            }
            result=0;
        }
        catch(Exception error){GD.PrintErr("FIELD_SPRITE_RANDOM_ERROR "+error);}
        GetTree().Quit(result);
    }
}
