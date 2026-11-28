// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>
/// Party attack inputs publish the enemy target's reaction inputs and run its reaction between the evaluation and
/// the commit (retail 80087af0). The reaction programs run in the one AI interpreter from the disc's enemy files
/// (tests/battlevm retail AI cases); these contracts own the scheduling around them.
/// </summary>
internal static class ReactionContracts
{
    private sealed class Setup
    {
        public XenoWorld World=new();
        public BattleState Battle=null!;
        public CharacterState Fei=null!,Enemy=null!,Second=null!;
        public CommandExecutor<XenoWorld,CombatCommand> Executor=new(new XenogearsCombatRules());
        public AttackProfile[] Profiles=null!;
        public Func<XenoWorld,CommandResult>?[] Reactions=new Func<XenoWorld,CommandResult>?[BattleState.SlotCount];
        public int Calls;
        public long SeenHp;public int SeenType;
    }

    private static Setup Create()
    {
        var setup=new Setup();var world=setup.World;
        setup.Fei=new CharacterState(0) { Hp=100,MaxHp=100,Attack=21,Hit=85,LearningRate=2,LearningModifier=1,Status8c=0x3000 };
        world.Roster.AddInactive(setup.Fei);world.Roster.SetActive(new[] { 0 });foreach(var fielded in world.Roster.Active)fielded.Available=true;
        var battle=setup.Battle=world.BeginBattle();
        setup.Enemy=new CharacterState(20) { Hp=40,MaxHp=100,Defence=11,Armour=3,Evade=10 };setup.Second=new CharacterState(21) { Hp=40,MaxHp=100,Defence=11,Armour=3,Evade=10 };
        battle[3].SetEnemy(setup.Enemy);battle[4].SetEnemy(setup.Second);battle[3].ReactionProgram=battle[4].ReactionProgram=true;battle.Formations[8]=new() { Count=2,MemberMask=3 };
        var profile=new AttackProfile { Records=new CommandStep<XenoWorld,CombatCommand>[][][] { new CommandStep<XenoWorld,CombatCommand>[11][] },Descriptors=[0x05000210u] };
        for(int slot=3;slot<5;slot++)
            profile.Records[0][slot]=[new(new CombatCommand(CombatOperation.Physical,battle[0],battle[slot],Power:5,Party:true)),new(new CombatCommand(CombatOperation.PostAttack,battle[0],battle[slot],Party:true,Distinct:true))];
        setup.Profiles=[profile];
        return setup;
    }

    private static CommandResult Calculate(Setup setup,BattleProgram program,int mask,BattleActionKind kind=BattleActionKind.Attack)
    {
        var battle=setup.Battle;var queue=battle.Queue;var world=setup.World;
        battle.Queue.ExpectedActor=battle[0];queue.ExpectedProgram=program;queue.Requested++;
        battle.PlayerPlan.Add(new(kind,TargetMask:mask));
        var begin=setup.Executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.BeginSequence,battle[0]));
        if(!begin.Succeeded)return begin;
        var result=setup.Executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.CalculatePlan,battle[0],Targets:new[] { battle[3],battle[4] },Profiles:setup.Profiles,Reactions:setup.Reactions));
        // Play the prepared sequence out so the next request starts from an idle queue.
        while(setup.Executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence)).Succeeded && queue.Playback.Phase==SequencePhase.Playing)queue.Playback.Acknowledge(queue.Playback.Requested);
        setup.Executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.FinishSequence));
        return result;
    }

    // The installed reaction flow ends by publishing ready_slot/ready_program (battle_assets.py on_end).
    private static CommandResult Finish(XenoWorld world,int slot)
    {
        var ai=world.Battle!.Decisions;ai.ReactionSlot=-1;ai.ReadySlot=slot;ai.ReadyProgram=BattleProgram.Reaction;return CommandResult.Success;
    }

    /// <summary>80078e24 (context 7): the actor takes the first masked slot's 170h entity, type and program flags; the
    /// queued record names the source.</summary>
    private static void CopyEnemy()
    {
        var setup=Create();var battle=setup.Battle;var world=setup.World;var queue=battle.Queue;
        battle[3].EnemyType=2;battle[4].EnemyType=5;battle[3].ReactionProgram=true;battle[4].ReactionProgram=false;battle[4].EndTurnProgram=true;
        setup.Second.Hp=77;setup.Second.Status7c=0x10;setup.Second.Gear.Status80=0x40;setup.Second.StatusTimers[3]=9;battle[4].GearDefenceLoss=12;
        queue.ExpectedActor=battle[3];queue.ExpectedProgram=BattleProgram.Turn;queue.Requested++;
        battle.Decisions.Plan.Add(new(BattleActionKind.CopyEnemy,TargetMask:(1<<4)|(1<<6)));
        if(!setup.Executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.BeginSequence,battle[3])).Succeeded)throw new Exception("The CopyEnemy sequence did not begin.");
        var result=setup.Executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.CalculatePlan,battle[3],Targets:new[] { battle[0] },Profiles:setup.Profiles));
        var copied=queue.Playback.Preparation[0];
        if(!result.Succeeded || copied.Target!=4)throw new Exception($"CopyEnemy did not name its source: {result.Error}");
        if(setup.Enemy.Hp!=77 || setup.Enemy.Id!=20 || setup.Enemy.Status7c!=0x10 || setup.Enemy.Gear.Status80!=0x40 || setup.Enemy.StatusTimers[3]!=9 || ReferenceEquals(setup.Enemy.Gear,setup.Second.Gear))throw new Exception("CopyEnemy did not copy the source's entity record.");
        if(battle[3].EnemyType!=5 || battle[3].ReactionProgram || !battle[3].EndTurnProgram || battle[3].GearDefenceLoss!=12)throw new Exception("CopyEnemy did not copy the source's programs and flags.");
        Console.WriteLine("XENO_COPY_ENEMY_CONTRACT_PASS source=first_masked entity=170h type=1 flags=1");
    }

    public static void Run()
    {
        // 1. Inputs, the uncommitted packet and the reaction order (80087e54..80087eac).
        var setup=Create();var battle=setup.Battle;
        battle.DefeatedMask=1<<3;battle[0].CurrentTarget=3;
        var memory=battle.Decisions.Enemies[0];
        setup.Reactions[3]=world=>
        {
            setup.Calls++;setup.SeenHp=setup.Enemy.Hp;setup.SeenType=world.Battle!.Damage[3].Type;
            var input=world.Battle.Decisions.Enemies[0];
            if(input.Words[7]!=1 || input.Bytes[9]!=0x10 || input.Bytes[10]!=0x02 || input.Bytes[11]!=0x03 || input.Bytes[12]!=0x05 || input.Bytes[13]!=0 || input.Bytes[14]!=0)throw new Exception("The reaction ran before its inputs were published.");
            return Finish(world,3);
        };
        var result=Calculate(setup,BattleProgram.PlayerAttack,1<<3);
        if(!result.Succeeded)throw new Exception(result.Error);
        if(setup.Calls!=1 || setup.SeenHp!=40 || setup.SeenType!=0 || setup.Enemy.Hp!=29)throw new Exception($"The reaction did not run between evaluation and commit: calls={setup.Calls} hp={setup.SeenHp}->{setup.Enemy.Hp} packet={setup.SeenType}.");
        if(battle.Decisions.ReactionEndsTurn || battle.Decisions.ReadyProgram!=BattleProgram.None)throw new Exception("A reaction without opcode 62 ended the turn or left its plan pending.");
        if(battle.Decisions.Enemies[1].Words[7]!=0)throw new Exception("An enemy that was not the target received inputs.");
        // 2. Opcode 69 before the commit turns the attack into a miss; nothing reaches the enemy's HP.
        setup=Create();battle=setup.Battle;battle[0].CurrentTarget=3;
        setup.Reactions[3]=world=>{ world.Battle!.Damage[3].Amount=0;world.Battle.Damage[3].Type=4;return Finish(world,3); };
        battle.PlayerPlan.Clear();
        var queue=battle.Queue;
        queue.ExpectedActor=battle[0];queue.ExpectedProgram=BattleProgram.PlayerAttack;queue.Requested++;battle.PlayerPlan.Add(new(BattleActionKind.Attack,TargetMask:1<<3));
        setup.Executor.ExecuteImmediate(setup.World,new CombatCommand(CombatOperation.BeginSequence,battle[0]));
        result=setup.Executor.ExecuteImmediate(setup.World,new CombatCommand(CombatOperation.CalculatePlan,battle[0],Targets:new[] { battle[3],battle[4] },Profiles:setup.Profiles,Reactions:setup.Reactions));
        if(!result.Succeeded || setup.Enemy.Hp!=40 || queue.Playback.Preparation[0].Impact[3].Type!=4 || queue.Playback.Preparation[0].Impact[3].Amount!=0)throw new Exception("A reaction's miss did not replace the uncommitted packet.");
        // 3. Opcode 62 ends the turn; its queued delay follows the attack, owned by the enemy (800793f0).
        setup=Create();battle=setup.Battle;battle[0].CurrentTarget=3;queue=battle.Queue;
        setup.Reactions[3]=world=>
        {
            var ai=world.Battle!.Decisions;ai.Plan.Clear();ai.Plan.Add(new(BattleActionKind.Delay,Delay:0));ai.Plan.Add(new(BattleActionKind.ShowName,Name:9));ai.ReactionEndsTurn=true;return Finish(world,3);
        };
        queue.ExpectedActor=battle[0];queue.ExpectedProgram=BattleProgram.PlayerAttack;queue.Requested++;battle.PlayerPlan.Add(new(BattleActionKind.Attack,TargetMask:1<<3));
        setup.Executor.ExecuteImmediate(setup.World,new CombatCommand(CombatOperation.BeginSequence,battle[0]));
        result=setup.Executor.ExecuteImmediate(setup.World,new CombatCommand(CombatOperation.CalculatePlan,battle[0],Targets:new[] { battle[3],battle[4] },Profiles:setup.Profiles,Reactions:setup.Reactions));
        var prepared=queue.Playback.Preparation;
        if(!result.Succeeded || prepared.Length!=3 || prepared[0].Kind!=BattleActionKind.Attack || prepared[0].Owner!=0 || prepared[1].Kind!=BattleActionKind.Delay || prepared[1].Owner!=4 || prepared[2].Kind!=BattleActionKind.ShowName || prepared[2].Owner!=4)
            throw new Exception("The reaction's queued actions do not follow the attack under the enemy's ownership.");
        if(!battle.Decisions.ReactionEndsTurn || battle.Decisions.Plan.Count!=0)throw new Exception("Opcode 62 did not end the attacker's turn.");
        // The next input against a target without a reaction starts with the flag clear.
        while(setup.Executor.ExecuteImmediate(setup.World,new CombatCommand(CombatOperation.AdvanceSequence)).Succeeded && queue.Playback.Phase==SequencePhase.Playing)queue.Playback.Acknowledge(queue.Playback.Requested);
        setup.Executor.ExecuteImmediate(setup.World,new CombatCommand(CombatOperation.FinishSequence));
        battle[0].CurrentTarget=4;battle[4].ReactionProgram=false;
        if(!Calculate(setup,BattleProgram.PlayerAttack,1<<4).Succeeded || battle.Decisions.ReactionEndsTurn)throw new Exception("A stale reaction return ended a later input's turn.");
        if(battle.Decisions.Enemies[1].Words[7]!=1 || battle.Decisions.Enemies[1].Bytes[9]!=0x10)throw new Exception("An enemy without a reaction program did not receive its end-of-turn inputs.");
        // 4. 80079af0: a dead target (+7c 8000) runs its reaction only with +34 bit 800.
        setup=Create();battle=setup.Battle;battle[0].CurrentTarget=3;
        setup.Reactions[3]=world=>{ setup.Calls++;return Finish(world,3); };
        setup.Enemy.Status7c=0x8000;
        if(!Calculate(setup,BattleProgram.PlayerAttack,1<<3).Succeeded || setup.Calls!=0 || battle.Decisions.Enemies[0].Words[7]!=1)throw new Exception("A dead target ran its reaction or lost its inputs.");
        setup.Enemy.Status34=0x800;
        if(!Calculate(setup,BattleProgram.PlayerAttack,1<<3).Succeeded || setup.Calls!=1)throw new Exception("A dead target with +34 bit 800 skipped its reaction.");
        // 5. Techniques publish after the commit to every masked enemy and run no reaction (8008b088).
        setup=Create();battle=setup.Battle;battle[0].CurrentTarget=3;setup.Enemy.Hp=5;
        setup.Reactions[3]=setup.Reactions[4]=world=>{ setup.Calls++;return Finish(world,3); };
        if(!Calculate(setup,BattleProgram.PlayerTechnique,(1<<3)|(1<<4)).Succeeded || setup.Calls!=0)throw new Exception("A technique ran an enemy reaction.");
        for(int enemy=0;enemy<2;enemy++)
        {
            var published=battle.Decisions.Enemies[enemy];
            if(published.Words[7]!=1 || published.Bytes[9]!=0x10 || published.Bytes[11]!=0x03 || published.Bytes[14]!=1)throw new Exception("A technique did not publish committed inputs with the defeated current target.");
        }
        CopyEnemy();
        Console.WriteLine("XENO_REACTION_CONTRACTS_PASS order=evaluate,publish,react,commit miss_before_commit=1 ends_turn=1 stale_return_cleared=1 queued_after_attack=1 owner=enemy dead_gate=1 technique_publish_after_commit=1 descriptor_element=1");
    }

    /// <summary>
    /// Field 199's formation 5 as the disc loads it (Vargas, enemy set 3 type 5; --reaction-encounter=<disc1.bin>) played through the native turn cycle with player
    /// commands and exact playback receipts. Retail reaction (program 2): byte9 0x10 -> byte3 0x80, 0x40 -> byte3 0xff,
    /// otherwise byte4 + 1; the end-turn program (3) then counter-attacks byte4 times and clears bytes 3 and 4.
    /// Fei's basic records publish byte9 0x80, so each of three one-AP inputs adds one counter-attack.
    /// </summary>
    /// <summary>Field 199's formation 5 from the disc image (BattleEncounterSource with Fei alone on foot) and enemy set
    /// 3's AI file; <paramref name="patch"/> may change the file's bytes before the encounter binds them.</summary>
    private static BattleEncounter Vargas(string image,XenoWorld world,out JsonDocument source,Func<byte[],byte[]>? patch=null)
    {
        using var disc=Xeno.Disc.XenoDisc.OpenImage(image);
        var fei=new CharacterState(0){Hp=9999,MaxHp=9999,Attack=21,Hit=85,Agility=12,ApPerTurn=3};fei.Gear.Id=-1;
        world.Roster.AddInactive(fei);world.Roster.SetActive(new[]{0});foreach(var fielded in world.Roster.Active)fielded.Available=true;
        var encounters=Xeno.Disc.FieldArchive.Load(disc,199).Encounters;
        var row=new Xeno.Disc.BattleFormation(Xeno.Disc.BattleArenaSource.Formation(encounters,5));
        source=Xeno.Disc.BattleEncounterSource.Build(disc,199,encounters,5,BattleEncounter.LiveFighters(world,false));
        byte[] file=(byte[])disc.DirectoryFile(Xeno.Disc.BattleSource.EnemyDirectory,row.EnemySet*2).Clone();
        if(row.EnemySet!=3)throw new Exception($"Field 199 formation 5 names enemy set {row.EnemySet}, not Vargas's 3.");
        return new BattleEncounter(world,source.RootElement,new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules()),new EnemyAiScript(patch==null?file:patch(file)));
    }
    public static void RunEncounter(string image)
    {
        var world=new XenoWorld();var encounter=Vargas(image,world,out var source);using var _=source;var state=encounter.State;
        if(state[3].EnemyType!=5 || !state[3].EndTurnProgram)throw new Exception("The 199:5 package lost Vargas or his end-turn program.");
        state[3].Character.Hp=state[3].Character.MaxHp=30000;
        int inputs=0,counters=0,reactions=0;long seen=0;bool done=false;var memory=state.Decisions.Enemies[0];
        for(int tick=0;tick<200000 && !done;tick++)
        {
            var result=encounter.AdvanceTick();if(!result.Succeeded)throw new Exception(result.Error);
            var playback=state.Queue.Playback;
            if(playback.AwaitingPlayback)
            {
                if(seen!=playback.Requested)
                {
                    seen=playback.Requested;ref readonly var action=ref playback.Current;
                    if(Environment.GetEnvironmentVariable("XENO_REACTION_TRACE")=="1")Console.WriteLine($"TRACE {state.Queue.Program} actor={state.Queue.Actor!.Slot} {action.Kind} rec={action.DamageRecord} ap={state.RemainingAp} b4={memory.Bytes[4]} b3={memory.Bytes[3]} stage={state.Cycle.Stage}");
                    if(action.Kind==BattleActionKind.Attack && state.Queue.Program==BattleProgram.EndTurn && state.Queue.Actor!.Slot==3)counters++;
                    if(action.Kind==BattleActionKind.Attack && state.Queue.Program==BattleProgram.PlayerAttack)
                    {
                        reactions++;
                        if(memory.Words[7]!=1 || memory.Bytes[9]!=0x80 || memory.Bytes[4]!=reactions || memory.Bytes[3]!=0)throw new Exception($"Vargas's reaction did not count the input: word7={memory.Words[7]} byte9={memory.Bytes[9]} byte4={memory.Bytes[4]} inputs={reactions}.");
                    }
                }
                if(!encounter.CompletePlayback(playback.Requested))throw new Exception("A playback receipt was rejected.");
                continue;
            }
            if(encounter.PlayerCanAct)
            {
                // Fei's next turn: the first turn's three inputs and Vargas's end-turn program have played out.
                if(inputs==3){done=true;break;}
                if(!encounter.Attack(1,3))throw new Exception("Fei's one-AP input was rejected.");
                inputs++;
            }
            if(state.Phase==BattlePhase.Defeat || state.Phase==BattlePhase.Victory)throw new Exception("The encounter ended before the counter-attacks.");
        }
        if(inputs!=3 || reactions!=3 || counters!=3 || memory.Bytes[4]!=0 || memory.Bytes[3]!=0)throw new Exception($"Vargas did not counter once per input: inputs={inputs} reactions={reactions} counters={counters} byte3={memory.Bytes[3]} byte4={memory.Bytes[4]}.");
        Console.WriteLine($"XENO_REACTION_ENCOUNTER_PASS field={encounter.Field} formation={encounter.Formation} inputs={inputs} reactions={reactions} end_turn_counters={counters} exact_receipts=1");
        world.EndBattle();
    }

    /// <summary>The 199:5 encounter with Vargas's reaction (type 5, program 2: the table's +4 halfword) pointed at a program
    /// made for the contract, 80 00 00 00 62 00 00 00 fd: opcode 62 makes 80079ab0 return 1 and the on-foot caller 80081fac
    /// closes the attacker's turn (sets 18 and 45 run it; their battles do not install). The first input ends Fei's turn
    /// and returns her home.</summary>
    public static void RunEndingEncounter(string image)
    {
        var world=new XenoWorld();
        var encounter=Vargas(image,world,out var source,static file=>
        {
            int table=BitConverter.ToUInt16(file,5*2);byte[] code=[0x80,0,0,0, 0x62,0,0,0, 0xfd,0xff,0xff,0xff];
            var patched=new byte[file.Length+code.Length];file.CopyTo(patched,0);code.CopyTo(patched,file.Length);
            BitConverter.GetBytes((ushort)(file.Length-table)).CopyTo(patched,table+4);return patched;
        });using var _=source;var state=encounter.State;
        state[3].Character.Hp=state[3].Character.MaxHp=30000;
        int inputs=0,returns=0,remaining=-1;long seen=0,firstTurn=-1,laterTurn=-1;bool done=false;
        for(int tick=0;tick<200000 && !done;tick++)
        {
            var result=encounter.AdvanceTick();if(!result.Succeeded)throw new Exception(result.Error);
            var playback=state.Queue.Playback;
            if(playback.AwaitingPlayback)
            {
                if(seen!=playback.Requested)
                {
                    seen=playback.Requested;
                    if(playback.Current.Kind==BattleActionKind.Return && state.Queue.Program==BattleProgram.PlayerAttack){returns++;remaining=state.RemainingAp;}
                }
                if(!encounter.CompletePlayback(playback.Requested))throw new Exception("A playback receipt was rejected.");
                continue;
            }
            if(encounter.PlayerCanAct)
            {
                // Fei acts again: with AP 2 left this would still be the first turn had the reaction not closed it.
                if(inputs==1){laterTurn=state.Cycle.Requested;done=true;break;}
                if(!encounter.Attack(1,3))throw new Exception("Fei's one-AP input was rejected.");
                inputs++;firstTurn=state.Cycle.Requested;
            }
        }
        if(inputs!=1 || returns!=1 || remaining!=2 || laterTurn<=firstTurn)throw new Exception($"Opcode 62 did not end the on-foot turn: inputs={inputs} returns={returns} remaining_ap={remaining}.");
        Console.WriteLine($"XENO_REACTION_ENDS_TURN_PASS field={encounter.Field} formation={encounter.Formation} inputs={inputs} returned_with_ap={remaining} turn_closed=1");
        world.EndBattle();
    }
}
