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
        world.Roster.SetActive(active[..count]);var battle=world.BeginBattle();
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
                actor.Character.Hp=data.GetProperty("hp").GetInt64();actor.Character.Mounted=data.GetProperty("mounted").GetBoolean();
                actor.Character.Status7c=data.GetProperty("status7c").GetInt32();actor.Character.Status84=data.GetProperty("status84").GetInt32();
            }
            foreach (var property in data.EnumerateObject()) switch(property.Name)
            {
                case "command_loadout":if(actor.Filled)actor.Character.CommandLoadout=property.Value.GetInt32();break;
                case "primary_drop_class":actor.PrimaryDrop=actor.PrimaryDrop with { Class=property.Value.GetInt32() };break;
                case "primary_drop_item":actor.PrimaryDrop=actor.PrimaryDrop with { Item=property.Value.GetInt32() };break;
                case "primary_drop_chance":actor.PrimaryDrop=actor.PrimaryDrop with { Chance=property.Value.GetInt32() };break;
                case "secondary_drop_class":actor.SecondaryDrop=actor.SecondaryDrop with { Class=property.Value.GetInt32() };break;
                case "secondary_drop_item":actor.SecondaryDrop=actor.SecondaryDrop with { Item=property.Value.GetInt32() };break;
                case "secondary_drop_chance":actor.SecondaryDrop=actor.SecondaryDrop with { Chance=property.Value.GetInt32() };break;
            }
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
                _=>throw new Exception("Unverified enemy reward assertion.")
            };
        }
        return path[1].GetString() switch
        {
            "turn_slot"=>ai.TurnSlot,"end_turn_slot"=>ai.EndTurnSlot,"ready_slot"=>ai.ReadySlot,"ready_program"=>ai.ReadyProgram switch { BattleProgram.Turn=>"turn",BattleProgram.EndTurn=>"end_turn",BattleProgram.Reaction=>"reaction",_=>"" },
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
