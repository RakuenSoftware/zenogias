using System;
using Wol.Engine.Combat;

namespace Xeno.Combat;

public sealed partial class BattleEncounter
{
    public ReadOnlySpan<int> CommandMapping
    {
        get
        {
            if (!ReferenceEquals(World.Battle,State) || State.Cycle.Slot is <0 or >2) return ReadOnlySpan<int>.Empty;
            int loadout=State[State.Cycle.Slot].Character.CommandLoadout;
            if ((uint)loadout>=_menuMappings.Length) throw new InvalidOperationException("No original command mapping exists for this character.");
            return _menuMappings[loadout];
        }
    }
    private CommandResult InitializePlayerControls()
    {
        var cycle=State.Cycle;var controls=State.Controls;var actor=State[cycle.Slot];
        var priority=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.PrioritizeTargets,actor,Targets:_opponents[cycle.Slot]));if (!priority.Succeeded) return priority;
        State.Selection.Stage=BattleSelectionStage.Idle;State.Navigation.Order=State.Priority.Entries;
        controls.TurnSeen=cycle.Requested;controls.Ready=true;controls.NavigationArmed=0;
        controls.Menu=(actor.Status7c&2)!=0?2:(actor.Character.CommandsEnabled&0x40)!=0?4:1;
        State.SelectedTarget=IsPlayerTarget(actor.CurrentTarget)?actor.CurrentTarget:State.Priority.Default;
        controls.CameraActor=cycle.Slot;controls.CameraTarget=State.SelectedTarget;
        controls.TargetMask=State.SelectedTarget<0?0:1<<State.SelectedTarget;return CommandResult.Success;
    }
    /// <summary>Consume original button edges on the game thread, including input received during playback.</summary>
    public bool SetButtons(int buttons)
    {
        if ((uint)buttons>65535) throw new ArgumentOutOfRangeException(nameof(buttons));
        if (!ReferenceEquals(World.Battle,State)) return false;
        var controls=State.Controls;int pressed=buttons&(~controls.Buttons&65535);controls.Buttons=buttons;
        if (pressed==0 || !PlayerCanAct) return false;
        if (State.Selection.Stage is BattleSelectionStage.List or BattleSelectionStage.Targeting) return SetSelectionButtons(pressed);
        if (!controls.Ready) return false;
        var actor=State[State.Cycle.Slot];int disabled=actor.Character.CommandsEnabled;
        bool confirm=(pressed&0xb0)!=0 && (pressed&0xf000)==0 && ((pressed&0x20)!=0 || (pressed&0x40)==0);
        if (controls.Menu==3 && confirm) return Defend();
        if (controls.Menu==9 && confirm) return Escape().Succeeded;
        // The item capability is enabled only when its actual selector owns this input.
        if (controls.Menu==2 && confirm) return OpenItems();
        if (controls.Menu==4 && confirm) return OpenTechniques();
        int direction=(pressed&0x2000)!=0?0:(pressed&0x4000)!=0?1:(pressed&0x8000)!=0?2:(pressed&0x1000)!=0?3:-1;
        if (direction>=0 && controls.Menu is 1 or 2 or 3 or 4 or 7 or 8 or 9 or 10)
        {
            var route=_menuRoutes[controls.Menu,direction];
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
        if (controls.Menu==5 && direction>=0 && !State.FormationCommitted && !(actor.Mounted && State.GearStep!=0) && State.SelectedTarget>=0)
        {
            var navigation=State.Navigation;navigation.Current=State.SelectedTarget;navigation.Direction=direction;navigation.Requested=checked(navigation.Requested+1);
            var moved=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.NavigateTarget));if (!moved.Succeeded) throw new InvalidOperationException(moved.Error);
            State.SelectedTarget=navigation.Selected;controls.CameraActor=State.Cycle.Slot;controls.CameraTarget=navigation.Selected;controls.TargetMask=1<<navigation.Selected;return true;
        }
        if (controls.Menu==5 && (pressed&0x40)!=0 && (pressed&0xf020)==0)
        {
            if (State.FormationCommitted || actor.Mounted && State.GearStep!=0) return EndAttack();
            if (State.RemainingAp==actor.Character.ApPerTurn)
            {
                controls.Menu=1;controls.PreviewReset=checked(controls.PreviewReset+1);actor.Position=actor.Home;return true;
            }
        }
        if (controls.Menu==1 && confirm) return Approach(State.SelectedTarget);
        if (controls.Menu==5 && (pressed&0xf000)==0)
        {
            if ((pressed&0x20)!=0) return Attack(3,State.SelectedTarget);
            if ((pressed&0x80)!=0 && (pressed&0x60)==0) return Attack(1,State.SelectedTarget);
            if ((pressed&0x10)!=0 && (pressed&0xe0)==0) return Attack(2,State.SelectedTarget);
        }
        return false;
    }
}
