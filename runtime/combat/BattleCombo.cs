// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>8008c81c's modal locals: compact learned rows, seven queued rows and their refundable costs.
/// The remaining budget is local until the ordinary target confirm commits it to the same character.</summary>
public sealed class BattleComboSelection
{
    public const int Rows=7,Capacity=7,End=7;
    private readonly int[] _rows=new int[Rows],_costs=new int[Rows],_queued=new int[Capacity],_queuedCells=new int[Capacity],_queuedCosts=new int[Capacity];
    private readonly bool[] _installed=new bool[Rows];
    public CharacterState? Character { get; private set; }
    public int Count { get; private set; }
    public int Budget { get; private set; }
    public int LearnedCount { get; private set; }
    internal bool TargetFlagged;
    public ReadOnlySpan<int> Queued=>_queued.AsSpan(0,Count);
    public ReadOnlySpan<int> QueuedCells=>_queuedCells.AsSpan(0,Count);
    public int Row(int cell)=>(uint)cell<Rows?_rows[cell]:-1;
    public int Cost(int cell)=>(uint)cell<Rows?_costs[cell]:-1;
    public bool CanAppend(int cell)=>(uint)cell<Rows && Row(cell)>=0 && _installed[cell] && Cost(cell)>=0 && Cost(cell)<=Budget && Count<Capacity;

    public void Open(CharacterState character,ReadOnlySpan<BattleFootDeathblow> definitions)
    {
        if(definitions.Length!=Rows)throw new ArgumentException("Combo requires the original seven Deathblow rows.");
        Character=character;Budget=character.ApStock&255;Count=LearnedCount=0;TargetFlagged=false;
        Array.Fill(_rows,-1);Array.Fill(_costs,-1);Array.Clear(_installed);Array.Fill(_queued,-1);Array.Fill(_queuedCells,-1);Array.Clear(_queuedCosts);
        for(int row=0;row<Rows;row++)
            if((character.Abilities0&(0x8000>>row))!=0)
            {
                _rows[LearnedCount]=row;_costs[LearnedCount]=definitions[row].ComboCost;
                _installed[LearnedCount++]=definitions[row].Installed;
            }
    }
    public bool Append(int cell)
    {
        if(!CanAppend(cell))return false;
        _queued[Count]=Row(cell);_queuedCells[Count]=cell;_queuedCosts[Count]=Cost(cell);Budget-=Cost(cell);Count++;return true;
    }
    public bool Undo()
    {
        if(Count==0)return false;
        Count--;Budget+=_queuedCosts[Count];_queued[Count]=_queuedCells[Count]=-1;_queuedCosts[Count]=0;return true;
    }
    public void Commit(CharacterState character)
    {
        if(Count==0 || !ReferenceEquals(Character,character))throw new InvalidOperationException("Combo has no current character's queued selection.");
        character.ApStock=Budget;
    }
}
