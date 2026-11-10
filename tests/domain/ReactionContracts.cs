using System;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>
/// Party attack inputs publish the enemy target's reaction inputs and run its reaction between the evaluation and
/// the commit (retail 80087af0; tests/validate_enemy_reactions.py executes it). The compiled reaction programs
/// themselves are checked against 80079ab0 by that oracle; these contracts own the scheduling around them.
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
        battle[3].SetEnemy(setup.Enemy);battle[4].SetEnemy(setup.Second);battle.Formations[8]=new() { Count=2,MemberMask=3 };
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
        battle[0].CurrentTarget=4;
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
        Console.WriteLine("XENO_REACTION_CONTRACTS_PASS order=evaluate,publish,react,commit miss_before_commit=1 ends_turn=1 stale_return_cleared=1 queued_after_attack=1 owner=enemy dead_gate=1 technique_publish_after_commit=1 descriptor_element=1");
    }
}
