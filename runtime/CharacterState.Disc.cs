using System;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class CharacterState
{
    /// <summary>Bind original character operands once to their authoritative record.</summary>
    internal static void BindDiscFields<TWorld,TCommand>(FlowStateSchema<TWorld,TCommand> schema,string prefix,JsonElement fields,Func<TWorld,CharacterState> resolve)
        where TWorld:class where TCommand:struct
    {
        foreach (var stat in fields.EnumerateObject())
                    switch (stat.Name)
                    {
                        case "party_locked": schema.Boolean(prefix+stat.Name,world=>resolve(world).PartyLocked,(world,value)=>resolve(world).PartyLocked=value);break;
                        case "gear_hp": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.Hp,(world,value)=>resolve(world).Gear.Hp=value);break;
                        case "gear_max_hp": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.MaxHp,(world,value)=>resolve(world).Gear.MaxHp=value);break;
                        case "gear_fuel": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.Fuel,(world,value)=>resolve(world).Gear.Fuel=value);break;
                        case "gear_max_fuel": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.MaxFuel,(world,value)=>resolve(world).Gear.MaxFuel=value);break;
                        case "gear_status7c": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.Status7c,(world,value)=>resolve(world).Gear.Status7c=checked((int)value));break;
                        case "gear_agility": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.Agility,(world,value)=>resolve(world).Gear.Agility=checked((int)value));break;
                        case "gear_engine_output": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.EngineOutput,(world,value)=>resolve(world).Gear.EngineOutput=checked((int)value));break;
                        case "gear_power_scale": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.PowerScale,(world,value)=>resolve(world).Gear.PowerScale=checked((int)value));break;
                        case "gear_armour": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.Armour,(world,value)=>resolve(world).Gear.Armour=checked((int)value));break;
                        case "gear_power_trait0": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.PowerTrait0,(world,value)=>resolve(world).Gear.PowerTrait0=checked((int)value));break;
                        case "gear_power_trait1": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.PowerTrait1,(world,value)=>resolve(world).Gear.PowerTrait1=checked((int)value));break;
                        case "gear_power_trait2": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.PowerTrait2,(world,value)=>resolve(world).Gear.PowerTrait2=checked((int)value));break;
                        case "gear_status80": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.Status80,(world,value)=>resolve(world).Gear.Status80=checked((int)value));break;
                        case "gear_status82": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.Status82,(world,value)=>resolve(world).Gear.Status82=checked((int)value));break;
                        case "gear_status84": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.Status84,(world,value)=>resolve(world).Gear.Status84=checked((int)value));break;
                        case "gear_status86": schema.Integer(prefix+stat.Name,world=>resolve(world).Gear.Status86,(world,value)=>resolve(world).Gear.Status86=checked((int)value));break;
                        case "hp": schema.Integer(prefix + stat.Name, world => resolve(world).Hp, (world, value) => resolve(world).Hp = value); break;
                        case "max_hp": schema.Integer(prefix + stat.Name, world => resolve(world).MaxHp, (world, value) => resolve(world).MaxHp = value); break;
                        case "ep": schema.Integer(prefix + stat.Name, world => resolve(world).Ep, (world, value) => resolve(world).Ep = value); break;
                        case "max_ep": schema.Integer(prefix + stat.Name, world => resolve(world).MaxEp, (world, value) => resolve(world).MaxEp = value); break;
                        case "weight_base": schema.Integer(prefix + stat.Name, world => resolve(world).WeightBase, (world, value) => resolve(world).WeightBase = checked((int)value)); break;
                        case "weight_extra": schema.Integer(prefix + stat.Name, world => resolve(world).WeightExtra, (world, value) => resolve(world).WeightExtra = checked((int)value)); break;
                        case "attack": schema.Integer(prefix + stat.Name, world => resolve(world).Attack, (world, value) => resolve(world).Attack = checked((int)value)); break;
                        case "defence": schema.Integer(prefix + stat.Name, world => resolve(world).Defence, (world, value) => resolve(world).Defence = checked((int)value)); break;
                        case "armour": schema.Integer(prefix + stat.Name, world => resolve(world).Armour, (world, value) => resolve(world).Armour = checked((int)value)); break;
                        case "hit": schema.Integer(prefix + stat.Name, world => resolve(world).Hit, (world, value) => resolve(world).Hit = checked((int)value)); break;
                        case "evade": schema.Integer(prefix + stat.Name, world => resolve(world).Evade, (world, value) => resolve(world).Evade = checked((int)value)); break;
                        case "special_accuracy": schema.Integer(prefix + stat.Name, world => resolve(world).SpecialAccuracy, (world, value) => resolve(world).SpecialAccuracy = checked((int)value)); break;
                        case "agility": schema.Integer(prefix + stat.Name, world => resolve(world).Agility, (world, value) => resolve(world).Agility = checked((int)value)); break;
                        case "ether": schema.Integer(prefix + stat.Name, world => resolve(world).Ether, (world, value) => resolve(world).Ether = checked((int)value)); break;
                        case "ether_defence": schema.Integer(prefix + stat.Name, world => resolve(world).EtherDefence, (world, value) => resolve(world).EtherDefence = checked((int)value)); break;
                        case "weapon_id": schema.Integer(prefix + stat.Name, world => resolve(world).WeaponId, (world, value) => resolve(world).WeaponId = checked((int)value)); break;
                        case "power_trait0": schema.Integer(prefix+stat.Name,world=>resolve(world).PowerTrait0,(world,value)=>resolve(world).PowerTrait0=checked((int)value));break;
                        case "power_trait1": schema.Integer(prefix+stat.Name,world=>resolve(world).PowerTrait1,(world,value)=>resolve(world).PowerTrait1=checked((int)value));break;
                        case "power_trait2": schema.Integer(prefix+stat.Name,world=>resolve(world).PowerTrait2,(world,value)=>resolve(world).PowerTrait2=checked((int)value));break;
                        case "power_trait3": schema.Integer(prefix+stat.Name,world=>resolve(world).PowerTrait3,(world,value)=>resolve(world).PowerTrait3=checked((int)value));break;
                        case "level": schema.Integer(prefix + stat.Name, world => resolve(world).Level, (world, value) => resolve(world).Level = checked((int)value)); break;
                        case "ether_level": schema.Integer(prefix + stat.Name, world => resolve(world).EtherLevel, (world, value) => resolve(world).EtherLevel = checked((int)value)); break;
                        case "physical_exp": schema.Integer(prefix + stat.Name, world => resolve(world).PhysicalExp, (world, value) => resolve(world).PhysicalExp = checked((uint)value)); break;
                        case "ether_exp": schema.Integer(prefix + stat.Name, world => resolve(world).EtherExp, (world, value) => resolve(world).EtherExp = checked((uint)value)); break;
                        case "physical_exp_remaining": schema.Integer(prefix + stat.Name, world => resolve(world).PhysicalExpRemaining, (world, value) => resolve(world).PhysicalExpRemaining = checked((int)value)); break;
                        case "ether_exp_remaining": schema.Integer(prefix + stat.Name, world => resolve(world).EtherExpRemaining, (world, value) => resolve(world).EtherExpRemaining = checked((int)value)); break;
                        case "ap_per_turn": schema.Integer(prefix + stat.Name, world => resolve(world).ApPerTurn, (world, value) => resolve(world).ApPerTurn = checked((int)value)); break;
                        case "learning_rate": schema.Integer(prefix + stat.Name, world => resolve(world).LearningRate, (world, value) => resolve(world).LearningRate = checked((int)value)); break;
                        case "learning_modifier": schema.Integer(prefix + stat.Name, world => resolve(world).LearningModifier, (world, value) => resolve(world).LearningModifier = checked((int)value)); break;
                        case "command_loadout": schema.Integer(prefix + stat.Name, world => resolve(world).CommandLoadout, (world, value) => resolve(world).CommandLoadout = checked((int)value)); break;
                        case "kill_tracker": schema.Integer(prefix + stat.Name, world => resolve(world).KillTracker, (world, value) => resolve(world).KillTracker = checked((int)value)); break;
                        case "commands_enabled": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).CommandsEnabled), (world, value) => resolve(world).CommandsEnabled = unchecked((int)value)); break;
                        case "abilities_0": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Abilities0), (world, value) => resolve(world).Abilities0 = unchecked((int)value)); break;
                        case "abilities_1": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Abilities1), (world, value) => resolve(world).Abilities1 = unchecked((int)value)); break;
                        case "abilities_2": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Abilities2), (world, value) => resolve(world).Abilities2 = unchecked((int)value)); break;
                        case "abilities_3": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Abilities3), (world, value) => resolve(world).Abilities3 = unchecked((int)value)); break;
                        case "status32": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status32), (world, value) => resolve(world).Status32 = unchecked((int)value)); break;
                        case "status34": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status34), (world, value) => resolve(world).Status34 = unchecked((int)value)); break;
                        case "status36": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status36), (world, value) => resolve(world).Status36 = unchecked((int)value)); break;
                        case "status38": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status38), (world, value) => resolve(world).Status38 = unchecked((int)value)); break;
                        case "status7c": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status7c), (world, value) => resolve(world).Status7c = unchecked((int)value)); break;
                        case "status7e": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status7e), (world, value) => resolve(world).Status7e = unchecked((int)value)); break;
                        case "status80": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status80), (world, value) => resolve(world).Status80 = unchecked((int)value)); break;
                        case "status82": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status82), (world, value) => resolve(world).Status82 = unchecked((int)value)); break;
                        case "status84": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status84), (world, value) => resolve(world).Status84 = unchecked((int)value)); break;
                        case "status86": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status86), (world, value) => resolve(world).Status86 = unchecked((int)value)); break;
                        case "status88": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status88), (world, value) => resolve(world).Status88 = unchecked((int)value)); break;
                        case "status8a": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status8a), (world, value) => resolve(world).Status8a = unchecked((int)value)); break;
                        case "status8c": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status8c), (world, value) => resolve(world).Status8c = unchecked((int)value)); break;
                        case "status8e": schema.Integer(prefix + stat.Name, world => unchecked((uint)resolve(world).Status8e), (world, value) => resolve(world).Status8e = unchecked((int)value)); break;
                        case "accessory_0": schema.Integer(prefix + stat.Name, world => resolve(world).Accessories[0], (world, value) => resolve(world).Accessories[0] = checked((int)value)); break;
                        case "accessory_1": schema.Integer(prefix + stat.Name, world => resolve(world).Accessories[1], (world, value) => resolve(world).Accessories[1] = checked((int)value)); break;
                        case "accessory_2": schema.Integer(prefix + stat.Name, world => resolve(world).Accessories[2], (world, value) => resolve(world).Accessories[2] = checked((int)value)); break;
                        case "proficiency_0": schema.Integer(prefix + stat.Name, world => resolve(world).Proficiency[0], (world, value) => resolve(world).Proficiency[0] = checked((int)value)); break;
                        case "proficiency_1": schema.Integer(prefix + stat.Name, world => resolve(world).Proficiency[1], (world, value) => resolve(world).Proficiency[1] = checked((int)value)); break;
                        case "proficiency_2": schema.Integer(prefix + stat.Name, world => resolve(world).Proficiency[2], (world, value) => resolve(world).Proficiency[2] = checked((int)value)); break;
                        case "proficiency_3": schema.Integer(prefix + stat.Name, world => resolve(world).Proficiency[3], (world, value) => resolve(world).Proficiency[3] = checked((int)value)); break;
                        case "proficiency_4": schema.Integer(prefix + stat.Name, world => resolve(world).Proficiency[4], (world, value) => resolve(world).Proficiency[4] = checked((int)value)); break;
                        case "proficiency_5": schema.Integer(prefix + stat.Name, world => resolve(world).Proficiency[5], (world, value) => resolve(world).Proficiency[5] = checked((int)value)); break;
                        case "proficiency_6": schema.Integer(prefix + stat.Name, world => resolve(world).Proficiency[6], (world, value) => resolve(world).Proficiency[6] = checked((int)value)); break;
                        default: throw new ArgumentException("Unbound imported character field: " + stat.Name);
                    }
    }

    /// <summary>Import a newly created local enemy. This never enters or modifies the campaign roster.</summary>
    internal static CharacterState ReadDisc(int identity,JsonElement fields)
    {
        var record=new CharacterState(identity);
        var schema=new FlowStateSchema<CharacterState,int>();
        BindDiscFields(schema,"",fields,static actor=>actor);
        foreach (var stat in fields.EnumerateObject()) schema.LoadValue(record,stat.Name,stat.Value);
        return record;
    }
}
