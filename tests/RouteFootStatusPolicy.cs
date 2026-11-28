// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;
using Wol.Engine.Combat;
namespace Xeno.Tests;

/// <summary>One completed accuracy-down attempt per actual enemy identity in an encounter, shared by the party.</summary>
public sealed class RouteFootStatusPolicy
{
    private readonly CharacterState?[] _targets=new CharacterState?[BattleState.SlotCount];
    private readonly bool[] _completed=new bool[BattleState.SlotCount];
    private readonly CharacterState?[] _clearedTargets=new CharacterState?[BattleState.SlotCount];
    private long _clearing=-1,_lastClear=-1;
    private BattleEncounter? _encounter;
    private CharacterState? _armedActor, _castTarget;
    private int _armedRecord, _armedTarget=-1, _target=-1;
    private long _cast=-1;
    public bool Allowed(int target)=>target is >=3 and <BattleState.SlotCount && !_completed[target];
    public void Disarm(){_armedActor=null;_armedTarget=-1;}
    public void Arm(BattleParticipant actor,int record,int target)
    {
        if(!Allowed(target) || actor.Mounted || actor.Slot is <0 or >=3)throw new ArgumentException("Invalid accuracy-down intent.");
        _armedActor=actor.Character;_armedRecord=record;_armedTarget=target;
    }
    public void Observe(BattleEncounter encounter,BattlePresentedAction presented=default)
    {
        if(!ReferenceEquals(_encounter,encounter))
        { _encounter=encounter;Array.Clear(_targets);Array.Clear(_completed);Array.Clear(_clearedTargets);_clearing=_lastClear=-1;Disarm();_cast=-1;_castTarget=null; }
        var state=encounter.State;
        for(int slot=3;slot<BattleState.SlotCount;slot++)
        {
            var identity=state[slot].Filled?state[slot].Character:null;
            if(!ReferenceEquals(identity,_targets[slot])){_targets[slot]=identity;_completed[slot]=false;}
        }
        var queue=state.Queue;var playback=queue.Playback;
        CompleteClear(queue.Completed);
        // A displayed action name plus its currently playing decoded clear record is public cleanse evidence.
        // Observe only the current row; future planned rows never invalidate an attempt. A completed cleanse attempt
        // permits one new real-EP attempt even if its native accuracy roll missed (no hidden success/status reads).
        if(presented.QueueId>0 && presented.QueueId==queue.Running && presented.QueueId!=_lastClear &&
           presented.NameShown && presented.AttackShown && presented.AccuracyCleanseMask!=0)
        {
            if(_clearing!=presented.QueueId){Array.Clear(_clearedTargets);_clearing=presented.QueueId;}
            for(int slot=3;slot<BattleState.SlotCount;slot++)if((presented.AccuracyCleanseMask&(1<<slot))!=0)_clearedTargets[slot]=_targets[slot];
        }
        if(_cast<0 && _armedActor!=null && ReferenceEquals(queue.Actor?.Character,_armedActor) &&
           queue.Program==BattleProgram.PlayerTechnique && playback.Phase==SequencePhase.Playing &&
           playback.Current.Kind==BattleActionKind.Attack && playback.Current.DamageRecord==_armedRecord)
        {
            if(playback.Current.TargetMask!=(1<<_armedTarget) || !RouteFootEtherPolicy.ValidTarget(_armedTarget,playback.Current.TargetMask))
                throw new InvalidOperationException("Accuracy-down committed outside its single enemy target.");
            _cast=queue.Running;_target=_armedTarget;_castTarget=_targets[_target];Disarm();
        }
        if(_cast>=0 && queue.Completed>=_cast)
        {
            if(_castTarget!=null && ReferenceEquals(_castTarget,_targets[_target]))_completed[_target]=true;
            _cast=-1;_castTarget=null;
        }
        CompleteClear(queue.Completed);
    }
    private void CompleteClear(long completed)
    {
        if(_clearing>=0 && completed>=_clearing)
        {
            for(int slot=3;slot<BattleState.SlotCount;slot++)
                if(_clearedTargets[slot]!=null && ReferenceEquals(_clearedTargets[slot],_targets[slot]))_completed[slot]=false;
            _lastClear=_clearing;_clearing=-1;Array.Clear(_clearedTargets);
        }
    }
}
