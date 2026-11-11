using Wol.Engine.Combat;
using Wol.Engine.Flow;

namespace Xeno.Combat;

/// <summary>Encounter state that story enemy decisions read or write beside the cells of <see cref="EnemyDecisionBindings"/>.</summary>
public static class EnemyDecisionState
{
    public static void Bind(FlowStateSchema<XenoWorld,CombatCommand> schema)
    {
        for (int slot=0;slot<BattleState.SlotCount;slot++)
        {
            int selected=slot;
            // Retail 8007a628 rejects a candidate whose word +84 holds bit 20 when its filter operand is zero.
            // 8007a628 reads the entity's own word +7c also for a mounted enemy, where the slot's status7c is its Gear's.
            schema.ReadOnlyInteger("battle_slots/"+selected+"/entity_status7c",world=>world.Battle![selected].Filled?world.Battle[selected].Character.Status7c:0);
            // Row byte 800c3eb4 + slot*0x1c, which 8007c33c compares with the acting enemy's own.
            schema.ReadOnlyInteger("battle_slots/"+selected+"/row",world=>world.Battle![selected].Row);
            schema.ReadOnlyBoolean("battle_slots/"+selected+"/protected",world=>world.Battle![selected].Filled && (world.Battle[selected].Character.Status84&0x20)!=0);
            // Retail 8007b6c0 reads the word at +104 of any combatant; the enemy slots already bind it for 8007b7b0.
            if (slot<3) schema.ReadOnlyInteger("battle_slots/"+selected+"/gear_hp",world=>world.Battle![selected].Filled?world.Battle[selected].Character.Gear.Hp:0);
        }
        // Retail 800d2dc0: the combatant (slot + 1) the turn selector 800723e0 takes before the turn order.
        schema.Integer("battle_turns/forced_actor",static world=>world.Battle!.Timing.ForcedActor,static(world,value)=>world.Battle!.Timing.ForcedActor=checked((int)value));
    }
}
