using System;
using Xeno.Combat;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    private readonly int[] _comboRows=new int[7];
    private int _comboLength,_comboTries;
    private bool TryCombo(BattleEncounter encounter,BattleParticipant actor)
    {
        if(actor.Mounted || (encounter.State.SelectedTarget is <3 or >10) || encounter.State.FormationCommitted || (actor.CommandTable&0x400)!=0)return false;
        var table=encounter.FootDeathblows;if(table.Length!=7)return false;
        Span<RouteFootComboPolicy.Choice> choices=stackalloc RouteFootComboPolicy.Choice[7];
        int count=Math.Min(7,table.Length);
        for(int row=0;row<count;row++)choices[row]=new(row,table[row].ComboCost,table[row].Installed);
        int stock=actor.Character.ApStock&255; // the native list opens on this displayed byte
        _comboLength=RouteFootComboPolicy.Plan(choices[..count],actor.Character.Abilities0,stock,_comboRows);
        if(_comboLength<2)return false;
        _intent=Intent.Combo;_wantTarget=encounter.State.SelectedTarget;_comboTries=0;Deathblows+=_comboLength;
        _log($"turn slot={actor.Slot}: combo earned AP={stock} rows={string.Join(" ",_comboRows.AsSpan(0,_comboLength).ToArray())} target={_wantTarget}");return true;
    }
    private string ComboInput(BattleEncounter encounter)
    {
        var state=encounter.State;var combo=state.ComboSelection;
        if(_intent!=Intent.Combo)return Press("ui_cancel");
        if(++_comboTries>48 || !ReferenceEquals(combo.Character,state[state.Cycle.Slot].Character) || combo.Count<0 || combo.Count>_comboLength)
        {_intent=Intent.Attack;return Press("ui_cancel");}
        for(int index=0;index<combo.Count;index++)if(combo.Queued[index]!=_comboRows[index])
        {_intent=Intent.Attack;return Press("ui_cancel");}
        int wanted=7;
        if(combo.Count<_comboLength)
        {
            wanted=-1;
            for(int cell=0;cell<combo.LearnedCount;cell++)
                if(combo.Row(cell)==_comboRows[combo.Count] && combo.CanAppend(cell)){wanted=cell;break;}
            if(wanted<0){_intent=Intent.Attack;return Press("ui_cancel");}
        }
        int current=state.Selection.Scroll*2+state.Selection.Cursor,delta=wanted-current;
        return Press(delta==0?"ui_accept":delta>=2?"ui_down":delta==1?"ui_right":delta<=-2?"ui_up":"ui_left");
    }
}
