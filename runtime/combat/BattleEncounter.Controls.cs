// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Combat;

namespace Xeno.Combat;

public sealed partial class BattleEncounter
{
    private readonly int[] _gearMapping=new int[28];
    public ReadOnlySpan<int> CommandMapping
    {
        get
        {
            if (!ReferenceEquals(World.Battle,State) || State.Cycle.Slot is <0 or >2) return ReadOnlySpan<int>.Empty;
            var actor=State[State.Cycle.Slot];int loadout=actor.Character.CommandLoadout,character=actor.Character.Id;
            if ((uint)character>=_menuMappings.Length || (uint)loadout>=_menuMappings[character].Length) throw new InvalidOperationException("No original command mapping exists for this character.");
            if(!actor.Mounted || _gearAttacks[actor.Slot] is not { } table)return _menuMappings[character][loadout];
            // Retail 8007ff14 (Gear turn setup): after the turn snapshot it writes the three basic records' fuel
            // costs (low byte of table 800d2c0c) into the slot's selector bytes 10h..12h, 14h..16h and 18h..1ah as
            // left-aligned digit glyphs 83h+digit; unused cells stay ffh. The attack page layout (18) reads them.
            _menuMappings[character][loadout].CopyTo(_gearMapping,0);
            Span<int> costs=stackalloc int[3];for(int record=0;record<3;record++)costs[record]=table[record].Fuel;
            GearTurnCells.Write(_gearMapping,costs);
            return _gearMapping;
        }
    }
    private CommandResult InitializePlayerControls()
    {
        var cycle=State.Cycle;var controls=State.Controls;var actor=State[cycle.Slot];
        var priority=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.PrioritizeTargets,actor,Targets:_opponents[cycle.Slot]));if (!priority.Succeeded) return priority;
        State.Selection.Stage=BattleSelectionStage.Idle;State.Navigation.Order=State.Priority.Entries;
        controls.TurnSeen=cycle.Requested;controls.Ready=true;controls.NavigationArmed=0;controls.CommandCounts=true; // 80080184: +2ea = 1
        State.Records.BeginCommandPhase();   // 80080194: +2e9 = 0, the phase's approach record (800819a4) not yet built
        // Retail 80080508..800805f8: a mounted actor opens on Attack (10h), or Ether (13h) when Attack is disabled;
        // only the on-foot branch moves a confused actor to Item.
        controls.Menu=actor.Mounted?((actor.CommandTable&0x40)!=0?0x13:0x10):(actor.Status7c&2)!=0?2:(actor.CommandTable&0x40)!=0?4:1;
        State.SelectedTarget=IsPlayerTarget(actor.CurrentTarget)?actor.CurrentTarget:State.Priority.Default;
        controls.CameraActor=cycle.Slot;controls.CameraTarget=State.SelectedTarget;
        controls.TargetMask=State.SelectedTarget<0?0:1<<State.SelectedTarget;return CommandResult.Success;
    }
    /// <summary>Consume original button edges on the game thread, including input received during playback.</summary>
    /// <summary>The page one press of a ring direction (0 right, 1 down, 2 left, 3 up) turns to from the current page, as the ring
    /// shows it (a command the slot's table disables is greyed and not reached), or the current page when the press goes nowhere.
    /// Changes nothing.</summary>
    public int RingTarget(int direction)
    {
        var controls=State.Controls;
        if ((uint)direction>3 || (uint)State.Cycle.Slot>=BattleState.SlotCount || controls.Menu is not (1 or 2 or 3 or 4 or 7 or 8 or 9 or 10 or (>=0x10 and <=0x13) or (>=0x15 and <=0x18))) return controls.Menu;
        var route=_menuRoutes[controls.Menu,direction];
        return route.Destination!=0 && (route.Disabled==0 || (State[State.Cycle.Slot].CommandTable&route.Disabled)==0) ? route.Destination : controls.Menu;
    }

    public bool SetButtons(int buttons)
    {
        if ((uint)buttons>65535) throw new ArgumentOutOfRangeException(nameof(buttons));
        if (!ReferenceEquals(World.Battle,State)) return false;
        var controls=State.Controls;int pressed=buttons&(~controls.Buttons&65535);controls.Buttons=buttons;
        State.Message.Pressed=pressed!=0;
        if (pressed==0 || !PlayerCanAct) return false;
        if (State.Selection.Stage is BattleSelectionStage.List or BattleSelectionStage.Targeting) return SetSelectionButtons(pressed);
        if (!controls.Ready) return false;
        var actor=State[State.Cycle.Slot];int disabled=actor.CommandTable;
        bool confirm=(pressed&0xb0)!=0 && (pressed&0xf000)==0 && ((pressed&0x20)!=0 || (pressed&0x40)==0);
        // The Gear ring's confirm handlers are the on-foot ones: 80082d84 Charge (guard 8009aa44), 800835b4 Escape
        // (8009a9d0), 80082be8/80083378 Item (8008bed8), 80082fb4 Ether (8008b478). Booster is 800830dc.
        if (controls.GuardCommand && confirm) return Defend();
        if (controls.EscapeCommand && confirm) return Escape().Succeeded;
        if (controls.GearCommand && confirm) return CallGear();
        // The item capability is enabled only when its actual selector owns this input.
        if (controls.ItemCommand && confirm) return OpenItems();
        if (controls.TechniqueCommand && confirm) return OpenTechniques();
        if (controls.BoosterCommand && confirm) return Booster();
        // Special Options: 80083780 -> 8008cfb8 (BattleEncounter.SpecialOptions).
        if (controls.SpecialCommand && confirm) return OpenSpecialOptions();
        if (controls.ComboCommand && confirm) return OpenCombo();
        int direction=(pressed&0x2000)!=0?0:(pressed&0x4000)!=0?1:(pressed&0x8000)!=0?2:(pressed&0x1000)!=0?3:-1;
        if (direction>=0 && controls.Menu is 1 or 2 or 3 or 4 or 7 or 8 or 9 or 10 or (>=0x10 and <=0x13) or (>=0x15 and <=0x18))
        {
            var route=_menuRoutes[controls.Menu,direction];
            if(route.Destination==0)throw new InvalidOperationException("Reinstall this battle: its combat package has no routes for the Gear command ring.");
            if (route.Disabled==0 || (disabled&route.Disabled)==0) { controls.Menu=route.Destination;controls.NavigationArmed=0;return true; }
            if (route.Alternate>=0)
            {
                if (controls.NavigationArmed!=0)
                {
                    controls.NavigationArmed=0;if (route.AlternateDisabled==0 || (disabled&route.AlternateDisabled)==0) controls.Menu=route.Alternate;
                }
                else controls.NavigationArmed=1;
                return true;
            }
            return false;
        }
        // Retail 800819e0 locks the target cursor once an attack is accepted, on foot and in a Gear.
        if (controls.AttackPage && direction>=0 && !State.FormationCommitted && !(actor.Mounted && State.GearStep!=0) && State.SelectedTarget>=0)
        {
            var navigation=State.Navigation;navigation.Current=State.SelectedTarget;navigation.Direction=direction;navigation.Requested=checked(navigation.Requested+1);
            var moved=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.NavigateTarget));if (!moved.Succeeded) throw new InvalidOperationException(moved.Error);
            // 8008189c (each attack-page frame before the first input): 800bc404 frames the page's target alone (+2e8h).
            State.SelectedTarget=navigation.Selected;controls.CameraActor=-1;controls.CameraTarget=navigation.Selected;controls.TargetMask=1<<navigation.Selected;return true;
        }
        if (controls.AttackPage && (pressed&0x40)!=0 && (pressed&0xf020)==0)
        {
            if (State.FormationCommitted || actor.Mounted && State.GearStep!=0) return EndAttack();
            if (State.RemainingAp==actor.Character.ApPerTurn)
            {
                controls.Menu=controls.Menu==0x19?0x10:1;controls.PreviewReset=checked(controls.PreviewReset+1);actor.Position=actor.Home;return true;
            }
        }
        if (controls.AttackCommand && confirm) return Approach(State.SelectedTarget);
        if (controls.AttackPage && (pressed&0xf000)==0)
        {
            if ((pressed&0x20)!=0) return Attack(3,State.SelectedTarget);
            if ((pressed&0x80)!=0 && (pressed&0x60)==0) return Attack(1,State.SelectedTarget);
            if ((pressed&0x10)!=0 && (pressed&0xe0)==0) return Attack(2,State.SelectedTarget);
        }
        return false;
    }
}
