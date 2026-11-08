using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Combat;
using Wol.Engine.World;
using Xeno.Combat;

namespace Xeno;

public partial class FieldView
{
    public BattleEncounter? Encounter { get; private set; }
    public bool BattleReturned { get; private set; }
    public bool BattleReturnToTitle { get; private set; }
    private BattleInterface? _battleInterface,_resultInterface;
    private XenoPresentation? _battleCameraCommand;
    private int[,,,]? _battleClips;
    private readonly string?[] _battleMarkerActors=new string?[11];
    private readonly SpriteStyle _battleHighlight=new();
    private readonly string[] _damageKeys=["battle.damage.0","battle.damage.1","battle.damage.2","battle.damage.3","battle.damage.4","battle.damage.5","battle.damage.6","battle.damage.7","battle.damage.8","battle.damage.9","battle.damage.10"];
    private readonly string[] _summaryKeys=["battle.result.summary.0","battle.result.summary.1","battle.result.summary.2"];
    private long _battlePlaybackSeen,_battleDeadline;
    private int _battleRouteIndex,_battleDeathCursor,_battleResultStage,_battleResultSlot,_battleNotice;
    private ushort _battleDeadShown,_battlePopupMask;
    private bool _battleTravelFinal,_battleClipWaiting,_battleDrawingStarted,_battleImpactDisplayed;

    /// <summary>Bind native combat and original audiovisual programs to this scene and the existing campaign.</summary>
    public void LoadBattle(JsonElement program,JsonElement combat,XenoWorld campaign)
    {
        if (Encounter!=null || ScriptEvents!=null) throw new InvalidOperationException("This scene already owns an encounter.");
        Encounter=new(campaign,combat,new(new XenogearsCombatRules()));
        try
        {
            _battleClips=new int[3,11,33,7];
            for (int kind=0;kind<3;kind++) for (int actor=0;actor<11;actor++) for (int animation=0;animation<33;animation++) for (int damage=0;damage<7;damage++) _battleClips[kind,actor,animation,damage]=-1;
            foreach (var clip in program.GetProperty("battle_clips").EnumerateArray())
            {
                int actor=clip.GetProperty("actor").GetInt32(),character=clip.GetProperty("character").GetInt32();
                if ((uint)actor>=11) throw new ArgumentException("Invalid original drawing owner.");
                if (!Encounter.State[actor].Filled || character>=0 && Encounter.State[actor].Character.Id!=character) continue;
                int kind=clip.GetProperty("kind").GetString() switch { "attack"=>0,"movement"=>1,"death"=>2,_=>throw new ArgumentException("Unknown drawing purpose.") };
                int animation=clip.GetProperty("animation").GetInt32(),damage=clip.GetProperty("damage").GetInt32(),starter=clip.GetProperty("starter").GetInt32();
                if ((uint)animation>=33 || (uint)damage>=7 || (uint)starter>=program.GetProperty("catalog").GetArrayLength() || _battleClips[kind,actor,animation,damage]>=0) throw new ArgumentException("Invalid or duplicate original drawing selector.");
                _battleClips[kind,actor,animation,damage]=starter;
            }
            for (int slot=0;slot<11;slot++)
            {
                var participant=Encounter.State[slot];if (!participant.Filled) continue;
                var body=Field.Actors[participant.ActorId];
                participant.ReadPosition=()=>new(body.Position.X,body.Position.Y,body.Position.Z);
                participant.WritePosition=value=>Field.SetActorPosition(participant.ActorId,new(value.X,value.Y,value.Z));
                participant.Position=participant.Home;
                if (Field.GroundActor(participant.ActorId)!=Error.Ok || participant.CurrentTarget>=0 && Field.AimActor(participant.ActorId,new(ActorAimKind.Actor,Target:Encounter.State[participant.CurrentTarget].ActorId))!=Error.Ok) throw new InvalidOperationException("Cannot place the original combatant.");
            }
            using (var source=JsonDocument.Parse(System.IO.File.ReadAllText(_assets.ResolvedAssets[Definition.BattleInterface]))) _battleInterface=new(Field,source.RootElement,_assets.ResolvedAssets);
            using (var source=JsonDocument.Parse(System.IO.File.ReadAllText(_assets.ResolvedAssets[Definition.ResultInterface]))) _resultInterface=new(Field,source.RootElement,_assets.ResolvedAssets);
            if (Field.PrepareScreenQuads("battle.menu",_battleInterface.MenuQuadCapacity)!=Error.Ok) throw new InvalidOperationException("Cannot prepare the command ring.");
            for (int slot=0;slot<11;slot++) if (Field.PrepareScreenQuads(_damageKeys[slot],_battleInterface.DamageQuadCapacity)!=Error.Ok) throw new InvalidOperationException("Cannot prepare native hit-number drawings.");
            for (int slot=1;slot<=8;slot++) if (Field.PrepareScreenQuads("battle.attack_name."+slot,1)!=Error.Ok) throw new InvalidOperationException("Cannot prepare the original attack label.");
            // Select immutable drawing definitions at the import boundary.
            // Inactive party profiles never become live event cursors or
            // presentation bindings. Source addresses are remapped once.
            int count=program.GetProperty("catalog").GetArrayLength();
            var selected=new bool[count];var pending=new int[count];int read=0,write=0;
            foreach(int starter in _battleClips) if(starter>=0 && !selected[starter]) {selected[starter]=true;pending[write++]=starter;}
            foreach(var reaction in program.GetProperty("battle_reactions").EnumerateArray())
            {
                int actor=reaction.GetProperty("actor").GetInt32(),character=reaction.GetProperty("character").GetInt32();
                if((uint)actor>=11 || !Encounter.State[actor].Filled || character>=0 && Encounter.State[actor].Character.Id!=character)continue;
                int starter=reaction.GetProperty("program").GetInt32();
                if((uint)starter>=count)throw new ArgumentException("Invalid original reaction program.");
                if(!selected[starter]) {selected[starter]=true;pending[write++]=starter;}
            }
            var dependencies=program.GetProperty("battle_dependencies");
            if(dependencies.GetArrayLength()!=count)throw new ArgumentException("Rebuild the installed drawing dependency library.");
            while(read<write) foreach(var dependency in dependencies[pending[read++]].EnumerateArray())
            {
                int target=dependency.GetInt32();if((uint)target>=count)throw new ArgumentException("Invalid original drawing dependency.");
                if(!selected[target]) {selected[target]=true;pending[write++]=target;}
            }
            var slots=new int[write];var addresses=new int[count];Array.Fill(addresses,-1);int bound=0;
            for(int source=0;source<count;source++)if(selected[source]) {slots[bound]=source;addresses[source]=bound++;}
            for(int kind=0;kind<3;kind++)for(int actor=0;actor<11;actor++)for(int animation=0;animation<33;animation++)for(int damage=0;damage<7;damage++)
                if(_battleClips[kind,actor,animation,damage]>=0)_battleClips[kind,actor,animation,damage]=addresses[_battleClips[kind,actor,animation,damage]];
            LoadTypedEvents(program,campaign,programSlots:slots);
            // The item selector is enabled after its native audiovisual programs are installed.
            Encounter.State.Controls.ItemsEnabled=false;
            int markerIndex=0;
            if (Encounter.State.Controls.MarkerColors.Length!=64) throw new InvalidOperationException("Rebuild installed combat data for native target cursors.");
            foreach (var sourceSlot in program.GetProperty("world").GetProperty("battle_drawing").EnumerateArray())
            {
                string marker=Definition.TargetMarkerActors[markerIndex++];_battleMarkerActors[sourceSlot.GetInt32()]=marker;Field.Actors[marker].Visible=false;
            }
            if (markerIndex!=Definition.TargetMarkerActors.Length) throw new ArgumentException("The original target cursor has no combatant.");
        }
        catch
        {
            RetireBattle();throw;
        }
    }

    /// <summary>Advance one source tick; commands and renderer jobs retain their own exact completion receipts.</summary>
    private void AdvanceBattle()
    {
        var encounter=Encounter!;var state=encounter.State;var playback=state.Queue.Playback;
        if (BattleReturned) return;
        if (state.Queue.NameNext && state.Queue.Actor is { Slot:>=3 } named)
        {
            _battleInterface!.DrawAttackName(named.Slot-2,0,false);state.Queue.NameNext=false;
        }
        if (state.Cycle.Stage==TurnStage.Finished && !playback.AwaitingPlayback && ScriptState!.Effects.Active==0)
        {
            Field.HideScreenQuads("battle.menu");Field.HideScreenQuads("battle.items");
            if(state.Phase==BattlePhase.Victory && state.Rewards.SilentResult)
            {
                var prepared=encounter.PrepareResults();if(!prepared.Succeeded)throw new InvalidOperationException(prepared.Error);
                var delivery=encounter.DeliverResults();if(!delivery.Succeeded)throw new InvalidOperationException(delivery.Error);
            }
            else if (state.Phase==BattlePhase.Victory)
            {
                if (_battleResultStage==0)
                {
                    var prepared=encounter.PrepareResults();if (!prepared.Succeeded) throw new InvalidOperationException(prepared.Error);
                    state.Rewards.BeginExperienceDisplay(state);
                    for (int slot=0;slot<encounter.World.Roster.Active.Count;slot++)
                    {
                        var actor=state[slot].Character;
                        if (_resultInterface!.DrawSummary(_summaryKeys[slot],slot,actor,unchecked(actor.PhysicalExp-state.Rewards.PhysicalRemaining[slot]),state.Rewards.PhysicalRemaining[slot],state.Rewards.Growth[actor.Id])!=Error.Ok) throw new InvalidOperationException("Cannot draw the original result summary.");
                    }
                    _battleResultStage=1;ScriptState!.Input.Pressed=0;return;
                }
                if(_battleResultStage==1 && state.Rewards.CountingExperience)
                {
                    state.Rewards.AdvanceExperienceDisplay(state,(ScriptState!.Input.Pressed&0xb0)!=0);ScriptState.Input.Pressed=0;
                    for(int slot=0;slot<encounter.World.Roster.Active.Count;slot++)
                    {
                        var actor=state[slot].Character;
                        if(_resultInterface!.DrawSummary(_summaryKeys[slot],slot,actor,unchecked(actor.PhysicalExp-state.Rewards.PhysicalRemaining[slot]),state.Rewards.PhysicalRemaining[slot],state.Rewards.Growth[actor.Id],settled:!state.Rewards.CountingExperience)!=Error.Ok)throw new InvalidOperationException("Cannot draw the original EXP counter.");
                    }
                    return;
                }
                if ((ScriptState!.Input.Pressed&0xb0)==0) return;
                ScriptState.Input.Pressed=0;
                if (_battleResultStage==1)
                {
                    while (_battleResultSlot<encounter.World.Roster.Active.Count)
                    {
                        int slot=_battleResultSlot++;var actor=state[slot].Character;var growth=state.Rewards.Growth[actor.Id];
                        if (growth.PhysicalLevels==0 && growth.EtherLevels==0) continue;
                        if (_resultInterface!.DrawProgression("battle.result.progression",slot,actor,growth)!=Error.Ok) throw new InvalidOperationException("Cannot draw the original result progression.");
                        return;
                    }
                    _battleResultStage=2;Field.HideScreenQuads("battle.result.progression");
                }
                if (_battleResultStage==2)
                {
                    if (_battleNotice<state.Rewards.Notices.Count)
                    {
                        if (_resultInterface!.DrawNotice("battle.result.notice",state.Rewards.Notices[_battleNotice++])!=Error.Ok) throw new InvalidOperationException("Cannot draw the original learned-ability notice.");
                        return;
                    }
                    var delivery=encounter.DeliverResults();if (!delivery.Succeeded) throw new InvalidOperationException(delivery.Error);
                    Field.HideScreenQuads("battle.result.notice");
                    if (_resultInterface!.DrawRewards("battle.result.rewards",state.Rewards.Items,state.Rewards.Gold,encounter.World.Gold)!=Error.Ok) throw new InvalidOperationException("Cannot draw the original rewards.");
                    _battleResultStage=3;return;
                }
            }
            var finalized=encounter.FinalizeResults();if (!finalized.Succeeded) throw new InvalidOperationException(finalized.Error);
            BattleReturnToTitle=state.Phase==BattlePhase.Defeat;BattleReturned=true;return;
        }
        var progressed=encounter.AdvanceTick();if (!progressed.Succeeded) throw new InvalidOperationException(progressed.Error);
        if (playback.AwaitingPlayback)
        {
            ref readonly var action=ref playback.Current;var actor=state.Queue.Actor!;
            if (_battlePlaybackSeen!=playback.Requested)
            {
                _battlePlaybackSeen=playback.Requested;_battleRouteIndex=0;_battleTravelFinal=false;_battleClipWaiting=false;_battleDrawingStarted=false;_battleImpactDisplayed=false;_battleDeathCursor=0;
                _battleDeadline=Field.ActorPresentationTick+action.Delay;
                if (action.Kind is BattleActionKind.Attack or BattleActionKind.Approach or BattleActionKind.Relocate)
                {
                    var target=state[action.Target];
                    Field.AimActor(actor.ActorId,new(ActorAimKind.Actor,Target:target.ActorId));Field.AimActor(target.ActorId,new(ActorAimKind.Actor,Target:actor.ActorId));
                }
            }
            if (_battleClipWaiting && ScriptState!.Effects.Active!=0) return;
            _battleClipWaiting=false;
            int starter=-1;
            switch (action.Kind)
            {
                case BattleActionKind.Approach:
                    if (action.Route is { } route && _battleRouteIndex<route.Length)
                    {
                        var waypoint=route[_battleRouteIndex++];ScriptState!.Effects.Destination=waypoint.Position;starter=_battleClips![1,actor.Slot,waypoint.Animation,0];
                        if(starter<0)throw new InvalidOperationException("Missing original approach drawing.");
                    }
                    else if (!_battleTravelFinal)
                    {
                        _battleTravelFinal=true;var target=state[action.Target].Position;var position=actor.Position;
                        var goal=new System.Numerics.Vector3((float)(Math.Floor(target.X*64)/64)+(position.X<target.X?-1.25f:1.25f),0,(float)(Math.Floor(target.Z*64)/64));
                        if (Math.Abs(position.X-goal.X)>1f/64 || Math.Abs(position.Z-goal.Z)>1f/64) { ScriptState!.Effects.Destination=goal;starter=_battleClips![1,actor.Slot,3,0];if(starter<0)throw new InvalidOperationException("Missing original jump drawing."); }
                    }
                    break;
                case BattleActionKind.Return:
                    if (!_battleDrawingStarted)
                    {
                        _battleDrawingStarted=true;var position=actor.Position;
                        if (Math.Abs(position.X-action.Home.X)>1f/64 || Math.Abs(position.Z-action.Home.Z)>1f/64) { ScriptState!.Effects.Destination=action.Home;starter=_battleClips![1,actor.Slot,4,0];if(starter<0)throw new InvalidOperationException("Missing original return drawing."); }
                    }
                    break;
                case BattleActionKind.Attack:
                    if (!_battleDrawingStarted)
                    {
                        _battleDrawingStarted=true;ScriptState!.Effects.Destination=actor.Position;
                        int damage=action.Impact[action.Target].Type;
                        if ((uint)damage>=7 || (uint)action.Animation>=33) throw new InvalidOperationException("An unconverted original attack reached playback.");
                        starter=_battleClips![0,actor.Slot,action.Animation,damage];
                        if (starter<0) throw new InvalidOperationException("Missing original attack drawing.");
                    }
                    else
                    {
                        bool deathsStarted=false;
                        while (_battleDeathCursor<11)
                        {
                            int slot=_battleDeathCursor++;
                            if ((action.DefeatedMask&(1<<slot))==0 || (_battleDeadShown&(1<<slot))!=0) continue;
                            _battleDeadShown|=(ushort)(1<<slot);starter=_battleClips![2,slot,21,0];
                            if (starter<0) throw new InvalidOperationException("Missing original death drawing.");
                            ScriptEvents!.Start(starter);deathsStarted=true;
                        }
                        if(deathsStarted) { ScriptEvents!.Drain();_battleClipWaiting=true;return; }
                        starter=-1;
                    }
                    break;
                case BattleActionKind.Delay:if (Field.ActorPresentationTick<_battleDeadline) return;break;
                case BattleActionKind.Animation:
                    if (!_battleDrawingStarted)
                    {
                        _battleDrawingStarted=true;
                        if (Field.SetActorAnimation(actor.ActorId,"animation."+action.Animation)!=Error.Ok) throw new InvalidOperationException("Missing original pose.");
                    }
                    if (Field.AnimationStates.TryGetValue(actor.ActorId,out var animation) && !animation.Done) return;
                    break;
                case BattleActionKind.ShowName:
                    if (_battleInterface!.DrawAttackName(actor.Slot-2,action.Name)!=Error.Ok) throw new InvalidOperationException("Missing original attack label.");break;
                case BattleActionKind.HideName:_battleInterface!.DrawAttackName(actor.Slot-2,0,false);break;
                case BattleActionKind.Relocate:break; // Calculation has already moved the source formation membership.
                case BattleActionKind.Camera:
                    if (_battleCameraCommand is not { } camera || camera.Execute(encounter.World,default)!=Error.Ok) throw new InvalidOperationException("Cannot apply the original queued camera selection.");break;
                default:throw new InvalidOperationException("Unconverted native presentation operation: "+action.Kind);
            }
            if (starter>=0)
            {
                ScriptEvents!.Start(starter);ScriptEvents.Drain();_battleClipWaiting=true;return;
            }
            if (!encounter.CompletePlayback(playback.Requested)) throw new InvalidOperationException("The drawing no longer owns this playback receipt.");
        }
        if (encounter.PlayerCanAct)
        {
            if (_battleInterface!.DrawMenu("battle.menu",state.Controls.Menu,encounter.CommandMapping,state[state.Cycle.Slot].Character.CommandsEnabled)!=Error.Ok) throw new InvalidOperationException("Cannot draw the original command ring.");
        }
        else Field.HideScreenQuads("battle.menu");
    }

    private void PresentBattleHits()
    {
        var state=Encounter!.State;var displays=state.Displays;var playback=state.Queue.Playback;
        if (displays.Requested!=displays.Completed)
        {
            if (!playback.AwaitingPlayback) throw new InvalidOperationException("A hit cue has no playing native action.");
            ref readonly var action=ref playback.Current;
            if (!_battleImpactDisplayed) { displays.Dispatch(state,state.Queue.Actor!.Slot,action.Impact);_battleImpactDisplayed=true; }
            displays.Completed=displays.Requested;
        }
        ushort active=displays.ActiveMask;
        for (int slot=0;slot<11;slot++)
        {
            if ((active&(1<<slot))==0) { if ((_battlePopupMask&(1<<slot))!=0) Field.HideScreenQuads(_damageKeys[slot]);continue; }
            ref readonly var popup=ref displays[slot];var owner=state[slot];
            var origin=Field.Camera.UnprojectPosition(new(popup.Position.X,popup.Position.Y,popup.Position.Z));
            var current=Field.Camera.UnprojectPosition(Field.Actors[owner.ActorId].GlobalPosition);var size=GetViewport().GetVisibleRect().Size;
            var offset=(origin-current)*new Vector2(320/size.X,224/size.Y);
            if (_battleInterface!.DrawDamage(_damageKeys[slot],owner.ActorId,popup.Kind,checked((uint)popup.Amount),offset,new Color(popup.Red/128f,popup.Green/128f,popup.Blue/128f,popup.Opacity))!=Error.Ok) throw new InvalidOperationException("Cannot draw the original hit result.");
        }
        _battlePopupMask=active;
        var controls=state.Controls;int selected=Encounter.PlayerCanAct?controls.TargetMask:0;
        for (int slot=0;slot<11;slot++)
        {
            if (_battleMarkerActors[slot] is not { } identity) continue;
            var actor=state[slot];var drawing=Field.GetPresentedActorDrawing(actor.ActorId);
            int height=drawing is { } frame?unchecked((ushort)(unchecked(((frame.SourceHeight??0)&255)*actor.SourceScale)/4096)):0;
            if (!controls.AdvanceMarker(slot,actor.Filled && drawing!=null && (selected&(1<<slot))!=0,height,Field.ActorPresentationTick)) continue;
            ref readonly var marker=ref controls.Markers[slot];Field.Actors[identity].Visible=marker.Visible;
            _battleHighlight.Red=_battleHighlight.Green=_battleHighlight.Blue=marker.Brightness;
            if (Field.ApplySpriteStyle(actor.ActorId,_battleHighlight)!=Error.Ok) throw new InvalidOperationException("Cannot highlight the original target.");
            if (!marker.Visible) continue;
            var point=Field.Actors[actor.ActorId].Position;
            Field.SetActorPosition(identity,new((float)(Math.Floor(point.X*64)/64),(float)(Math.Ceiling(point.Y*64)/64+marker.Height),(float)(Math.Floor(point.Z*64)/64)));
            Field.SetActorModelRotation(identity,Vector3.Axis.Y,(float)marker.Angle);
        }
    }

    private void RetireBattle()
    {
        _battleInterface?.Dispose();_resultInterface?.Dispose();_battleInterface=null;_resultInterface=null;_battleClips=null;_battleCameraCommand=null;
        if (Encounter is { } encounter && ReferenceEquals(encounter.World.Battle,encounter.State)) encounter.World.EndBattle();
        Encounter=null;
    }
}
