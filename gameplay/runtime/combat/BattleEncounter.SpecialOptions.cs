// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;
using Wol.Engine.Combat;

namespace Xeno.Combat;

/// <summary>The Gear Special Options modal (page 18h). Rules and retail addresses: <see cref="GearSpecialOptions"/>.</summary>
public sealed partial class BattleEncounter
{
    private void LoadSpecialOptions(int slot,BattleParticipant actor,JsonElement records,JsonElement options)
    {
        if(options.GetArrayLength()!=GearSpecialOptions.Count || _specialOptions[slot]!=null)throw new ArgumentException("Invalid original Special Option table.");
        var table=new GearSpecialOption?[GearSpecialOptions.Count];var gear=actor.Character.Gear;
        for(int option=0;option<GearSpecialOptions.Count;option++)
        {
            var entry=options[option];if(entry.ValueKind==JsonValueKind.Null)continue;
            int record=entry.GetProperty("record").GetInt32(),animation=entry.GetProperty("animation").GetInt32(),descriptor=entry.GetProperty("descriptor").GetInt32(),cost=entry.GetProperty("cost").GetInt32(),disable=entry.GetProperty("disable").GetInt32();
            // The installer writes "installed": false (with its reason) only for an option whose record has no modelled handler.
            bool installed=!entry.TryGetProperty("installed",out var flag) || flag.GetBoolean();
            if(entry.GetProperty("option").GetInt32()!=option || record!=GearSpecialOptions.FirstRecord+option || (uint)cost>65535 || (uint)disable>65535 || (uint)descriptor>65535 || animation<0
                || installed && ((uint)record>=records.GetArrayLength() || records[record].ValueKind==JsonValueKind.Null || (descriptor&~0xf003)!=0 || (descriptor&3)==3))throw new ArgumentException("Invalid original Special Option definition.");
            // 80097d5c replaces option 0's fuel at battle setup when the Gear has special options.
            if(option==0)cost=GearSpecialOptions.FrameRepairCost(gear.MaxHp,gear.SpecialOptions,gear.Id,cost);
            table[option]=new(option,record,animation,descriptor,cost,disable,installed);
        }
        _specialOptions[slot]=table;
    }

    /// <summary>The current mounted player's four Special Option entries, or empty.</summary>
    public ReadOnlySpan<GearSpecialOption?> SpecialOptions=>State.Cycle.Slot is >=0 and <3 && State[State.Cycle.Slot].Mounted && _specialOptions[State.Cycle.Slot] is { } table?table:ReadOnlySpan<GearSpecialOption?>.Empty;

    /// <summary>8008cfb8: option listed for the current actor (pilot word and command word).</summary>
    public bool SpecialOptionListed(int option)
    {
        var options=SpecialOptions;if((uint)option>=GearSpecialOptions.Count || options.IsEmpty || options[option] is not { } entry)return false;
        var actor=State[State.Cycle.Slot];return GearSpecialOptions.Listed(actor.Character.GearCommandFlags,actor.Character.CommandsEnabled,entry.Disable,option);
    }

    /// <summary>80083780: confirm on page 18h opens the modal list with the cursor on the first entry.</summary>
    public bool OpenSpecialOptions()
    {
        if(!PlayerCanAct || !State.Controls.Ready || !State.Controls.SpecialCommand || State.Selection.Stage!=BattleSelectionStage.Idle || !State[State.Cycle.Slot].Mounted)return false;
        var selection=State.Selection;selection.Kind=BattleSelectionKind.SpecialOptions;selection.Stage=BattleSelectionStage.List;
        selection.Cursor=selection.Scroll=selection.Counter=0;selection.Pointer=4;selection.Target=-1;selection.Revision++;State.Controls.Ready=false;return true;
    }

    /// <summary>8008cfb8's per-frame input on the list: down/up stop at the ends, cancel returns to page 18h, confirm runs 8008cde4.</summary>
    private bool SpecialOptionListButtons(int direction,bool confirm,bool cancel)
    {
        var selection=State.Selection;var controls=State.Controls;
        if(direction is 1 or 3)
        {
            int moved=GearSpecialOptions.Move(selection.Cursor,direction);if(moved==selection.Cursor)return false;
            selection.Cursor=moved;selection.Revision++;return true;
        }
        if(cancel){selection.Stage=BattleSelectionStage.Idle;controls.Ready=true;controls.Menu=0x18;selection.Revision++;return true;}
        if(!confirm || !SpecialOptionAccepted(selection.Cursor,out var option))
        {
            // 8008cde4 refuses with sound 4Fh; the list stays open.
            if(confirm)SpecialOptionRefusals++;
            return false;
        }
        var result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.SelectAbilityTargets,State[State.Cycle.Slot],Mask:option.Descriptor));if(!result.Succeeded)throw new InvalidOperationException(result.Error);
        selection.Technique=option.Option;selection.Descriptor=option.Descriptor;selection.Target=State.AbilityTargets.Default;
        if(selection.Target<0)return false;
        selection.Stage=BattleSelectionStage.Targeting;selection.Revision++;return true;
    }

    /// <summary>Confirm refusals of 8008cde4 (sound 4Fh) in this encounter.</summary>
    public int SpecialOptionRefusals { get; private set; }

    private bool SpecialOptionAccepted(int cursor,out GearSpecialOption option)
    {
        option=default;var options=SpecialOptions;
        if((uint)cursor>=GearSpecialOptions.Count || options.IsEmpty || options[cursor] is not { } entry)return false;
        var actor=State[State.Cycle.Slot];
        if(!GearSpecialOptions.Accepts(actor.Character.Gear.Fuel,entry.Cost,SpecialOptionListed(cursor)))return false;
        if(!entry.Installed)throw new InvalidOperationException($"Special Option {cursor} (Gear {actor.Character.Gear.Id} record {entry.Record}) is not converted; reinstall after its record kind and drawing convert.");
        option=entry;return true;
    }

    /// <summary>The target selector 80085084 returned a choice: fuel -= cost and 8008add0 performs record 37+i.</summary>
    private bool CommitSpecialOption(int mask)
    {
        var selection=State.Selection;int actor=State.Cycle.Slot;
        if(!SpecialOptionAccepted(selection.Technique,out var option))return false;
        var gear=State[actor].Character.Gear;gear.Fuel=unchecked((ushort)(gear.Fuel-option.Cost));State.RemainingAp=0;
        State.PlayerPlan.Add(new(BattleActionKind.Attack,DamageRecord:option.Record,Animation:option.Animation,TargetMask:mask));
        selection.CommittedMask=mask;selection.Stage=BattleSelectionStage.Committed;selection.Revision++;State.Controls.TargetMask=0;
        var queue=State.Queue;queue.ExpectedActor=State[actor];queue.ExpectedProgram=BattleProgram.PlayerTechnique;queue.Requested=checked(queue.Requested+1);return true;
    }
}
