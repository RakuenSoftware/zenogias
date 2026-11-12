using System;
using Xeno.Combat;

namespace Xeno;

/// <summary>The Gear cockpit of the HUD frame (<see cref="BattleCockpitFrame"/>) from the live battle.</summary>
public partial class DiscBattleView
{
    /// <summary>The turn whose Gear set-up (8007ff14) built the cockpit panel (-1: none).</summary>
    private long _cockpitTurn = -1;

    /// <summary>Before the frame's draw: at a mounted player's turn set-up (not character 7) 8009a2d4 latches the panel
    /// values from the slot's entity and Gear record (folded by 80097d5c) and 80089af8 builds the panel, once per turn; then
    /// the flags this frame's 80074ab8 reads (work2 + c7h, + adh: <see cref="GearCockpit.Flags"/>) and the fuel line.</summary>
    private void PrepareCockpit(BattleCockpitFrame cockpit)
    {
        var state = Encounter.State;
        GearCockpit.Flags(Encounter, out bool shown, out bool decorated);
        if (!shown || !GearFuelLine.Visible(state)) { _cockpitTurn = -1; cockpit.Set(false, false, 0, 0); return; }
        var actor = state[state.Cycle.Slot]; var gear = actor.Character.Gear;
        if (_cockpitTurn != state.Cycle.Requested)
        {
            if (gear.Hp < 0 || gear.Hp > uint.MaxValue || gear.MaxHp < 0 || gear.MaxHp > uint.MaxValue) throw new InvalidOperationException("The Gear's HP does not fit the panel latch.");
            if (!GearCommandPanel.Latch(out var values, state.Cycle.Slot, gear.Status7c, gear.Status80, (int)gear.Fuel, (int)gear.MaxFuel, gear.EngineOutput, XenogearsCombatRules.GearPowerScale(actor), gear.PowerTrait0, gear.PowerTrait2,
                    actor.Character.CommandLoadout, XenogearsCombatRules.GearAgility(actor), actor.GearDefenceLoss, (uint)gear.Hp, (uint)gear.MaxHp, actor.HyperGauge, Encounter.World.AdvancedDeathblows, actor.Character.Level, gear.Id, actor.AttackLevel)
                || !GearCommandPanel.TryBuild(values, out var panel)) throw new InvalidOperationException("The Gear cockpit panel cannot be latched.");
            cockpit.BeginTurn(panel); _cockpitTurn = state.Cycle.Requested;
        }
        cockpit.Set(true, decorated, gear.Fuel, gear.MaxFuel);
    }
}
