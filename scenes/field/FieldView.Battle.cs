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
    /// <summary>Battle flag 20 (801e5044 sets 800c3d48): the battle's event script, not the battle program, releases the opening fader.</summary>
    public bool BattleOwnsOpeningScreen { get; private set; }
    /// <summary>The finished encounter's result byte for the field (800594d0).</summary>
    public BattleExit BattleExit { get; private set; }
    private BattleInterface? _battleInterface,_resultInterface;
    private XenoPresentation? _battleCameraCommand;
    private BattleDrawings? _battleDrawings;
    private int _playingClip=-1,_battleItemStage;
    private readonly string?[] _battleMarkerActors=new string?[11];
    private readonly SpriteStyle _battleHighlight=new();
    private readonly string[] _damageKeys=["battle.damage.0","battle.damage.1","battle.damage.2","battle.damage.3","battle.damage.4","battle.damage.5","battle.damage.6","battle.damage.7","battle.damage.8","battle.damage.9","battle.damage.10"];
    private readonly string[] _summaryKeys=["battle.result.summary.0","battle.result.summary.1","battle.result.summary.2"];
    private long _battlePlaybackSeen,_battleDeadline;
    private bool _battlePartyPosed,_battleFinalized;
    /// <summary>Battle frames a lost battle runs after its music fade starts (801e211c).</summary>
    public const int DefeatFrames=2;
    /// <summary>Battle frames since the party's opening animations started (2615 801e6bdc), or -1 once the battle runs.</summary>
    private int _battleOpeningTicks=-1;
    private readonly float[] _battleOpeningGround=new float[3];
    private int _battleLeaveTicks,_battleRouteIndex,_battleDeathCursor,_battleResultStage,_battleResultSlot,_battleNotice;
    private ushort _battleDeadShown,_battlePopupMask;
    private bool _battleTravelFinal,_battleClipWaiting,_battleDrawingStarted,_battleImpactDisplayed;
    /// <summary>The ability word the last on-foot PrepareAbility loaded (retail buffer 800594f0, written only by 800b7c34),
    /// or -1. It selects which drawing of a casting attack (effect op c3 2f) plays.</summary>
    private int _battleLoadedAbility=-1;

    /// <summary>Bind native combat and original audiovisual programs to this scene and the existing campaign.</summary>
    public void LoadBattle(JsonElement program,JsonElement combat,XenoWorld campaign,bool partyEntry=false)
    {
        if (Encounter!=null || ScriptEvents!=null) throw new InvalidOperationException("This scene already owns an encounter.");
        Encounter=new(campaign,combat,new(new XenogearsCombatRules()));
        // The combat package records the flag itself; packages older than that field record it only as the halted prelude.
        var combatSource=combat.GetProperty("source");
        BattleOwnsOpeningScreen=combatSource.TryGetProperty("event_enabled",out var enabled)?enabled.GetBoolean():combatSource.TryGetProperty("initial_event_halted",out var halted) && halted.GetBoolean();
        try
        {
            _battleDrawings=new(program,Encounter.State);_battleLoadedAbility=-1;
            for (int slot=0;slot<11;slot++)
            {
                var participant=Encounter.State[slot];
                if (!participant.Filled)
                {
                    // The install holds a body for every party slot its roster can fill; the live party may be smaller.
                    if(slot<3 && Field.Rigs.ContainsKey(participant.ActorId) && Field.SetRigVisibility(participant.ActorId,false)!=Error.Ok)throw new InvalidOperationException("Cannot hide an empty party slot's Gear.");
                    continue;
                }
                if(slot<3 && !_battleDrawings.Covers(slot))throw new InvalidOperationException($"The installed battle has no drawings for the live party: slot={slot} character={participant.Character.Id} mounted={participant.Mounted} gear={participant.Character.Gear.Id}. Declare this party in asset_pipeline/battle_parties.py and reinstall.");
                var body=Field.Actors[participant.ActorId];
                participant.ReadPosition=()=>new(body.Position.X,body.Position.Y,body.Position.Z);
                participant.WritePosition=value=>Field.SetActorPosition(participant.ActorId,new(value.X,value.Y,value.Z));
                participant.Position=participant.Home;
                if(Field.Rigs.TryGetValue(participant.ActorId,out var rig))rig.Visible=participant.Mounted && !participant.Hidden;
                if(Field.SpriteStates.ContainsKey(participant.ActorId) && Field.SetCharacterVisibility(participant.ActorId,!participant.Mounted && !participant.Hidden)!=Error.Ok)throw new InvalidOperationException("Cannot select the combatant's current body.");
                if (Field.GroundActor(participant.ActorId)!=Error.Ok || participant.CurrentTarget>=0 && Field.AimActor(participant.ActorId,new(ActorAimKind.Actor,Target:Encounter.State[participant.CurrentTarget].ActorId))!=Error.Ok) throw new InvalidOperationException("Cannot place the original combatant.");
            }
            using (var source=JsonDocument.Parse(FileAccess.GetFileAsBytes(_assets.ResolvedAssets[Definition.BattleInterface]))) _battleInterface=new(Field,source.RootElement,_assets.ResolvedAssets,_assets.InterfaceScaling);
            using (var source=JsonDocument.Parse(FileAccess.GetFileAsBytes(_assets.ResolvedAssets[Definition.ResultInterface]))) _resultInterface=new(Field,source.RootElement,_assets.ResolvedAssets,_assets.InterfaceScaling);
            if (Field.PrepareScreenQuads("battle.menu",_battleInterface.MenuQuadCapacity)!=Error.Ok) throw new InvalidOperationException("Cannot prepare the command ring.");
            if(Field.PrepareScreenQuads("battle.items",_battleInterface.ItemQuadCapacity)!=Error.Ok)throw new InvalidOperationException("Cannot prepare the item selector.");
            if(Field.PrepareScreenQuads("battle.party",_battleInterface.PartyQuadCapacity)!=Error.Ok)throw new InvalidOperationException("Cannot prepare the party window.");
            if(Field.PrepareScreenQuads("battle.fuel",_battleInterface.FuelQuadCapacity)!=Error.Ok)throw new InvalidOperationException("Cannot prepare the Gear fuel line.");
            for (int slot=0;slot<11;slot++) if (Field.PrepareScreenQuads(_damageKeys[slot],_battleInterface.DamageQuadCapacity)!=Error.Ok) throw new InvalidOperationException("Cannot prepare native hit-number drawings.");
            for (int slot=1;slot<=8;slot++) if (Field.PrepareScreenQuads("battle.attack_name."+slot,1)!=Error.Ok) throw new InvalidOperationException("Cannot prepare the original attack label.");
            // Select immutable drawing definitions at the import boundary.
            // Inactive party profiles never become live event cursors or
            // presentation bindings. Source addresses are remapped once.
            int count=program.GetProperty("catalog").GetArrayLength();
            var selected=new bool[count];var pending=new int[count];int read=0,write=0;
            foreach(int starter in _battleDrawings.Controllers)if(!selected[starter]) {selected[starter]=true;pending[write++]=starter;}
            foreach(var drawing in _battleDrawings.Entries) {int starter=drawing.Program; if(starter>=0 && !selected[starter]) {selected[starter]=true;pending[write++]=starter;} }
            foreach(var reaction in program.GetProperty("battle_reactions").EnumerateArray())
            {
                if(!BattleDrawings.MatchesProfile(reaction,Encounter.State,includeMountForms:true))continue;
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
            _battleDrawings.Remap(addresses);
            if(partyEntry)_battleOpeningTicks=0;
            LoadTypedEvents(program,campaign,programSlots:slots);
            Array.Clear(Encounter.State.Items.Presentable);
            foreach(int item in _battleDrawings.Items)Encounter.State.Items.Presentable[item]=true;
            Encounter.State.Controls.ItemsEnabled=_battleDrawings.Items.Length>0;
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

    /// <summary>800b853c, after the event's closing run and before the result program: a victory (outcome 0; a victory
    /// whose event set 800d2d50 counts as 1) gives every party sprite whose animation is not the death animation 0x15
    /// the victory animation, an escape (2) gives them the escape animation under the fader it has just raised, and a
    /// defeat poses nobody. tests/validate_battle_party_poses.py runs the routine. The routine walks the sprite table
    /// 800ccb3c, which only the on-foot party and the enemy sprites fill (801e67a4, called from 801e6b6c when the slot's
    /// mounted byte +8 is clear), so a Gear body keeps its stance.</summary>
    private void PosePartyAtEnd(BattleState state)
    {
        bool victory=state.Phase==BattlePhase.Victory && !state.Rewards.SilentResult;
        if(!victory && state.Phase!=BattlePhase.Escaped)return;
        // 800bc404 first: a victory frames every combatant (mask -1), an escape none (mask 0). 800bc460 takes each
        // masked slot whose record byte +7 (the hidden state) is clear and whose sprite exists; with none it leaves
        // the camera where its fit was heading.
        var controls=state.Controls;int mask=0;
        if(victory)for(int slot=0;slot<BattleState.SlotCount;slot++)if(state[slot].Filled && !state[slot].Hidden && Field.Actors.ContainsKey(state[slot].ActorId))mask|=1<<slot;
        controls.CameraActor=-1;controls.CameraTarget=-1;controls.TargetMask=mask;
        if(_battleCameraCommand is not { } camera || camera.Execute(Encounter!.World,default)!=Error.Ok)throw new InvalidOperationException("Cannot frame the battle's end.");
        if(_battleDrawings!.PartyPoses is not { } poses){GD.PushWarning("This installation predates the party's end-of-battle poses; reinstall the discs to see them.");return;}
        for(int slot=0;slot<3;slot++)
        {
            var member=state[slot];if(!member.Filled || member.Hp<=0 || member.Mounted)continue;
            int animation=victory?poses.Victory:poses.Escape;
            if(Field.SetActorAnimation(member.ActorId,"animation."+animation.ToString(System.Globalization.CultureInfo.InvariantCulture))!=Error.Ok)throw new InvalidOperationException($"Missing original end pose {animation} for party slot {slot}.");
        }
    }
    /// <summary>Advance one source tick; commands and renderer jobs retain their own exact completion receipts.</summary>
    /// <summary>Entry mode 0 (2615 801e6bdc..801e6c48): every party sprite is grounded, records its own position as its
    /// destination and takes the opening animation 0x17, whose script leaps it back down onto that position. The
    /// battle's main loop (80071248) then waits for 800ccc58, which the task 801e6d34 installs sets once 0x10 of its
    /// steps have passed (801e6c80) and every on-foot party sprite stands on its ground height (+06 == +84). The
    /// animation's remaining frames play on while the battle runs.</summary>
    private bool AdvanceOpening(BattleState state)
    {
        var openings=_battleDrawings!.OpeningPrograms;
        if(_battleOpeningTicks==0)
        {
            for(int slot=0;slot<3;slot++)
            {
                var member=state[slot];if(!member.Filled || member.Mounted)continue;
                // 800ba8f4 grounds the sprite and records that position (+a0..+a4) before 801e6d34 compares +06 with +84,
                // so the hold waits for the arena's ground height under the sprite, not for the formation row's height.
                if(Field.GroundActor(member.ActorId)!=Error.Ok)throw new InvalidOperationException("Cannot ground a party sprite for its opening.");
                _battleOpeningGround[slot]=Field.Actors[member.ActorId].Position.Y;
                int starter=_battleDrawings.Find(BattleDrawingKind.Opening,slot,BattleDrawings.OpeningAnimation,damage:-1);
                if(starter<0 || openings[slot]<0)throw new InvalidOperationException("This installation predates the party's opening animation; reinstall the battle.");
                ScriptEvents!.Start(starter);
            }
            ScriptEvents!.Drain();
        }
        if(_battleOpeningTicks++<0x10*2)return false;
        for(int slot=0;slot<3;slot++)
        {
            var member=state[slot];if(!member.Filled || member.Mounted)continue;
            if(Math.Abs(Field.Actors[member.ActorId].Position.Y-_battleOpeningGround[slot])>1f/64)return false;
        }
        _battleOpeningTicks=-1;return true;
    }
    /// <summary>A sprite takes one animation at a time (800245d8): an action or an end pose replaces what is left of
    /// the opening animation.</summary>
    private void EndOpening(int slot)
    {
        int program=_battleDrawings!.OpeningPrograms[slot];
        if(program>=0 && ScriptEvents!.Status(program) is Wol.Engine.Flow.FlowStatus.Running or Wol.Engine.Flow.FlowStatus.Delayed or Wol.Engine.Flow.FlowStatus.AwaitingSignal or Wol.Engine.Flow.FlowStatus.AwaitingPresentation)
        {ScriptEvents.Cancel(program);ScriptEvents.Drain();}
    }
    private void AdvanceBattle()
    {
        var encounter=Encounter!;var state=encounter.State;var playback=state.Queue.Playback;
        if (BattleReturned) return;
        if (_battleOpeningTicks>=0 && !AdvanceOpening(state)) return;
        if (state.Queue.NameNext && state.Queue.Actor is { Slot:>=3 } named)
        {
            _battleInterface!.DrawAttackName(named.Slot-2,0,false);state.Queue.NameNext=false;
        }
        if (state.Cycle.Stage==TurnStage.Finished && !playback.AwaitingPlayback && ScriptState!.Effects.Active==0)
        {
            Field.HideScreenQuads("battle.menu");Field.HideScreenQuads("battle.items");
            // The event's closing run (80071548) precedes the result program (80071690).
            if(!encounter.AdvanceClosing())return;
            if(!_battlePartyPosed){_battlePartyPosed=true;for(int slot=0;slot<3;slot++)EndOpening(slot);PosePartyAtEnd(state);}
            if(state.Phase==BattlePhase.Victory && state.Rewards.Cancelled) {} // 801e2624: an event that ended the battle awards nothing.
            else if(state.Phase==BattlePhase.Victory && state.Rewards.SilentResult)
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
                    for (int slot=0;slot<state.Cycle.Party.Length;slot++)
                    {
                        var actor=state[slot].Character;
                        if (_resultInterface!.DrawSummary(_summaryKeys[slot],slot,actor,unchecked(actor.PhysicalExp-state.Rewards.PhysicalRemaining[slot]),state.Rewards.PhysicalRemaining[slot],state.Rewards.Growth[actor.Id])!=Error.Ok) throw new InvalidOperationException("Cannot draw the original result summary.");
                    }
                    _battleResultStage=1;ScriptState!.Input.Pressed=0;return;
                }
                if(_battleResultStage==1 && state.Rewards.CountingExperience)
                {
                    state.Rewards.AdvanceExperienceDisplay(state,(ScriptState!.Input.Pressed&0xb0)!=0);ScriptState.Input.Pressed=0;
                    for(int slot=0;slot<state.Cycle.Party.Length;slot++)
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
                    while (_battleResultSlot<state.Cycle.Party.Length)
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
            if(state.Phase==BattlePhase.Escaped)
            {
                // 800b85f4: an escape raises the fader (800b39c0 mode 2, the subtractive blend rate, colour ff: a fade to black) over 0x28 frames and steps 0x28 frames before the
                // battle is torn down; a battle tick is half a frame.
                if(_battleLeaveTicks==0 && Field.SetScreenColorEffect(new(1,1,1,1),0x28*2,CanvasItemMaterial.BlendModeEnum.Sub)!=Error.Ok)throw new InvalidOperationException("Cannot present the escape fader.");
                if(_battleLeaveTicks++<0x28*2)return;
            }
            if(!_battleFinalized)
            {
                var finalized=encounter.FinalizeResults();if (!finalized.Succeeded) throw new InvalidOperationException(finalized.Error);
                BattleExit=encounter.Exit;BattleReturnToTitle=BattleExit==BattleExit.GameOver;_battleFinalized=true;_battleLeaveTicks=0;
                // 80070edc: end byte 0x81 fades the music to silence over 0xf0 (8003a89c) before the result program selects
                // the next mode. A battle with an event (800c3d48) first asks 801e563c, which is not converted.
                if(BattleReturnToTitle && !BattleOwnsOpeningScreen && _loop.Audio.FadeMusic(0,0xf0)!=Error.Ok)throw new InvalidOperationException("Cannot fade the music of a lost battle.");
            }
            // The result program (801e252c) then steps two battle frames (801e211c: 800716d8 twice) before it frees the
            // battle and returns; the title field's start (8007908c) replaces the fading piece with music 14. Its file
            // loads and 800b8774's conditional frame (800b87a4, gated on 800ccb34) are not counted.
            if(BattleReturnToTitle && _battleLeaveTicks++<DefeatFrames*2)return;
            BattleReturned=true;return;
        }
        var progressed=encounter.AdvanceTick();if (!progressed.Succeeded) throw new InvalidOperationException(progressed.Error);
        if (playback.AwaitingPlayback)
        {
            Field.HideScreenQuads("battle.menu");Field.HideScreenQuads("battle.items");
            ref readonly var action=ref playback.Current;var actor=state.Queue.Actor!;
            if (_battlePlaybackSeen!=playback.Requested)
            {
                _battlePlaybackSeen=playback.Requested;_battleRouteIndex=0;_battleTravelFinal=false;_battleClipWaiting=false;_battleDrawingStarted=false;_battleImpactDisplayed=false;_battleDeathCursor=0;_battleItemStage=0;
                _battleDeadline=Field.ActorPresentationTick+action.Delay;
                if(actor.Slot<3)EndOpening(actor.Slot);
                for(int slot=0;slot<3;slot++)if(action.Target==slot || (action.TargetMask&(1<<slot))!=0)EndOpening(slot);
                if (action.Kind is BattleActionKind.Attack or BattleActionKind.Approach or BattleActionKind.Relocate)
                {
                    var target=state[action.Target];
                    Field.AimActor(actor.ActorId,new(ActorAimKind.Actor,Target:target.ActorId));Field.AimActor(target.ActorId,new(ActorAimKind.Actor,Target:actor.ActorId));
                }
            }
            if (_battleClipWaiting && (ScriptState!.Effects.Active!=0 || _playingClip>=0 && ScriptEvents!.Status(_playingClip)!=Wol.Engine.Flow.FlowStatus.Complete)) return;
            _battleClipWaiting=false;
            int starter=-1;
            switch (action.Kind)
            {
                case BattleActionKind.Approach:
                    int approach=_battleDrawings!.Find(BattleDrawingKind.Approach,actor.Slot,2,target:action.Target);
                    if(approach>=0) {if(!_battleDrawingStarted) {_battleDrawingStarted=true;starter=approach;}break;}
                    if (action.Route is { } route && _battleRouteIndex<route.Length)
                    {
                        var waypoint=route[_battleRouteIndex++];ScriptState!.Effects.Destination=waypoint.Position;starter=_battleDrawings!.Find(BattleDrawingKind.Movement,actor.Slot,waypoint.Animation);
                        if(starter<0)throw new InvalidOperationException("Missing original approach drawing.");
                    }
                    else if (!_battleTravelFinal)
                    {
                        _battleTravelFinal=true;var target=state[action.Target].Position;var position=actor.Position;
                        var goal=new System.Numerics.Vector3((float)(Math.Floor(target.X*64)/64)+(position.X<target.X?-1.25f:1.25f),0,(float)(Math.Floor(target.Z*64)/64));
                        if (Math.Abs(position.X-goal.X)>1f/64 || Math.Abs(position.Z-goal.Z)>1f/64) { ScriptState!.Effects.Destination=goal;starter=_battleDrawings!.Find(BattleDrawingKind.Movement,actor.Slot,3);if(starter<0)throw new InvalidOperationException("Missing original jump drawing."); }
                    }
                    break;
                case BattleActionKind.Return:
                    int returning=_battleDrawings!.Find(BattleDrawingKind.Return,actor.Slot,4,target:action.Target);
                    if(returning>=0) {if(!_battleDrawingStarted) {_battleDrawingStarted=true;starter=returning;}break;}
                    if (!_battleDrawingStarted)
                    {
                        _battleDrawingStarted=true;var position=actor.Position;
                        if (Math.Abs(position.X-action.Home.X)>1f/64 || Math.Abs(position.Z-action.Home.Z)>1f/64) { ScriptState!.Effects.Destination=action.Home;starter=_battleDrawings!.Find(BattleDrawingKind.Movement,actor.Slot,4);if(starter<0)throw new InvalidOperationException("Missing original return drawing."); }
                    }
                    break;
                case BattleActionKind.CastPrepare:
                    if(!_battleDrawingStarted)
                    {
                        _battleDrawingStarted=true;starter=_battleDrawings!.Find(BattleDrawingKind.ItemPrepare,actor.Slot,action.Animation);
                        if(starter<0)throw new InvalidOperationException("Missing original casting preparation.");
                    }
                    break;
                case BattleActionKind.Item:
                    if(actor.Mounted && _battleItemStage<2)_battleItemStage=2;
                    if(_battleItemStage<3)
                    {
                        var kind=_battleItemStage==0?BattleDrawingKind.ItemPrepare:_battleItemStage==1?BattleDrawingKind.ItemCast:BattleDrawingKind.Item;
                        int itemAnimation=_battleItemStage==0?17:_battleItemStage==1?19:action.Item.Effect;
                        starter=_battleDrawings!.Find(kind,actor.Slot,itemAnimation);
                        if(starter<0)throw new InvalidOperationException("Missing original item drawing.");
                        _battleItemStage++;
                    }
                    else if(!_battleImpactDisplayed)throw new InvalidOperationException("The original item drawing did not publish its resource cue.");
                    break;
                case BattleActionKind.Attack:
                    if (!_battleDrawingStarted)
                    {
                        _battleDrawingStarted=true;ScriptState!.Effects.Destination=actor.Position;
                        int damage=action.Impact[action.Target].Type;
                        starter=_battleDrawings!.Find(BattleDrawingKind.Attack,actor.Slot,action.Animation,damage,action.Target,actor.Mounted?-1:_battleLoadedAbility);
                        if (starter<0) throw new InvalidOperationException($"Missing original attack drawing: actor={actor.Slot} animation={action.Animation} target={action.Target} damage={damage} mask={action.TargetMask}.");
                    }
                    else
                    {
                        bool deathsStarted=false;
                        while (_battleDeathCursor<11)
                        {
                            int slot=_battleDeathCursor++;
                            if ((action.DefeatedMask&(1<<slot))==0 || (_battleDeadShown&(1<<slot))!=0) continue;
                            _battleDeadShown|=(ushort)(1<<slot);if(_battleDrawings!.DeathInAttack(slot))continue;starter=_battleDrawings.Find(BattleDrawingKind.Death,slot,21);
                            if (starter<0) throw new InvalidOperationException($"Missing original death drawing: actor={slot} mounted={state[slot].Mounted}.");
                            ScriptEvents!.Start(starter);deathsStarted=true;
                        }
                        if(deathsStarted) { ScriptEvents!.Drain();_battleClipWaiting=true;return; }
                        starter=-1;
                    }
                    break;
                case BattleActionKind.PrepareAbility:
                    // Native context13 only loads the immutable FX resource for
                    // a Gear. Its OP73 starts playback later in the action.
                    if(actor.Mounted)
                    {
                        // 800b9eac..800b9f00: the loaded resource is the context's ability (low nine bits), read by OP73.
                        state.PreparedAbility=action.Argument&0x1ff;
                        break;
                    }
                    // On foot it is drawing action f4 (800b9420): the resource (word & 1ffh) becomes the battle's loaded
                    // ability, which a later drawing's c3 2f casts, and the sprite plays drawing 11h to its end (800bf600).
                    if(!_battleDrawingStarted)
                    {
                        if((uint)action.Argument>0x7fff)throw new InvalidOperationException("Invalid original prepared ability word.");
                        _battleDrawingStarted=true;_battleLoadedAbility=action.Argument;
                        starter=_battleDrawings!.Find(BattleDrawingKind.Pose,actor.Slot,0x11,damage:-1);
                        if(starter<0)throw new InvalidOperationException($"Missing original ability preparation drawing: actor={actor.Slot}.");
                    }
                    break;
                case BattleActionKind.Delay:if (Field.ActorPresentationTick<_battleDeadline) return;break;
                case BattleActionKind.DefaultAnimation:
                    if((action.Argument&~255)!=0)throw new InvalidOperationException("Unconverted default-animation flags.");
                    int idle=unchecked((sbyte)action.Argument);
                    if(Field.SetActorAnimation(actor.ActorId,idle<0?"":"animation."+idle,defaultForIdle:true)!=Error.Ok)throw new InvalidOperationException("Missing original default animation.");
                    break;
                case BattleActionKind.Animation:
                    if(actor.Mounted)
                    {
                        if(!_battleDrawingStarted)
                        {
                            _battleDrawingStarted=true;starter=_battleDrawings!.Find(BattleDrawingKind.Pose,actor.Slot,action.Animation,target:actor.Slot);
                            if(starter<0)throw new InvalidOperationException($"Missing original Gear pose: actor={actor.Slot} animation={action.Animation}.");
                        }
                        break;
                    }
                    if (!_battleDrawingStarted)
                    {
                        _battleDrawingStarted=true;
                        if (Field.SetActorAnimation(actor.ActorId,"animation."+action.Animation)!=Error.Ok) throw new InvalidOperationException($"Missing original pose: actor={actor.Slot} body={actor.ActorId} mounted={actor.Mounted} animation={action.Animation}.");
                    }
                    if (Field.AnimationStates.TryGetValue(actor.ActorId,out var animation) && !animation.Done) return;
                    break;
                case BattleActionKind.ShowName:
                    if (_battleInterface!.DrawAttackName((action.Owner>0?action.Owner-1:actor.Slot)-2,action.Name)!=Error.Ok) throw new InvalidOperationException("Missing original attack label.");break;
                case BattleActionKind.HideName:_battleInterface!.DrawAttackName((action.Owner>0?action.Owner-1:actor.Slot)-2,0,false);break;
                case BattleActionKind.Relocate:break; // Calculation has already moved the source formation membership.
                case BattleActionKind.Camera:
                    if(state.Script is {CameraMode:2})break;
                    if (_battleCameraCommand is not { } camera || camera.Execute(encounter.World,default)!=Error.Ok) throw new InvalidOperationException("Cannot apply the original queued camera selection.");break;
                default:throw new InvalidOperationException("Unconverted native presentation operation: "+action.Kind);
            }
            if (starter>=0)
            {
                _playingClip=starter;ScriptEvents!.Start(starter);ScriptEvents.Drain();_battleClipWaiting=true;return;
            }
            if (!encounter.CompletePlayback(playback.Requested)) throw new InvalidOperationException("The drawing no longer owns this playback receipt.");
        }
        if(state.Selection.Stage==BattleSelectionStage.List)
        {
            var items=state.Items;var selection=state.Selection;
            Field.HideScreenQuads("battle.menu");
            if((selection.Kind switch{BattleSelectionKind.Techniques=>_battleInterface!.DrawTechniques("battle.items",encounter),BattleSelectionKind.SpecialOptions=>_battleInterface!.DrawSpecialOptions("battle.items",encounter),_=>_battleInterface!.DrawItems("battle.items",items.Order,encounter.World.Inventory,selection.Cursor,selection.Scroll,selection.Pointer,items.Presentable)})!=Error.Ok)throw new InvalidOperationException("Cannot draw the original item selector.");
        }
        else
        {
        Field.HideScreenQuads("battle.items");
        if(encounter.PlayerCanAct && Field.CameraFit?.SelectionMask!=state.Controls.CameraMask)
        {
            if(_battleCameraCommand is not { } camera || camera.Execute(encounter.World,default)!=Error.Ok)throw new InvalidOperationException("Cannot frame the player's current command targets.");
        }
        if (encounter.PlayerCanAct && state.Selection.Stage==BattleSelectionStage.Idle)
        {
            if (_battleInterface!.DrawMenu("battle.menu",state.Controls.Menu,encounter.CommandMapping,state[state.Cycle.Slot].Character.CommandsEnabled)!=Error.Ok) throw new InvalidOperationException("Cannot draw the original command ring.");
        }
        else Field.HideScreenQuads("battle.menu");
        }
    }

    private void PresentBattleHits()
    {
        var state=Encounter!.State;var displays=state.Displays;var playback=state.Queue.Playback;
        // Retail 80076418 -> 800742a0 redraws the party window every frame of the encounter.
        if(_battleInterface!.DrawPartyWindow("battle.party",state)!=Error.Ok)throw new InvalidOperationException("Cannot draw the original party window. Reinstall this battle for its party window columns.");
        // 8007ff14 builds the fuel line when a mounted player's turn opens; 80074ab8 draws it until 800800e8 closes the command phase.
        // +c7 lasts until the command phase closes (800800e8); +ad until the first action commit (80085c88).
        bool cockpit=state.Phase==BattlePhase.Player && state.Cycle.Stage==TurnStage.Active && state.Cycle.Slot is >=0 and <3 && state.Cycle.Requested!=state.Cycle.Completed;
        bool decorated=cockpit && Encounter!.PlayerCanAct && state.GearStep==0 && state.PlayerPlan.Count==0 && state.Selection.Stage!=BattleSelectionStage.Committed;
        if(_battleInterface!.DrawFuelLine("battle.fuel",state,cockpit,decorated,Encounter!.World.AdvancedDeathblows)!=Error.Ok)throw new InvalidOperationException("Cannot draw the original Gear cockpit panel.");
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
            int height=actor.Mounted?(int)(Field.GetRigDrawingHeight(actor.ActorId)*64):drawing is { } frame?unchecked((ushort)(unchecked(((frame.SourceHeight??0)&255)*actor.SourceScale)/4096)):_battleDrawings!.Heights[slot];
            if (!controls.AdvanceMarker(slot,actor.Filled && Field.Actors[actor.ActorId].Visible && (drawing!=null || Field.Rigs.ContainsKey(actor.ActorId)) && (selected&(1<<slot))!=0,height,Field.ActorPresentationTick)) continue;
            ref readonly var marker=ref controls.Markers[slot];Field.Actors[identity].Visible=marker.Visible;
            _battleHighlight.Red=_battleHighlight.Green=_battleHighlight.Blue=marker.Brightness;
            if (Field.CharacterDefinitions.ContainsKey(actor.ActorId) && Field.ApplySpriteStyle(actor.ActorId,_battleHighlight)!=Error.Ok) throw new InvalidOperationException("Cannot highlight the original target.");
            if (!marker.Visible) continue;
            var point=Field.Actors[actor.ActorId].Position;
            Field.SetActorPosition(identity,new((float)(Math.Floor(point.X*64)/64),(float)(Math.Ceiling(point.Y*64)/64+marker.Height),(float)(Math.Floor(point.Z*64)/64)));
            Field.SetActorModelRotation(identity,Vector3.Axis.Y,(float)marker.Angle);
        }
    }

    private void RetireBattle()
    {
        _battleInterface?.Dispose();_resultInterface?.Dispose();_battleInterface=null;_resultInterface=null;_battleDrawings=null;_battleCameraCommand=null;
        if (Encounter is { } encounter && ReferenceEquals(encounter.World.Battle,encounter.State)) encounter.World.EndBattle();
        Encounter=null;
    }
}
