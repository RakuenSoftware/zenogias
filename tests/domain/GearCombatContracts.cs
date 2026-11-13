using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>Native Gear attack levels, Deathblow input, fuel and Charge against retail routine results.</summary>
internal static class GearCombatContracts
{
    /// <summary>The route qualifier's Gear command policy: only ordinary button edges, chosen from visible state.</summary>
    internal static int Policy(BattleEncounter encounter)
    {
        var state=encounter.State;var selection=state.Selection;var actor=state[state.Cycle.Slot];var pilot=actor.Character;long fuel=pilot.Gear.Fuel;var table=encounter.GearAttacks;
        if(selection.Stage is BattleSelectionStage.Targeting or BattleSelectionStage.List)return 0x20;
        var controls=state.Controls;int opening=0;
        for(int tier=Math.Min(state.GearTurnLevel,3);tier>=1 && opening==0 && table.Length==15;tier--)
            for(int strength=3;strength>=1;strength--)
            {
                int record=3+(tier-1)*3+strength-1;
                if((pilot.Abilities2&(0x8000>>record))!=0 && table[record].Installed && fuel>=table[tier-1].Fuel+table[record].Fuel){opening=tier;break;}
            }
        if(controls.AttackPage)
        {
            if(state.GearStep!=0)
            {
                for(int strength=3;strength>=1;strength--){int record=encounter.GearRecord(strength);if(record>=0 && fuel>=table[record].Fuel)return strength==3?0x20:strength==2?0x10:0x80;}
                return 0x40;
            }
            if(opening!=0)return opening==3?0x20:opening==2?0x10:0x80;
            return fuel>=table[2].Fuel?0x20:fuel>=table[1].Fuel?0x10:fuel>=table[0].Fuel?0x80:0x40;
        }
        BattleParticipant? enemy=null;for(int slot=3;slot<BattleState.SlotCount;slot++)if(state[slot].Filled && state[slot].Hp>0 && state[slot].Mounted){enemy=state[slot];break;}
        if(pilot.Id==3 && enemy!=null && (enemy.Character.Gear.Status7c&0x10)==0 && encounter.TechniqueAvailable(0))return controls.TechniqueCommand?0x20:controls.AttackCommand?0x1000:0x2000;
        if(fuel<table[0].Fuel+table[3].Fuel)return controls.GuardCommand?0x20:controls.AttackCommand?0x8000:0x2000;
        return controls.AttackCommand?0x20:0x2000;
    }
    public static void Simulate(string argument)
    {
        var parts=argument.Split('|');using var save=JsonDocument.Parse(File.ReadAllText(parts[0]));using var combat=JsonDocument.Parse(File.ReadAllText(parts[1]));int runs=int.Parse(parts[2]),wins=0;
        for(int run=0;run<runs;run++)
        {
            var world=XenoWorld.ReadSave(save.RootElement);world.RandomSeed=unchecked(world.RandomSeed+(uint)run*2654435761u);
            var encounter=new BattleEncounter(world,combat.RootElement,new(new XenogearsCombatRules()));var state=encounter.State;
            long enemyHp=state[3].Hp;var dealt=new long[3];var taken=new long[3];var actions=new int[3];int enemyActions=0,smiles=0,charges=0,deathblows=0;long[] before=[state[0].Hp,state[1].Hp];bool released=true;
            for(int tick=0;tick<400000 && state.Phase is not (BattlePhase.Victory or BattlePhase.Defeat);tick++)
            {
                if(encounter.PlayerCanAct)
                {
                    if(!released){encounter.SetButtons(0);released=true;}
                    else
                    {
                        int slot=state.Cycle.Slot,menu=state.Controls.Menu,buttons=Policy(encounter);long fuel=state[slot].Character.Gear.Fuel;
                        encounter.SetButtons(buttons);released=false;
                        if(menu is 3 or 0x12 && buttons==0x20)charges++;
                    }
                }
                var advanced=encounter.AdvanceTick();if(!advanced.Succeeded)throw new Exception(advanced.Error);
                var drawing=state.Queue.Playback;
                if(drawing.AwaitingPlayback)
                {
                    if(drawing.Current.Kind==BattleActionKind.Attack)
                    {
                        int owner=state.Queue.Actor!.Slot;
                        if(owner<3){actions[owner]++;if(drawing.Current.DamageRecord is >=3 and <12)deathblows++;if(drawing.Current.DamageRecord==21 && state.Queue.Actor.Character.Id==3)smiles++;long now=state[3].Hp;dealt[owner]+=enemyHp-now;enemyHp=now;}
                        else
                        {
                            enemyActions++;
                            if(parts.Length>3)Console.WriteLine($"  enemy record={drawing.Current.DamageRecord} target={drawing.Current.Target} fei={before[0]-state[0].Hp}/{state[0].Hp} bart={before[1]-state[1].Hp}/{state[1].Hp} type={drawing.Current.Impact[drawing.Current.Target].Type} smile={(state[3].Character.Gear.Status7c&0x10)!=0} enemy_hp={state[3].Hp}");
                            for(int slot=0;slot<2;slot++){taken[slot]+=before[slot]-state[slot].Hp;before[slot]=state[slot].Hp;}
                        }
                    }
                    if(!encounter.CompletePlayback(drawing.Requested))throw new Exception("Simulation playback receipt failed.");
                }
            }
            if(state.Phase==BattlePhase.Victory)wins++;
            Console.WriteLine($"XENO_GEAR_SIMULATION run={run} result={state.Phase} enemy_hp={state[3].Hp} fei_hp={state[0].Hp} bart_hp={state[1].Hp} fei_fuel={state[0].Character.Gear.Fuel} bart_fuel={state[1].Character.Gear.Fuel} bart_ep={state[1].Character.Ep} actions={actions[0]}/{actions[1]} dealt={dealt[0]}/{dealt[1]} deathblows={deathblows} smiles={smiles} charges={charges} enemy_actions={enemyActions} taken={taken[0]}/{taken[1]}");
            world.EndBattle();
        }
        Console.WriteLine($"XENO_GEAR_SIMULATION_SUMMARY runs={runs} victories={wins}");
    }
    /// <summary>Native party window rows against retail 800742a0 draws.</summary>
    public static void RunHud(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));var root=fixture.RootElement;
        int[] columns=root.GetProperty("columns").EnumerateArray().Select(static value=>value.GetInt32()).ToArray(),offsets=root.GetProperty("offsets").EnumerateArray().Select(static value=>value.GetInt32()).ToArray();
        var glyphs=new PartyWindowGlyph[27];int cases=0,drawn=0;
        foreach(var test in root.GetProperty("cases").EnumerateArray())
        {
            int count=0,slot=test.GetProperty("slot").GetInt32();
            if(!GearPartyWindow.Append(glyphs,ref count,columns,offsets,test.GetProperty("size").GetInt32()-1,slot,test.GetProperty("hp").GetInt64(),test.GetProperty("max_hp").GetInt64(),test.GetProperty("fuel").GetInt64()))throw new Exception("Native party window rejected a retail case: "+test);
            var expected=test.GetProperty("glyphs").EnumerateArray().Select(static row=>new PartyWindowGlyph(row[0].GetInt32(),row[1].GetInt32(),row[2].GetInt32(),row[3].GetInt32())).OrderBy(static glyph=>glyph.Y).ThenBy(static glyph=>glyph.X).ToArray();
            var native=glyphs.AsSpan(0,count).ToArray().OrderBy(static glyph=>glyph.Y).ThenBy(static glyph=>glyph.X).ToArray();
            if(!expected.SequenceEqual(native))throw new Exception($"Native party window differs from retail 800742a0: {test} native=[{string.Join(",",native)}]");
            cases++;drawn+=count;
        }
        Console.WriteLine($"XENO_NATIVE_GEAR_HUD_PASS cases={cases} glyphs={drawn}");
    }
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));var root=fixture.RootElement;var characters=root.GetProperty("characters");
        int inputs=0,steps=0,entries=0,charges=0;long bytes=0;
        XenoWorld Campaign(int feiLearned,int bartLearned,out CharacterState fei,out CharacterState bart)
        {
            var world=new XenoWorld();
            fei=CharacterState.ReadDisc(0,characters.GetProperty("0"));fei.Mounted=true;fei.Gear.Id=0;fei.Abilities2=feiLearned;
            bart=CharacterState.ReadDisc(3,characters.GetProperty("3"));bart.Mounted=true;bart.Gear.Id=4;bart.Abilities2=bartLearned;
            world.Roster.AddInactive(fei);world.Roster.AddInactive(bart);world.Roster.SetActive(new[]{0,3});foreach(var fielded in world.Roster.Active)fielded.Available=true;return world;
        }
        foreach(var test in root.GetProperty("entries").EnumerateArray())
        {
            int slot=test.GetProperty("slot").GetInt32(),learned=test.GetProperty("learned").GetInt32();
            var world=Campaign(slot==0?learned:0,slot==1?learned:0,out var fei,out var bart);var gear=(slot==0?fei:bart).Gear;var source=test.GetProperty("gear");
            gear.Armour=source.GetProperty("armour").GetInt32();gear.ArmourBonus=source.GetProperty("armour_bonus").GetInt32();gear.EtherDefence=source.GetProperty("ether_defence").GetInt32();gear.EtherDefenceBonus=source.GetProperty("ether_defence_bonus").GetInt32();
            gear.AccuracyBonus=source.GetProperty("accuracy_bonus").GetInt32();gear.PowerBonus=source.GetProperty("power_bonus").GetInt32();gear.FrameAttribute9c=source.GetProperty("frame_attribute9c").GetInt32();gear.FrameAttribute9e=source.GetProperty("frame_attribute9e").GetInt32();gear.FrameAttribute9f=source.GetProperty("frame_attribute9f").GetInt32();
            gear.Attribute54=source.GetProperty("attribute54").GetInt32();gear.Attribute56=source.GetProperty("attribute56").GetInt32();gear.PowerScale=source.GetProperty("power_scale").GetInt32();
            gear.Attribute74=source.GetProperty("attribute74").GetInt32();gear.Agility=source.GetProperty("agility").GetInt32();gear.Attribute4e=source.GetProperty("attribute4e").GetInt32();gear.WeightPenalty=source.GetProperty("weight_penalty").GetInt32();
            var encounter=new BattleEncounter(world,root.GetProperty("encounter"),new(new XenogearsCombatRules()));var actor=encounter.State[slot];
            string name=test.GetProperty("name").GetString()!;
            if(actor.AttackLevel!=test.GetProperty("level").GetInt32() || actor.MaxAttackLevel!=test.GetProperty("maximum").GetInt32())throw new Exception("Native attack-level entry differs from retail 80097d5c: "+name);
            if(XenogearsCombatRules.GearArmour(actor)!=test.GetProperty("armour").GetInt32() || XenogearsCombatRules.GearEtherDefence(actor)!=test.GetProperty("ether_defence").GetInt32() || XenogearsCombatRules.GearGrazeGuard(actor)!=test.GetProperty("graze_guard").GetInt32() || XenogearsCombatRules.GearAim(actor)!=test.GetProperty("aim").GetInt32() || XenogearsCombatRules.GearEtherAmplifier(actor)!=test.GetProperty("amplifier").GetInt32() || XenogearsCombatRules.GearPowerScale(actor)!=test.GetProperty("power_scale").GetInt32() || XenogearsCombatRules.GearAgility(actor)!=test.GetProperty("agility").GetInt32())
                throw new Exception("Native folded Gear part bonuses differ from retail 80097d5c: "+name);
            world.EndBattle();entries++;
        }
        BattleEncounter? active=null;XenoWorld? campaign=null;int feiKey=-1,bartKey=-1;
        BattleEncounter Encounter(int slot,int learned)
        {
            int feiLearned=slot==0?learned:0,bartLearned=slot==1?learned:0x1000;
            if(active!=null && feiKey==feiLearned && bartKey==bartLearned)return active;
            campaign?.EndBattle();campaign=Campaign(feiLearned,bartLearned,out _,out _);feiKey=feiLearned;bartKey=bartLearned;
            active=new BattleEncounter(campaign,root.GetProperty("encounter"),new(new XenogearsCombatRules()));return active;
        }
        void Begin(BattleEncounter encounter,int slot,int level,int fuel,int disabled)
        {
            var state=encounter.State;var actor=state[slot];var pilot=actor.Character;
            state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=slot;state.Cycle.Requested=checked(state.Cycle.Completed+1);
            state.Queue.Requested=state.Queue.Completed=state.Queue.Running;state.PlayerPlan.Clear();state.Selection.Stage=BattleSelectionStage.Idle;
            state.RemainingAp=pilot.ApPerTurn;state.Chain=0;state.FormationCommitted=false;state.GearStep=0;state.GearTier=-1;state.GearTurnLevel=level;
            actor.AttackLevel=level;actor.HyperGauge=0;pilot.Gear.Fuel=fuel;pilot.CommandsEnabled=disabled;pilot.EntityFlags&=~1;pilot.Status7c=0;pilot.Gear.Status7c=0;pilot.Gear.Hp=pilot.Gear.MaxHp;actor.Position=actor.Home;
            var enemy=state[3].Character;enemy.Gear.Hp=enemy.Gear.MaxHp=99999;enemy.Status7c=0;enemy.Gear.Status7c=0;enemy.EntityFlags&=~1;
            state.Controls.Menu=5;state.Controls.Ready=true;state.Controls.Buttons=0;state.Controls.TurnSeen=state.Cycle.Requested;state.SelectedTarget=3;
        }
        foreach(var test in root.GetProperty("cases").EnumerateArray())
        {
            int slot=test.GetProperty("slot").GetInt32(),learned=test.GetProperty("learned").GetInt32();string name=test.GetProperty("name").GetString()!;
            var encounter=Encounter(slot,learned);var state=encounter.State;var actor=state[slot];
            if(actor.MaxAttackLevel!=test.GetProperty("maximum").GetInt32())throw new Exception("Native attack-level ceiling differs: "+name);
            Begin(encounter,slot,test.GetProperty("level").GetInt32(),test.GetProperty("fuel").GetInt32(),test.GetProperty("disabled").GetInt32());
            bool ended=false;
            foreach(var step in test.GetProperty("steps").EnumerateArray())
            {
                if(ended)throw new Exception("Retail continued a turn the native encounter closed: "+name);
                int input=step.GetProperty("input").GetInt32(),buttons=input switch{0=>0x40,1=>0x80,2=>0x10,_=>0x20},record=-1;
                long before=GC.GetAllocatedBytesForCurrentThread();
                encounter.SetButtons(0);encounter.SetButtons(buttons);
                for(int tick=0;tick<64;tick++)
                {
                    if(state.Cycle.Completed==state.Cycle.Requested){ended=true;break;}
                    if(state.Queue.Requested==state.Queue.Completed && !state.Queue.Playback.AwaitingPlayback)break;
                    var advanced=encounter.AdvanceTick();if(!advanced.Succeeded)throw new Exception(name+": "+advanced.Error);
                    var drawing=state.Queue.Playback;
                    if(drawing.AwaitingPlayback)
                    {
                        if(drawing.Current.Kind==BattleActionKind.Attack)record=drawing.Current.DamageRecord;
                        if(!encounter.CompletePlayback(drawing.Requested))throw new Exception("Gear playback receipt failed: "+name);
                    }
                }
                bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if(state.Cycle.Completed==state.Cycle.Requested)ended=true;
                int menu=step.GetProperty("menu").GetInt32()==0x19?5:1;
                if(record!=step.GetProperty("record").GetInt32() || actor.Character.Gear.Fuel!=step.GetProperty("fuel").GetInt64() || actor.AttackLevel!=step.GetProperty("level").GetInt32() || actor.HyperGauge!=step.GetProperty("gauge").GetInt32() || ended!=step.GetProperty("ended").GetBoolean() || state.Controls.Menu!=menu)
                    throw new Exception($"Native Gear attack input differs from retail 80083948: {name} step={steps} record={record} fuel={actor.Character.Gear.Fuel} level={actor.AttackLevel} gauge={actor.HyperGauge} ended={ended} menu={state.Controls.Menu}; expected {step}.");
                steps++;
            }
            inputs++;
        }
        foreach(var test in root.GetProperty("charges").EnumerateArray())
        {
            int slot=test.GetProperty("slot").GetInt32();string name=test.GetProperty("name").GetString()!;
            var encounter=Encounter(slot,0x1ff0);var state=encounter.State;var actor=state[slot];var pilot=actor.Character;
            Begin(encounter,slot,test.GetProperty("level").GetInt32(),test.GetProperty("fuel").GetInt32(),0);
            pilot.Gear.MaxFuel=test.GetProperty("capacity").GetInt64();pilot.Status7c=test.GetProperty("status7c").GetInt32();pilot.Gear.Status82=test.GetProperty("gear_status82").GetInt32();pilot.Gear.Status7c=test.GetProperty("gear_status7c").GetInt32();
            state.Controls.Menu=3;long before=GC.GetAllocatedBytesForCurrentThread();
            encounter.SetButtons(0);bool accepted=encounter.SetButtons(0x20);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;var expected=test.GetProperty("expected");
            if(!accepted || pilot.Gear.Fuel!=expected.GetProperty("fuel").GetInt64() || (pilot.EntityFlags&0x7f)!=expected.GetProperty("entity_flags").GetInt32() || actor.AttackLevel!=expected.GetProperty("level").GetInt32() || pilot.Status7c!=expected.GetProperty("status7c").GetInt32() || pilot.Gear.Status7c!=expected.GetProperty("gear_status7c").GetInt32() || (state.Cycle.Completed==state.Cycle.Requested)!=(expected.GetProperty("done").GetInt32()!=0))
                throw new Exception($"Native Charge differs from retail 80082d4c: {name} fuel={pilot.Gear.Fuel} flags={pilot.EntityFlags} status={pilot.Status7c:x}/{pilot.Gear.Status7c:x}.");
            pilot.Gear.MaxFuel=1200;pilot.Gear.Status82=0;charges++;
        }
        int drains=0,drained=0;
        foreach(var test in root.GetProperty("drains").EnumerateArray())
        {
            // Retail 80085b58 at each turn end: 8009ada0 result 10 applied by 80085618, with its hit number.
            int slot=test.GetProperty("slot").GetInt32();string name=test.GetProperty("name").GetString()!;
            var encounter=Encounter(slot,0x1ff0);var state=encounter.State;var actor=state[slot];var pilot=actor.Character;
            Begin(encounter,slot,0,test.GetProperty("fuel").GetInt32(),0);
            pilot.Gear.MaxFuel=test.GetProperty("capacity").GetInt64();pilot.Status7c=test.GetProperty("status7c").GetInt32();pilot.Gear.Status7c=test.GetProperty("gear_status7c").GetInt32();pilot.Gear.Status80=test.GetProperty("gear_status80").GetInt32();
            long serial=state.Displays[slot].Serial;state.Cycle.Stage=TurnStage.Finish;
            var result=encounter.Commands.ExecuteImmediate(encounter.World,new CombatCommand(CombatOperation.AdvanceTurn));var expected=test.GetProperty("expected");long amount=expected.GetProperty("amount").GetInt64();
            bool shown=state.Displays[slot].Serial!=serial && state.Displays[slot].Active && state.Displays[slot].Kind==10 && state.Displays[slot].Amount==amount;
            if(!result.Succeeded || pilot.Gear.Fuel!=expected.GetProperty("fuel").GetInt64() || shown!=(amount!=0))
                throw new Exception($"Native turn-end fuel differs from retail 8009ada0/80085618: {name} fuel={pilot.Gear.Fuel} shown={shown} {result.Error}; expected {expected}.");
            if(amount!=0)drained++;
            pilot.Status7c=0;pilot.Gear.Status7c=0;pilot.Gear.Status80=0;pilot.Gear.MaxFuel=1200;state.Cycle.Stage=TurnStage.Active;drains++;
        }
        campaign?.EndBattle();
        if(bytes!=0)throw new Exception("Native Gear attack input allocated managed memory: "+bytes);
        Console.WriteLine($"XENO_NATIVE_GEAR_COMBAT_PASS inputs={inputs} steps={steps} entries={entries} charges={charges} drains={drains} drained={drained} runtime_bytes={bytes}");
    }
}
