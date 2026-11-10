using System;
using System.Text.Json;
using Wol.Engine.Combat;
using Wol.Engine.Flow;

namespace Xeno.Combat;

/// <summary>Load-time enemy operands bound directly to the current encounter and WOL combat commands.</summary>
public sealed class EnemyDecisionBindings : FlowStateSchema<XenoWorld,CombatCommand>
{
    private readonly CommandExecutor<XenoWorld,CombatCommand> _commands;
    public EnemyDecisionBindings(CommandExecutor<XenoWorld,CombatCommand> commands)
    {
        _commands=commands;
        Integer("random_seed",static world=>world.RandomSeed,static(world,value)=>world.RandomSeed=unchecked((uint)value));
        for(int variable=0;variable<512;variable++)
        {
            int index=variable;
            Integer("battle_event_variables/"+index,world=>world.Battle!.Script!.Variables[index],(world,value)=>world.Battle!.Script!.Variables[index]=unchecked((short)value));
        }
        Boolean("battle_script/combat_active",world=>world.Battle!.Script!.CombatActive,(world,value)=>world.Battle!.Script!.CombatActive=value);
        Integer("battle_ai/turn_slot",static world=>world.Battle!.Decisions.TurnSlot,static(world,value)=>world.Battle!.Decisions.TurnSlot=checked((int)value));
        Integer("battle_ai/reaction_slot",static world=>world.Battle!.Decisions.ReactionSlot,static(world,value)=>world.Battle!.Decisions.ReactionSlot=checked((int)value));
        Boolean("battle_ai/reaction_ends_turn",static world=>world.Battle!.Decisions.ReactionEndsTurn,static(world,value)=>world.Battle!.Decisions.ReactionEndsTurn=value);
        Integer("battle_ai/end_turn_slot",static world=>world.Battle!.Decisions.EndTurnSlot,static(world,value)=>world.Battle!.Decisions.EndTurnSlot=checked((int)value));
        Integer("battle_ai/ready_slot",static world=>world.Battle!.Decisions.ReadySlot,static(world,value)=>world.Battle!.Decisions.ReadySlot=checked((int)value));
        Integer("battle_ai/scratch/quotient",static world=>world.Battle!.Decisions.Quotient,static(world,value)=>world.Battle!.Decisions.Quotient=unchecked((uint)value));
        Text("battle_ai/ready_program",static world=>world.Battle!.Decisions.ReadyProgram switch { BattleProgram.Turn=>"turn",BattleProgram.Reaction=>"reaction",BattleProgram.EndTurn=>"end_turn",_=>"" },
            static(world,value)=>world.Battle!.Decisions.ReadyProgram=value switch { "turn"=>BattleProgram.Turn,"reaction"=>BattleProgram.Reaction,"end_turn"=>BattleProgram.EndTurn,""=>BattleProgram.None,_=>throw new InvalidOperationException("Unknown enemy decision program.") });
        for (int cursor=0;cursor<32;cursor++) for (int component=0;component<8;component++)
        {
            int row=cursor,column=component;
            Integer("battle_ai/contexts/"+row+"/"+column,world=>world.Battle!.Decisions.Contexts[row,column],(world,value)=>world.Battle!.Decisions.Contexts[row,column]=unchecked((byte)value));
        }
        for(int origin=0;origin<4;origin++)for(int target=0;target<4;target++)
        {
            int from=origin,to=target;Boolean("battle_layout/accessible/"+from+"/"+to,world=>world.Battle!.AccessibleRows[from,to],(world,value)=>world.Battle!.AccessibleRows[from,to]=value);
        }
        for (int slot=0;slot<BattleState.SlotCount;slot++)
        {
            int selected=slot;
            // Entity +4c. Enemy command 29 (8007b3e4) stores a raw halfword in the acting enemy's own record.
            if (slot<3) ReadOnlyInteger("battle_slots/"+selected+"/hp",world=>world.Battle![selected].Filled?world.Battle[selected].Character.Hp:0);
            else Integer("battle_slots/"+selected+"/hp",world=>world.Battle![selected].Filled?world.Battle[selected].Character.Hp:0,(world,value)=>world.Battle![selected].Character.Hp=unchecked((ushort)value));
            ReadOnlyBoolean("battle_slots/"+selected+"/filled",world=>world.Battle![selected].Filled);
            ReadOnlyBoolean("battle_slots/"+selected+"/hidden",world=>world.Battle![selected].Hidden);
            ReadOnlyBoolean("battle_slots/"+selected+"/mounted",world=>world.Battle![selected].Filled && world.Battle[selected].Mounted);
            ReadOnlyInteger("battle_slots/"+selected+"/status7c",world=>world.Battle![selected].Filled?world.Battle[selected].Status7c:0);
            // Bit 0x80 of the placement byte (condition 9B, 8007ef60) and entity +84 (8007a628's protected bit 0x20).
            ReadOnlyBoolean("battle_slots/"+selected+"/reserve",world=>world.Battle![selected].Reserve);
            // Command 29 (8007a280 write) stores +84 of the acting enemy's own record as a raw halfword.
            if (slot<3) ReadOnlyInteger("battle_slots/"+selected+"/status84",world=>world.Battle![selected].Filled?world.Battle[selected].Character.Status84:0);
            else Integer("battle_slots/"+selected+"/status84",world=>world.Battle![selected].Filled?world.Battle[selected].Character.Status84:0,(world,value)=>world.Battle![selected].Character.Status84=unchecked((ushort)value));
            // Enemy command 2c (8007b578 -> 8007a280, table 8006fbdc) reads the first masked entity's own record:
            // +4e and the status words +7e..+8e and +34..+38. Command 29 writes the same words of the acting enemy.
            foreach (var (name,read,write) in EntityWords)
            {
                if (slot<3) { if (name!="max_hp") ReadOnlyInteger("battle_slots/"+selected+"/"+name,world=>world.Battle![selected].Filled?read(world.Battle[selected].Character):0); }
                else if (name is not ("max_hp" or "status7e")) Integer("battle_slots/"+selected+"/"+name,world=>world.Battle![selected].Filled?read(world.Battle[selected].Character):0,(world,value)=>write(world.Battle![selected].Character,unchecked((ushort)value)));
            }
            if (slot<3) { ReadOnlyInteger("battle_slots/"+selected+"/max_hp",world=>world.Battle![selected].Filled?world.Battle[selected].Character.MaxHp:0); }
            if (slot<3) continue;
            int index=slot-3;string prefix="battle_ai/enemies/"+slot+"/";
            for (int variable=0;variable<16;variable++)
            {
                int cell=variable;Integer(prefix+"bytes/"+cell,world=>world.Battle!.Decisions.Enemies[index].Bytes[cell],(world,value)=>world.Battle!.Decisions.Enemies[index].Bytes[cell]=unchecked((byte)value));
            }
            for (int variable=0;variable<8;variable++)
            {
                int cell=variable;Integer(prefix+"words/"+cell,world=>world.Battle!.Decisions.Enemies[index].Words[cell],(world,value)=>world.Battle!.Decisions.Enemies[index].Words[cell]=unchecked((ushort)value));
            }
            string actor="battle_slots/"+slot+"/";
            for(int variable=0;variable<4;variable++)
            {
                int cell=variable;Integer(prefix+"fixed/"+cell,world=>world.Battle!.Decisions.Enemies[index].Fixed[cell],(world,value)=>world.Battle!.Decisions.Enemies[index].Fixed[cell]=unchecked((int)value));
            }
            // Enemy commands 28/2b (80079ed8) and 29 (8007a280) write the acting enemy's own entity record:
            // byte +5a agility, byte +5b ether, halfword +4e maximum HP and halfword +7e status immunity.
            Integer(actor+"agility",world=>world.Battle![selected].Character.Agility,(world,value)=>world.Battle![selected].Character.Agility=unchecked((byte)value));
            Integer(actor+"ether",world=>world.Battle![selected].Character.Ether,(world,value)=>world.Battle![selected].Character.Ether=unchecked((byte)value));
            // The other bytes of table 8006fb7c that converted programs write: +58 +59 +2d +5c +5e +5f +60 and Gear +3c (entity +e0).
            Integer(actor+"attack",world=>world.Battle![selected].Character.Attack,(world,value)=>world.Battle![selected].Character.Attack=unchecked((byte)value));
            Integer(actor+"defence",world=>world.Battle![selected].Character.Defence,(world,value)=>world.Battle![selected].Character.Defence=unchecked((byte)value));
            Integer(actor+"armour",world=>world.Battle![selected].Character.Armour,(world,value)=>world.Battle![selected].Character.Armour=unchecked((byte)value));
            Integer(actor+"ether_defence",world=>world.Battle![selected].Character.EtherDefence,(world,value)=>world.Battle![selected].Character.EtherDefence=unchecked((byte)value));
            Integer(actor+"hit",world=>world.Battle![selected].Character.Hit,(world,value)=>world.Battle![selected].Character.Hit=unchecked((byte)value));
            Integer(actor+"evade",world=>world.Battle![selected].Character.Evade,(world,value)=>world.Battle![selected].Character.Evade=unchecked((byte)value));
            Integer(actor+"special_accuracy",world=>world.Battle![selected].Character.SpecialAccuracy,(world,value)=>world.Battle![selected].Character.SpecialAccuracy=unchecked((byte)value));
            Integer(actor+"gear_engine_output",world=>world.Battle![selected].Character.Gear.EngineOutput,(world,value)=>world.Battle![selected].Character.Gear.EngineOutput=unchecked((byte)value));
            Integer(actor+"max_hp",world=>world.Battle![selected].Character.MaxHp,(world,value)=>world.Battle![selected].Character.MaxHp=unchecked((ushort)value));
            Integer(actor+"status7e",world=>world.Battle![selected].Character.Status7e,(world,value)=>world.Battle![selected].Character.Status7e=unchecked((ushort)value));
            // Enemy command 69 (8007e674) rewrites the acting enemy's pending damage packet (800d2c54, 800d2c88).
            Integer(actor+"damage_amount",world=>world.Battle!.Damage[selected].Amount,(world,value)=>world.Battle!.Damage[selected].Amount=value);
            Integer(actor+"damage_type",world=>world.Battle!.Damage[selected].Type,(world,value)=>world.Battle!.Damage[selected].Type=checked((int)value));
            Integer(actor+"gear_hp",world=>world.Battle![selected].Character.Gear.Hp,(world,value)=>world.Battle![selected].Character.Gear.Hp=value);
            Integer(actor+"gear_max_hp",world=>world.Battle![selected].Character.Gear.MaxHp,(world,value)=>world.Battle![selected].Character.Gear.MaxHp=value);
            Integer(actor+"exp_reward",world=>world.Battle![selected].ExpReward,(world,value)=>world.Battle![selected].ExpReward=unchecked((uint)value));
            Integer(actor+"gold_reward",world=>world.Battle![selected].GoldReward,(world,value)=>world.Battle![selected].GoldReward=unchecked((uint)value));
            Integer(actor+"primary_drop_class",world=>world.Battle![selected].PrimaryDrop.Class,(world,value)=>world.Battle![selected].PrimaryDrop=world.Battle[selected].PrimaryDrop with { Class=checked((int)value) });
            Integer(actor+"primary_drop_item",world=>world.Battle![selected].PrimaryDrop.Item,(world,value)=>world.Battle![selected].PrimaryDrop=world.Battle[selected].PrimaryDrop with { Item=checked((int)value) });
            Integer(actor+"primary_drop_chance",world=>world.Battle![selected].PrimaryDrop.Chance,(world,value)=>world.Battle![selected].PrimaryDrop=world.Battle[selected].PrimaryDrop with { Chance=checked((int)value) });
            Integer(actor+"secondary_drop_class",world=>world.Battle![selected].SecondaryDrop.Class,(world,value)=>world.Battle![selected].SecondaryDrop=world.Battle[selected].SecondaryDrop with { Class=checked((int)value) });
            Integer(actor+"secondary_drop_item",world=>world.Battle![selected].SecondaryDrop.Item,(world,value)=>world.Battle![selected].SecondaryDrop=world.Battle[selected].SecondaryDrop with { Item=checked((int)value) });
            Integer(actor+"secondary_drop_chance",world=>world.Battle![selected].SecondaryDrop.Chance,(world,value)=>world.Battle![selected].SecondaryDrop=world.Battle[selected].SecondaryDrop with { Chance=checked((int)value) });
        }
        // Retail mask lookup has one empty sentinel after its eleven actual combatants.
        ReadOnlyInteger("battle_slots/11/hp",static _=>0);
    }
    static readonly (string Name,Func<CharacterState,long> Read,Action<CharacterState,int> Write)[] EntityWords=
    [
        ("status7e",c=>c.Status7e,(c,v)=>c.Status7e=v),("status80",c=>c.Status80,(c,v)=>c.Status80=v),("status82",c=>c.Status82,(c,v)=>c.Status82=v),
        ("status86",c=>c.Status86,(c,v)=>c.Status86=v),("status88",c=>c.Status88,(c,v)=>c.Status88=v),("status8a",c=>c.Status8a,(c,v)=>c.Status8a=v),
        ("status8c",c=>c.Status8c,(c,v)=>c.Status8c=v),("status8e",c=>c.Status8e,(c,v)=>c.Status8e=v),
        ("status34",c=>c.Status34,(c,v)=>c.Status34=v),("status36",c=>c.Status36,(c,v)=>c.Status36=v),("status38",c=>c.Status38,(c,v)=>c.Status38=v),
    ];
    public override Action<XenoWorld> BindEffect(JsonElement effect)
    {
        if (effect.GetProperty("op").GetString()!="combat") return base.BindEffect(effect);
        foreach (var property in effect.EnumerateObject()) if (property.Name is not ("op" or "path" or "command" or "arguments")) throw new ArgumentException("Unbound enemy command property: "+property.Name);
        var arguments=effect.GetProperty("arguments");string name=effect.GetProperty("command").GetString()!;
        int slot=-1,cursor=0,variable=0,word=0,loadout=0;bool mounted=false,protectedTargets=false,party=false;TargetRow row=TargetRow.Any;BattleActionKind kind=BattleActionKind.End;
        foreach (var property in arguments.EnumerateObject())
        {
            bool valid=name switch
            {
                "xenogears.ai.begin"=>false,
                "xenogears.ai.append_action"=>property.Name is "cursor" or "kind",
                "xenogears.ai.choose_target"=>property.Name is "slot" or "word" or "mounted" or "row_mode" or "allow_protected",
                "xenogears.ai.choose_loadout"=>property.Name is "slot" or "word" or "loadout",
                "xenogears.ai.choose_hidden_enemy"=>property.Name is "slot" or "word" or "allow_protected",
                "xenogears.ai.party_row_targets"=>property.Name is "slot" or "destination" or "source",
                "xenogears.ai.count_row" or "xenogears.ai.count_party_row"=>property.Name is "slot" or "byte" or "word",
                "xenogears.ai.reload_readiness"=>false,
                "xenogears.ai.set_hidden"=>property.Name is "slot" or "value",_=>false
            };
            if (!valid) throw new ArgumentException("Unbound enemy command argument: "+property.Name);
        }
        CombatOperation operation;
        switch (name)
        {
            case "xenogears.ai.begin":operation=CombatOperation.BeginDecision;break;
            case "xenogears.ai.append_action":
                operation=CombatOperation.AppendAction;cursor=arguments.GetProperty("cursor").GetInt32();
                kind=arguments.GetProperty("kind").GetString() switch
                {
                    "end"=>BattleActionKind.End,"attack"=>BattleActionKind.Attack,"approach"=>BattleActionKind.Approach,"animation"=>BattleActionKind.Animation,"copy_enemy"=>BattleActionKind.CopyEnemy,"show_name"=>BattleActionKind.ShowName,"prepare_ability"=>BattleActionKind.PrepareAbility,"delay"=>BattleActionKind.Delay,"camera"=>BattleActionKind.Camera,"hide_name"=>BattleActionKind.HideName,"default_animation"=>BattleActionKind.DefaultAnimation,_=>throw new ArgumentException("Unknown original enemy action context.")
                };
                if ((uint)cursor>=32) throw new ArgumentException("Enemy action context exceeds the original capacity.");break;
            case "xenogears.ai.choose_target":
                operation=CombatOperation.ChooseTarget;slot=arguments.GetProperty("slot").GetInt32();variable=arguments.GetProperty("word").GetInt32();
                if ((uint)variable>=8) throw new ArgumentException("Invalid enemy target word.");
                mounted=arguments.GetProperty("mounted").GetBoolean();protectedTargets=arguments.GetProperty("allow_protected").GetBoolean();
                row=arguments.GetProperty("row_mode").GetString() switch { "same"=>TargetRow.Same,"other"=>TargetRow.Other,"any"=>TargetRow.Any,_=>throw new ArgumentException("Unknown original target-row policy.") };break;
            case "xenogears.ai.choose_loadout":
                operation=CombatOperation.ChooseMatchingLoadout;slot=arguments.GetProperty("slot").GetInt32();variable=arguments.GetProperty("word").GetInt32();loadout=arguments.GetProperty("loadout").GetByte();
                if ((uint)variable>=8) throw new ArgumentException("Invalid enemy target word.");break;
            case "xenogears.ai.choose_hidden_enemy":
                operation=CombatOperation.ChooseHiddenEnemy;slot=arguments.GetProperty("slot").GetInt32();variable=arguments.GetProperty("word").GetInt32();
                if ((uint)variable>=8) throw new ArgumentException("Invalid enemy target word.");
                protectedTargets=arguments.GetProperty("allow_protected").GetBoolean();break;
            case "xenogears.ai.party_row_targets":
                operation=CombatOperation.SelectPartyRow;slot=arguments.GetProperty("slot").GetInt32();variable=arguments.GetProperty("destination").GetInt32();word=arguments.GetProperty("source").GetInt32();
                if((uint)variable>=8 || (uint)word>=8)throw new ArgumentException("Invalid original enemy row-mask operands.");break;
            case "xenogears.ai.reload_readiness":operation=CombatOperation.ReloadAllReadiness;break;
            case "xenogears.ai.set_hidden":
                operation=CombatOperation.SetHidden;slot=arguments.GetProperty("slot").GetInt32();loadout=arguments.GetProperty("value").GetByte();break;
            case "xenogears.ai.count_row":
            case "xenogears.ai.count_party_row":
                operation=CombatOperation.CountRow;party=name=="xenogears.ai.count_party_row";slot=arguments.GetProperty("slot").GetInt32();variable=arguments.GetProperty("byte").GetInt32();word=arguments.GetProperty("word").GetInt32();
                if ((uint)variable>=16 || (uint)word>=8) throw new ArgumentException("Invalid original enemy row-count operands.");break;
            default:throw new ArgumentException("Unknown native enemy operation: "+name);
        }
        if (slot!=-1 && (slot is <3 or >10)) throw new ArgumentException("Enemy decisions require an actual encounter enemy slot.");
        var path=effect.GetProperty("path");
        if (path.GetArrayLength()!=(slot<0?1:3) || path[0].GetString()!="battle_ai" || slot>=0 && (path[1].GetString()!="enemies" || path[2].GetString()!=slot.ToString(System.Globalization.CultureInfo.InvariantCulture))) throw new ArgumentException("An enemy command names a different owning state.");
        var commands=_commands;
        return world=>
        {
            var command=new CombatCommand(operation,Attacker:slot<0?null:world.Battle![slot],Mounted:mounted,AllowProtected:protectedTargets,TargetRow:row,Variable:variable,WordVariable:word,Group:loadout,Cursor:cursor,ActionKind:kind,Party:party);
            var result=commands.ExecuteChild(world,command);if (!result.Succeeded) throw new InvalidOperationException(result.Error);
        };
    }
}
