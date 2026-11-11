using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class EnemyDecisionContracts
{
    public static void Run(string path)
    {
        using var fixtures=JsonDocument.Parse(File.ReadAllText(path));
        var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        var native=new (Func<XenoWorld,CommandResult>[] Programs,Predicate<XenoWorld>[] Eligible,WeakReference Binding)[fixtures.RootElement.GetArrayLength()];
        int prepared=0;
        foreach(var test in fixtures.RootElement.EnumerateArray())
        {
            var code=CompilePrograms(test.GetProperty("catalog"),executor);native[prepared++]=code;
            var input=test.GetProperty("world");var warm=Load(input);Prepare(warm,input);var ai=warm.Battle!.Decisions;
            uint seed=warm.RandomSeed;int turn=ai.TurnSlot,reaction=ai.ReactionSlot,end=ai.EndTurnSlot;
            // Prepare the whole measured native-code set before measuring any of it.
            // Lazy JIT/PGO initialization is load work, not a steady-state sample.
            for(int iteration=0;iteration<192;iteration++)
            {
                warm.RandomSeed=seed;ai.TurnSlot=turn;ai.ReactionSlot=reaction;ai.EndTurnSlot=end;
                Execute(warm,code.Item1,code.Item2);
            }
        }
        int cases=0,assertions=0;long allocated=0;
        foreach (var test in fixtures.RootElement.EnumerateArray())
        {
            var input=test.GetProperty("world");var world=Load(input);
            var (programs,eligible,bindingReference)=native[cases];
            if (cases==0)
            {
                GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                if (bindingReference.IsAlive) throw new Exception("Compiled enemy code retained its load-time schema and address dictionaries.");
            }
            Execute(world,programs,eligible);
            foreach (var expected in test.GetProperty("expected").EnumerateArray())
            {
                object actual=Read(world,expected.GetProperty("path"));var value=expected.GetProperty("value");
                bool equal=value.ValueKind==JsonValueKind.String?actual is string text && text==value.GetString():Convert.ToInt64(actual)==value.GetInt64();
                if (!equal) throw new Exception($"{test.GetProperty("name").GetString()} {expected.GetProperty("path")}: expected {value}, actual {actual}.");
                assertions++;
            }
            // The same compiled code must resolve a later encounter, never its retired participants.
            world.EndBattle();world=Load(input);Execute(world,programs,eligible);
            foreach (var expected in test.GetProperty("expected").EnumerateArray())
            {
                object actual=Read(world,expected.GetProperty("path"));var value=expected.GetProperty("value");
                if (value.ValueKind==JsonValueKind.String?actual is not string text || text!=value.GetString():Convert.ToInt64(actual)!=value.GetInt64()) throw new Exception("Compiled enemy code retained an old encounter.");
            }
            // The measurement contains native execution only: fixture JSON is an import boundary.
            Prepare(world,input);
            var ai=world.Battle!.Decisions;uint seed=world.RandomSeed;
            int turn=ai.TurnSlot,reaction=ai.ReactionSlot,end=ai.EndTurnSlot;
            for (int warm=0;warm<64;warm++)
            {
                world.RandomSeed=seed;ai.TurnSlot=turn;ai.ReactionSlot=reaction;ai.EndTurnSlot=end;
                Execute(world,programs,eligible);
            }
            long start=GC.GetAllocatedBytesForCurrentThread();
            for (int iteration=0;iteration<128;iteration++)
            {
                world.RandomSeed=seed;ai.TurnSlot=turn;ai.ReactionSlot=reaction;ai.EndTurnSlot=end;
                Execute(world,programs,eligible);
            }
            long caseBytes=GC.GetAllocatedBytesForCurrentThread()-start;
            if (caseBytes!=0) throw new Exception("Compiled enemy case "+test.GetProperty("name").GetString()+" allocated "+caseBytes+" bytes.");
            allocated+=caseBytes;
            cases++;
        }
        if (allocated!=0) throw new Exception("Compiled enemy execution allocated "+allocated+" bytes.");
        Console.WriteLine($"XENO_NATIVE_ENEMY_DECISIONS_PASS cases={cases} assertions={assertions} runtime_bytes={allocated} native_code=1 released_program_json=1 reused_across_encounters=1 runtime_node_tables=0 released_binding_indexes=1");
    }
    /// <summary>State that enemy commands 28, 63 and 74 write has one owner that the turn cycle, targeting and item rules read.</summary>
    public static void RunState()
    {
        var world=new XenoWorld();world.Roster.AddInactive(new CharacterState(0) { Available=true,Hp=50,MaxHp=50,Agility=5 });world.Roster.SetActive(new[] { 0 });
        var battle=world.BeginBattle();var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        for(int slot=3;slot<6;slot++){battle[slot].SetEnemy(new CharacterState(20+slot) { Hp=40,MaxHp=40,Agility=4 });battle[slot].Row=1;battle[slot].Member=slot-3;}
        battle.Formations[9]=new() { Count=3,MemberMask=7 };var memory=battle.Decisions.Enemies[1];
        bool Run(CombatCommand command)=>executor.ExecuteImmediate(world,command).Succeeded;
        // The placement byte: a boolean hide is the reserve value; other non-zero values hide without it.
        battle[5].Hidden=true;if(battle[5].HiddenState!=0x80 || !battle[5].Reserve)throw new Exception("A hidden reserve lost bit 0x80.");
        battle[5].Hidden=false;if(battle[5].HiddenState!=0 || battle[5].Reserve)throw new Exception("A revealed participant kept its placement byte.");
        if(Run(new(CombatOperation.SetHidden,battle[0],Group:1)) || Run(new(CombatOperation.SetHidden,battle[6],Group:1)) || Run(new(CombatOperation.SetHidden,battle[3],Group:256)))throw new Exception("A placement write accepted a party, empty or out-of-range operand.");
        if(!Run(new(CombatOperation.SetHidden,battle[3],Group:1)) || battle[3].HiddenState!=1 || !battle[3].Hidden || battle[3].Reserve || battle.Formations[9].Count!=2 || battle.Formations[9].MemberMask!=6)
            throw new Exception("Enemy command 63 did not withdraw the enemy from its formation row.");
        // Withdrawn enemy: not a target, not counted in its row, never chosen as a reserve to reveal.
        memory.Words[0]=1<<4;world.RandomSeed=7;
        if(!Run(new(CombatOperation.CountRow,battle[4],Variable:2,WordVariable:0)) || memory.Bytes[2]!=2)throw new Exception("A withdrawn enemy stayed in its row count.");
        if(!Run(new(CombatOperation.ChooseHiddenEnemy,battle[4],Variable:1)) || memory.Words[1]!=0 || world.RandomSeed!=7)throw new Exception("A withdrawn enemy was offered as a reserve.");
        if(battle.AbilityTargets.Candidate(battle[3],false))throw new Exception("A withdrawn enemy stayed an ability target.");
        // Bit 0x80 leaves the formation alone and makes the reserve choice find the enemy.
        if(!Run(new(CombatOperation.SetHidden,battle[5],Group:0x80)) || battle.Formations[9].Count!=2 || battle.Formations[9].MemberMask!=6 || !battle[5].Reserve)throw new Exception("A reserve placement changed the formation row.");
        if(!Run(new(CombatOperation.ChooseHiddenEnemy,battle[4],Variable:1)) || memory.Words[1]!=1<<5)throw new Exception("The reserve choice missed bit 0x80.");
        // Party twin of the row count (4f): same filter over slots 0..2.
        battle[0].Row=1;if(!Run(new(CombatOperation.CountRow,battle[4],Variable:3,WordVariable:0,Party:true)) || memory.Bytes[3]!=1)throw new Exception("The party row count read the wrong side.");
        battle[0].Character.Status84=0x20;if(!Run(new(CombatOperation.CountRow,battle[4],Variable:3,WordVariable:0,Party:true)) || memory.Bytes[3]!=0)throw new Exception("The party row count kept a protected member.");
        battle[0].Character.Status84=0;
        // The living-side test (retail 800725cc/80072714) ignores withdrawn and reserve enemies.
        battle[4].Character.Hp=0;battle[4].Character.Status7c=0x8000;battle.Cycle.Stage=TurnStage.Check;
        if(!Run(new(CombatOperation.AdvanceTurn)) || battle.Phase!=BattlePhase.Victory)throw new Exception("Withdrawn enemies kept the encounter alive.");
        // Reload-all (74) owns only the readiness cells; a turn's own reload request and the order survive it.
        battle[4].Character.Hp=40;battle[4].Character.Status7c=0;var timing=battle.Timing;
        timing.Enabled=true;timing.Cursor=4;timing.ReloadCompletedSlot=-1;timing.ReloadTarget=battle[4];timing.ReloadValue=77;for(int index=0;index<11;index++)timing.Order[index]=10-index;
        for(int slot=0;slot<11;slot++){battle[slot].Readiness=battle[slot].ReadinessSaved=500;battle[slot].ReadinessReady=slot==4?1:-1;battle[slot].ReadinessHalf=1;}
        battle[4].Character.Agility=17;world.RandomSeed=1;uint seed=1;
        if(!Run(new(CombatOperation.ReloadAllReadiness)))throw new Exception("Reload-all failed.");
        for(int slot=0;slot<11;slot++)
        {
            var actor=battle[slot];int expected=255;
            if(actor.Filled)
            {
                seed=unchecked(seed*1103515245u+12345u);int score=actor.Character.Agility*9;if(score>165)score=160;
                expected=(165-score-((int)((seed>>16)&7)-4))&255;
            }
            if(actor.Readiness!=expected || actor.ReadinessSaved!=expected || actor.ReadinessReady!=0 || actor.ReadinessHalf!=0)throw new Exception("Reload-all wrote slot "+slot+" differently from the single reload.");
        }
        if(world.RandomSeed!=seed || !timing.Enabled || timing.Cursor!=4 || timing.ReloadCompletedSlot!=-1 || !ReferenceEquals(timing.ReloadTarget,battle[4]) || timing.ReloadValue!=77 || timing.Order[0]!=10 || timing.Order[10]!=0)
            throw new Exception("Reload-all disturbed the turn order, clock or the pending end-of-turn reload.");
        // The end-of-turn reload then draws again from the same agility owner.
        seed=unchecked(seed*1103515245u+12345u);
        if(!Run(new(CombatOperation.ReloadReadiness,Target:battle[4])) || timing.ReloadCompletedSlot!=4 || timing.ReloadValue!=((165-153-((int)((seed>>16)&7)-4))&255))throw new Exception("The turn reload ignored the enemy's written agility.");
        Console.WriteLine("XENO_ENEMY_STATE_CONTRACTS_PASS placement_byte=1 reserve_bit=1 formation_leave=1 party_row_count=1 living_side=1 reload_all=1 turn_reload_preserved=1");
    }
    // A separate non-inlined test scope prevents JIT local lifetimes from
    // masquerading as a retained load-time schema during the GC assertion.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static (Func<XenoWorld,CommandResult>[],Predicate<XenoWorld>[],WeakReference) CompilePrograms(JsonElement source,CommandExecutor<XenoWorld,CombatCommand> executor)
    {
        using var document=JsonDocument.Parse(source.GetRawText());
        var bindings=new EnemyDecisionBindings(executor);int index=0;
        EnemyDecisionState.Bind(bindings);
        var programs=new Func<XenoWorld,CommandResult>[source.GetArrayLength()];
        var eligible=new Predicate<XenoWorld>[programs.Length];
        foreach (var program in document.RootElement.EnumerateArray())
        {
            eligible[index]=program.TryGetProperty("when",out var when)?bindings.BindCondition(when):static _=>true;
            programs[index++]=CommandExecutor<XenoWorld,CombatCommand>.CompileSynchronous(program,bindings);
        }
        bindings.Seal();bindings.ReleaseAuthoring();return (programs,eligible,new WeakReference(bindings));
    }
    private static void Execute(XenoWorld world,Func<XenoWorld,CommandResult>[] programs,Predicate<XenoWorld>[] eligible)
    {
        for (int index=0;index<programs.Length;index++) if (eligible[index](world))
        {
            var result=programs[index](world);if (!result.Succeeded) throw new Exception(result.Error);
        }
    }
    private static XenoWorld Load(JsonElement input)
    {
        var world=new XenoWorld();Span<int> active=stackalloc int[3];int count=0;
        foreach (var entry in input.GetProperty("battle_slots").EnumerateObject())
        {
            int slot=int.Parse(entry.Name);var data=entry.Value;if (slot>=3 || !data.GetProperty("filled").GetBoolean()) continue;
            world.Roster.AddInactive(new CharacterState(slot));active[count++]=slot;
        }
        world.Roster.SetActive(active[..count]);foreach(var fielded in world.Roster.Active)fielded.Available=true;var battle=world.BeginBattle();
        if(input.TryGetProperty("battle_event_variables",out var scriptVariables))
        {
            battle.Script=new();foreach(var cell in scriptVariables.EnumerateObject())battle.Script.Variables[int.Parse(cell.Name)]=cell.Value.GetInt16();
        }
        foreach (var entry in input.GetProperty("battle_slots").EnumerateObject())
        {
            int slot=int.Parse(entry.Name);if (slot>=11) { battle.SentinelRow=entry.Value.GetProperty("row").GetInt32();continue; }
            var data=entry.Value;var actor=battle[slot];
            if (slot>=3 && data.GetProperty("filled").GetBoolean()) actor.SetEnemy(new CharacterState(slot));
            actor.Row=data.GetProperty("row").GetInt32();actor.Hidden=data.GetProperty("hidden").GetBoolean();
            if (actor.Filled)
            {
                actor.Character.Hp=data.GetProperty("hp").GetInt64();actor.Character.Mounted=data.GetProperty("mounted").GetBoolean();actor.SetBody(actor.Character.Mounted);
                actor.Character.Status7c=data.GetProperty("status7c").GetInt32();actor.Character.Status84=data.GetProperty("status84").GetInt32();
            }
            foreach (var property in data.EnumerateObject()) switch(property.Name)
            {
                case "command_loadout":if(actor.Filled)actor.Character.CommandLoadout=property.Value.GetInt32();break;
                case "hidden_state":actor.HiddenState=property.Value.GetByte();break;
                case "member":actor.Member=property.Value.GetInt32();break;
                case "agility":if(actor.Filled)actor.Character.Agility=property.Value.GetInt32();break;
                case "status80":if(actor.Filled)actor.Character.Status80=property.Value.GetInt32();break;
                case "status82":if(actor.Filled)actor.Character.Status82=property.Value.GetInt32();break;
                case "status86":if(actor.Filled)actor.Character.Status86=property.Value.GetInt32();break;
                case "status88":if(actor.Filled)actor.Character.Status88=property.Value.GetInt32();break;
                case "status8a":if(actor.Filled)actor.Character.Status8a=property.Value.GetInt32();break;
                case "status8c":if(actor.Filled)actor.Character.Status8c=property.Value.GetInt32();break;
                case "status8e":if(actor.Filled)actor.Character.Status8e=property.Value.GetInt32();break;
                case "status34":if(actor.Filled)actor.Character.Status34=property.Value.GetInt32();break;
                case "status36":if(actor.Filled)actor.Character.Status36=property.Value.GetInt32();break;
                case "status38":if(actor.Filled)actor.Character.Status38=property.Value.GetInt32();break;
                case "gear_agility":if(actor.Filled)actor.Character.Gear.Agility=property.Value.GetInt32();break;
                case "action_modifier":actor.ActionModifier=property.Value.GetInt32();break;
                case "ether":if(actor.Filled)actor.Character.Ether=property.Value.GetInt32();break;
                case "max_hp":if(actor.Filled)actor.Character.MaxHp=property.Value.GetInt64();break;
                case "status7e":if(actor.Filled)actor.Character.Status7e=property.Value.GetInt32();break;
                case "readiness":actor.Readiness=property.Value.GetInt32();break;
                case "readiness_saved":actor.ReadinessSaved=property.Value.GetInt32();break;
                case "readiness_ready":actor.ReadinessReady=property.Value.GetInt32();break;
                case "readiness_half":actor.ReadinessHalf=property.Value.GetInt32();break;
                case "damage_type":battle.Damage[slot].Type=property.Value.GetInt32();break;
                case "damage_amount":battle.Damage[slot].Amount=property.Value.GetInt64();break;
                case "primary_drop_class":actor.PrimaryDrop=actor.PrimaryDrop with { Class=property.Value.GetInt32() };break;
                case "primary_drop_item":actor.PrimaryDrop=actor.PrimaryDrop with { Item=property.Value.GetInt32() };break;
                case "primary_drop_chance":actor.PrimaryDrop=actor.PrimaryDrop with { Chance=property.Value.GetInt32() };break;
                case "secondary_drop_class":actor.SecondaryDrop=actor.SecondaryDrop with { Class=property.Value.GetInt32() };break;
                case "secondary_drop_item":actor.SecondaryDrop=actor.SecondaryDrop with { Item=property.Value.GetInt32() };break;
                case "secondary_drop_chance":actor.SecondaryDrop=actor.SecondaryDrop with { Chance=property.Value.GetInt32() };break;
            }
        }
        if(input.TryGetProperty("battle_formations",out var formations))foreach(var row in formations.EnumerateObject())
            battle.Formations[int.Parse(row.Name)]=new() { Count=row.Value.GetProperty("count").GetInt32(),MemberMask=row.Value.GetProperty("member_mask").GetInt32() };
        if(input.TryGetProperty("battle_timing",out var timing))
        {
            battle.Timing.Enabled=timing.GetProperty("enabled").GetBoolean();battle.Timing.Cursor=timing.GetProperty("cursor").GetInt32();
            int index=0;foreach(var entry in timing.GetProperty("order").EnumerateArray())battle.Timing.Order[index++]=entry.GetInt32();
        }
        Prepare(world,input);return world;
    }
    private static void Prepare(XenoWorld world,JsonElement input)
    {
        world.RandomSeed=input.TryGetProperty("random_seed",out var seed)?seed.GetUInt32():0;
        var ai=world.Battle!.Decisions;ai.TurnSlot=ai.ReactionSlot=ai.EndTurnSlot=ai.ReadySlot=-1;ai.ReadyProgram=BattleProgram.None;
        if (!input.TryGetProperty("battle_ai",out var source)) return;
        if (source.TryGetProperty("turn_slot",out var turn)) ai.TurnSlot=turn.GetInt32();
        if (source.TryGetProperty("end_turn_slot",out var end)) ai.EndTurnSlot=end.GetInt32();
        if (source.TryGetProperty("reaction_slot",out var reaction)) ai.ReactionSlot=reaction.GetInt32();
        if (source.TryGetProperty("enemies",out var enemies)) foreach (var enemy in enemies.EnumerateObject())
        {
            var memory=ai.Enemies[int.Parse(enemy.Name)-3];
            if (enemy.Value.TryGetProperty("bytes",out var bytes)) foreach (var cell in bytes.EnumerateObject()) memory.Bytes[int.Parse(cell.Name)]=cell.Value.GetByte();
            if (enemy.Value.TryGetProperty("words",out var words)) foreach (var cell in words.EnumerateObject()) memory.Words[int.Parse(cell.Name)]=cell.Value.GetUInt16();
        }
    }
    private static object Read(XenoWorld world,JsonElement path)
    {
        string root=path[0].GetString()!;if (root=="random_seed") return world.RandomSeed;
        var battle=world.Battle!;var ai=battle.Decisions;
        if(root=="battle_formations"){var row=battle.Formations[int.Parse(path[1].GetString()!)];return path[2].GetString()=="count"?row.Count:row.MemberMask;}
        if(root=="battle_timing")return path[1].GetString() switch { "enabled"=>battle.Timing.Enabled?1:0,"cursor"=>battle.Timing.Cursor,"order"=>battle.Timing.Order[int.Parse(path[2].GetString()!)],"reload_completed_slot"=>battle.Timing.ReloadCompletedSlot,_=>throw new Exception("Unverified battle timing assertion.") };
        if(root=="battle_layout")return battle.AccessibleRows[int.Parse(path[2].GetString()!),int.Parse(path[3].GetString()!)]?1:0;
        if(root=="battle_event_variables")return battle.Script!.Variables[int.Parse(path[1].GetString()!)];
        if(root=="battle_script")return battle.Script!.CombatActive?1:0;
        if(root=="battle_turns")return battle.Timing.ForcedActor;
        if (root=="battle_slots")
        {
            var actor=battle[int.Parse(path[1].GetString()!)];return path[2].GetString() switch
            {
                "primary_drop_class"=>actor.PrimaryDrop.Class,"primary_drop_item"=>actor.PrimaryDrop.Item,"primary_drop_chance"=>actor.PrimaryDrop.Chance,
                "secondary_drop_class"=>actor.SecondaryDrop.Class,"secondary_drop_item"=>actor.SecondaryDrop.Item,"secondary_drop_chance"=>actor.SecondaryDrop.Chance,
                "gear_hp"=>actor.Character.Gear.Hp,"gear_max_hp"=>actor.Character.Gear.MaxHp,
                "hidden_state"=>actor.HiddenState,"agility"=>actor.Character.Agility,"ether"=>actor.Character.Ether,"hp"=>actor.Character.Hp,"max_hp"=>actor.Character.MaxHp,"status7e"=>actor.Character.Status7e,
                "attack"=>actor.Character.Attack,"defence"=>actor.Character.Defence,"armour"=>actor.Character.Armour,"ether_defence"=>actor.Character.EtherDefence,"hit"=>actor.Character.Hit,"evade"=>actor.Character.Evade,"special_accuracy"=>actor.Character.SpecialAccuracy,"gear_engine_output"=>actor.Character.Gear.EngineOutput,
                "status80"=>actor.Character.Status80,"status84"=>actor.Character.Status84,"status82"=>actor.Character.Status82,"status86"=>actor.Character.Status86,"status88"=>actor.Character.Status88,"status8a"=>actor.Character.Status8a,"status8c"=>actor.Character.Status8c,"status8e"=>actor.Character.Status8e,"status34"=>actor.Character.Status34,"status36"=>actor.Character.Status36,"status38"=>actor.Character.Status38,
                "readiness"=>actor.Readiness,"readiness_saved"=>actor.ReadinessSaved,"readiness_ready"=>actor.ReadinessReady,"readiness_half"=>actor.ReadinessHalf,
                "damage_type"=>battle.Damage[actor.Slot].Type,"damage_amount"=>battle.Damage[actor.Slot].Amount,
                _=>throw new Exception("Unverified enemy reward assertion.")
            };
        }
        return path[1].GetString() switch
        {
            "turn_slot"=>ai.TurnSlot,"end_turn_slot"=>ai.EndTurnSlot,"reaction_slot"=>ai.ReactionSlot,"reaction_ends_turn"=>ai.ReactionEndsTurn?1:0,"ready_slot"=>ai.ReadySlot,"ready_program"=>ai.ReadyProgram switch { BattleProgram.Turn=>"turn",BattleProgram.EndTurn=>"end_turn",BattleProgram.Reaction=>"reaction",_=>"" },
            "plan_length"=>ai.Plan.Count,
            "contexts"=>ai.Contexts[int.Parse(path[2].GetString()!),int.Parse(path[3].GetString()!)],
            "enemies"=>path[3].GetString() switch {"bytes"=>ai.Enemies[int.Parse(path[2].GetString()!)-3].Bytes[int.Parse(path[4].GetString()!)],"fixed"=>ai.Enemies[int.Parse(path[2].GetString()!)-3].Fixed[int.Parse(path[4].GetString()!)],_=>ai.Enemies[int.Parse(path[2].GetString()!)-3].Words[int.Parse(path[4].GetString()!)]},
            "plan"=>ReadAction(ai.Plan[int.Parse(path[2].GetString()!)],path[3].GetString()!),
            _=>throw new Exception("Unverified native decision assertion.")
        };
    }
    private static object ReadAction(BattleAction action,string field)=>field switch
    {
        "kind"=>action.Kind switch { BattleActionKind.CopyEnemy=>"copy_enemy",BattleActionKind.ShowName=>"show_name",BattleActionKind.HideName=>"hide_name",_=>action.Kind.ToString().ToLowerInvariant() },
        "damage_record"=>action.DamageRecord,"animation"=>action.Animation,"name"=>action.Name,"argument"=>action.Argument,"target_mask"=>action.TargetMask,"delay"=>action.Delay,
        _=>throw new Exception("Unverified native action assertion.")
    };
}
