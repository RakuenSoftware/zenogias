using Godot;
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Wol.Engine.World;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Original drawing programs driven by native combat actions on the shared renderer.</summary>
public partial class ValidateNativeAttack:FieldView
{
    private AudioStreamPlayer[] _voiceChannels=[];
    private int _voiceSoundTick,_voiceSounds;
    private long _voiceStart;
    private bool _voicePlaying;
    // --capture-actor=N captures the first case drawn by (or, for a party death, killing) slot N, at --capture-tick (12).
    private static int CaptureActor=>Argument("--capture-actor=",-1);
    private static int CaptureTick=>Argument("--capture-tick=",12);
    private static int Argument(string prefix,int fallback){ foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith(prefix,StringComparison.Ordinal)) return int.Parse(argument[prefix.Length..],System.Globalization.CultureInfo.InvariantCulture); return fallback; }
    public override void Present(in Wol.Engine.Flow.PresentationReceipt receipt,in XenoPresentation command)
    {
        try
        {
            base.Present(receipt,command);
            bool playing=false;foreach (var channel in _voiceChannels) playing|=channel.Playing;
            if (playing && !_voicePlaying) { _voiceSounds++;_voiceSoundTick=(int)(Field.ActorPresentationTick-_voiceStart); }
            _voicePlaying=playing;
        }
        catch (Exception error) { throw new InvalidOperationException("Native drawing slot="+receipt.Slot+" method="+command.Execute.Method.Name+" owner="+command.Execute.Method.DeclaringType?.FullName,error); }
    }
    public override async void _Ready()
    {
        SetProcessUnhandledInput(false);
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);
            string folder="",capture="";foreach (string argument in OS.GetCmdlineUserArgs()) { if (argument.StartsWith("--fixture=")) folder=argument[10..];if (argument.StartsWith("--capture=")) capture=argument[10..]; }
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            using (var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(Path.Combine(folder,"assets.json")))) foreach (var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=Path.Combine(folder,entry.Value.GetProperty("file").GetString()!);
            assets.ResolvedAssets["test.native.arena"]=Path.Combine(folder,"arena.json");
            using var content=assets.FieldContent("test.native.arena");using var document=content["document"].AsGodotDictionary();using var textures=content["textures"].AsGodotDictionary();
            Definition=new(document);Field=new FieldScene { PresentationHz=60 };AddChild(Field);Field.SetPhysicsProcess(false);
            if (Field.LoadField(document,textures)!=Error.Ok) throw new Exception("Native attack arena failed to load.");
            Field.ControlEnabled=false;Field.SetCameraScriptMode(true);Field.PrepareEnvironment();Field.SetAmbientLight(Colors.White,false);
            Field.Camera.SetFrustum(224f*.05f/512f,new(0,52f*.05f/512f),.05f,2000);
            using (var camera=document["camera"].AsGodotDictionary()) foreach (string component in new[]{"eye","target"})
            {
                using var point=camera[component].AsGodotArray();Field.SnapCamera(component=="eye"?CameraPart.Eye:CameraPart.Target,new(point[0].AsSingle(),point[1].AsSingle(),point[2].AsSingle()));
            }
            var definitions=new System.Collections.Generic.Dictionary<string,CharacterAsset>();
            foreach (string family in new[]{"characters","effect_actors"}) foreach (var value in document[family].AsGodotArray())
            {
                using var entry=value.AsGodotDictionary();string actor=entry["id"].AsInt32().ToString(),key=entry[family=="characters"?"asset":"effect_asset"].AsString();
                if (!definitions.TryGetValue(key,out var asset))
                {
                    using var sprite=assets.CharacterContent(key);
                    if (CharacterAsset.Load(sprite["definition"].AsGodotDictionary(),sprite["images"].AsGodotDictionary(),60,out asset)!=Error.Ok) throw new Exception("Native attack drawing asset failed: "+key);
                    definitions.Add(key,asset);
                }
                if (Field.SetCharacter(actor,asset)!=Error.Ok) throw new Exception("Native attack actor failed: "+actor);
                Field.ApplyCharacterCue(new() { Kind=family=="characters"?CharacterCueKind.Visible:CharacterCueKind.Retire,Actor=actor,Flag=family=="characters" });
                if (family=="characters") Field.SetActorAnimation(actor,"animation.1");
            }
            int second=2;foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--second="))second=int.Parse(argument[9..],System.Globalization.CultureInfo.InvariantCulture);
            var world=new XenoWorld();world.Roster.AddInactive(new(0) { Hp=100,MaxHp=100,Attack=21,Hit=85,Agility=10,ApPerTurn=3 });world.Roster.AddInactive(new(second) { Hp=120,MaxHp=120,Attack=24,Hit=90,Agility=12,ApPerTurn=3,CommandLoadout=2 });world.Roster.SetActive(new[]{0,second});foreach(var fielded in world.Roster.Active)fielded.Available=true;
            using var source=JsonDocument.Parse(System.IO.File.ReadAllText(Path.Combine(folder,"encounter.json")));
            var encounter=new BattleEncounter(world,source.RootElement,new(new XenogearsCombatRules()));var state=encounter.State;
            state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=0;state.Cycle.Requested=1;state.RemainingAp=3;
            Field.GroundActor("0");Field.GroundActor("3");Field.AimActor("0",new(ActorAimKind.Actor,Target:"3"));Field.AimActor("3",new(ActorAimKind.Actor,Target:"0"));
            long beforeProgram=GC.GetTotalMemory(true);using var program=JsonDocument.Parse(System.IO.File.ReadAllText(Path.Combine(folder,"program.json")));
            var importedCases=program.RootElement.GetProperty("cases");var attackCases=new (int Actor,int Target,int Animation,int Record,int Damage,int Starter,bool Movement,bool Death,bool PartyDeath,int VoiceTick,string VoiceMarker)[importedCases.GetArrayLength()];
            for (int index=0;index<attackCases.Length;index++) { var test=importedCases[index];attackCases[index]=(test.GetProperty("actor").GetInt32(),test.GetProperty("target").GetInt32(),test.GetProperty("animation").GetInt32(),test.GetProperty("record").GetInt32(),test.GetProperty("damage").GetInt32(),test.GetProperty("starter").GetInt32(),test.TryGetProperty("movement",out var moving) && moving.GetBoolean(),test.TryGetProperty("death",out var dead) && dead.GetBoolean(),test.TryGetProperty("party_death",out var partyDead) && partyDead.GetBoolean(),test.TryGetProperty("voice_tick",out var voiceTick)?voiceTick.GetInt32():-1,test.TryGetProperty("voice_marker",out var voiceMarker)?voiceMarker.GetString()!:""); }
            LoadTypedEvents(program.RootElement,world);program.Dispose();source.Dispose();long retainedProgram=GC.GetTotalMemory(true)-beforeProgram;
            if (Array.Exists(OS.GetCmdlineUserArgs(),static argument=>argument=="--profile-pause")) { GD.Print("XENO_NATIVE_ATTACK_PROFILE_READY pid=",OS.GetProcessId());await ToSignal(GetTree().CreateTimer(45),SceneTreeTimer.SignalName.Timeout); }
            var channels=new AudioStreamPlayer[loop.Audio.GetChildCount()];for (int index=0;index<channels.Length;index++) channels[index]=loop.Audio.GetChild<AudioStreamPlayer>(index);
            _voiceChannels=channels;
            var events=ScriptEvents!;long measuredBytes=0,maxTick=0,maxHitTick=0;int measuredTicks=0,cases=0,attackCasesPlayed=0,travelCases=0,deathCases=0;bool captured=false;
            foreach (var test in attackCases)
            {
                int actor=test.Actor,animation=test.Animation,kind=test.Damage,starter=test.Starter;bool movement=test.Movement,death=test.Death,partyDeath=test.PartyDeath;
                var owner=state[actor];var recipient=state[test.Target];
                int voiceMarkerTick=-1,voiceMarkers=0;long voiceStarted=0;
                FieldScene.AnimationMarkerEventHandler voiceMarker=(body,marker)=>{ if (partyDeath && body==recipient.ActorId && (marker==test.VoiceMarker || test.VoiceMarker.Length==0 && marker.StartsWith("battle.voice.",StringComparison.Ordinal))) { voiceMarkerTick=(int)(Field.ActorPresentationTick-voiceStarted);voiceMarkers++; } };
                Field.AnimationMarker+=voiceMarker;
                for (int repeat=0;repeat<6;repeat++)
                {
                    world.RandomSeed=kind==6?5u:0u;owner.Character.SpecialAccuracy=kind==6?0:100;owner.Character.Hp=owner.Character.MaxHp=5000;recipient.Character.Hp=recipient.Character.MaxHp=5000;recipient.Character.Status7c=0;recipient.Character.Evade=0;
                    recipient.Character.Status84=kind==4?0x100:0;recipient.Character.EntityFlags=kind==5?1:0;
                    if (death || partyDeath)
                    {
                        recipient.Character.Hp=1;if (death) state.Formations[recipient.Row+8]=new() { Count=1,MemberMask=1<<recipient.Member };
                        Field.ApplyCharacterCue(new() { Kind=CharacterCueKind.Visible,Actor=recipient.ActorId,Flag=true });
                        Field.SetActorAnimation(recipient.ActorId,"animation.1");
                    }
                    Field.SetActorPosition(owner.ActorId,new(owner.Home.X,owner.Home.Y,owner.Home.Z));Field.SetActorPosition(recipient.ActorId,new(recipient.Home.X,recipient.Home.Y,recipient.Home.Z));
                    Field.AimActor(owner.ActorId,new(ActorAimKind.Actor,Target:recipient.ActorId));Field.AimActor(recipient.ActorId,new(ActorAimKind.Actor,Target:owner.ActorId));
                    var goal=animation==4 && movement?owner.Home:recipient.Home+new System.Numerics.Vector3(owner.Home.X<recipient.Home.X?-1.25f:1.25f,0,0);
                    if (movement && animation==4) Field.SetActorPosition(owner.ActorId,new(recipient.Home.X+(owner.Home.X<recipient.Home.X?-1.25f:1.25f),recipient.Home.Y,recipient.Home.Z));
                    ScriptState!.Effects.Destination=goal;
                    var action=new BattleAction(movement?(animation==4?BattleActionKind.Return:BattleActionKind.Approach):BattleActionKind.Attack,DamageRecord:test.Record,Animation:animation,TargetMask:1<<test.Target) { Home=owner.Home };
                    state.Cycle.Slot=actor;if (actor<3) state.PlayerPlan.Add(action);else state.Decisions.Plan.Add(action);state.Queue.ExpectedProgram=actor<3?BattleProgram.PlayerAttack:BattleProgram.Turn;state.Queue.Requested++;
                    var begin=encounter.Commands.ExecuteImmediate(world,new CombatCommand(CombatOperation.BeginSequence,owner));var calculate=encounter.Calculate(actor);var advance=encounter.Commands.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));
                    if (!begin.Succeeded || !calculate.Succeeded || !advance.Succeeded) throw new Exception($"Native attack preparation failed: begin={begin} calculate={calculate} advance={advance}.");
                    if (!movement && state.Queue.Playback.Current.Impact[test.Target].Type!=kind) throw new Exception($"Native damage differs: actor={actor} animation={animation} kind={kind} actual={state.Queue.Playback.Current.Impact[test.Target].Type}.");
                    foreach (var channel in channels) channel.Stop();
                    voiceMarkerTick=-1;voiceMarkers=0;voiceStarted=Field.ActorPresentationTick+1;_voiceStart=voiceStarted;_voiceSoundTick=-1;_voiceSounds=0;_voicePlaying=false;
                    long initialHit=state.Displays.Requested;events.Start(starter);events.Drain();int elapsed=0;
                    while (ScriptState!.Effects.Active!=0 && elapsed++<2400)
                    {
                        long previousHit=state.Displays.Requested,before=GC.GetAllocatedBytesForCurrentThread(),started=System.Diagnostics.Stopwatch.GetTimestamp();
                        AdvanceSourceTick();
                        long duration=System.Diagnostics.Stopwatch.GetTimestamp()-started,allocated=GC.GetAllocatedBytesForCurrentThread()-before;
                        if (repeat>=2) { measuredBytes+=allocated;measuredTicks++;maxTick=Math.Max(maxTick,duration);if (state.Displays.Requested!=previousHit) maxHitTick=Math.Max(maxHitTick,duration); }
                        if (!captured && elapsed==CaptureTick && capture!="" && (CaptureActor<0 || actor==CaptureActor || partyDeath && recipient.Slot==CaptureActor)) { for (int frame=0;frame<3;frame++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);using var image=GetViewport().GetTexture().GetImage();image.SavePng(capture);captured=true;GD.Print($"XENO_NATIVE_ATTACK_CAPTURE eye={Field.CameraEye} target={Field.CameraTarget} actor={Field.Actors[owner.ActorId].Position} visible={Field.Actors[owner.ActorId].Visible} recipient={Field.Actors[recipient.ActorId].Position}"); }
                    }
                    if (elapsed>=2400 || ScriptState.Effects.Active!=0 || !movement && !death && !partyDeath && state.Displays.Requested<=initialHit || !encounter.CompletePlayback(state.Queue.Playback.Requested)) throw new Exception($"Original playback did not retire: actor={actor} animation={animation} kind={kind} ticks={elapsed} active={ScriptState.Effects.Active}.");
                    if (death && (recipient.Character.Hp!=0 || Field.Actors[recipient.ActorId].Visible)) throw new Exception("The original enemy death did not follow its calculated lethal impact.");
                    if (partyDeath && (recipient.Character.Hp!=0 || !Field.Actors[recipient.ActorId].Visible || !Field.AnimationStates[recipient.ActorId].Done || (test.VoiceTick<0 ? voiceMarkers!=0 || _voiceSounds!=0 : voiceMarkers!=1 || voiceMarkerTick!=test.VoiceTick || _voiceSounds!=1 || _voiceSoundTick!=voiceMarkerTick))) throw new Exception($"Party death pose/voice differs: actor={recipient.ActorId} markers={voiceMarkers} sounds={_voiceSounds} marker_tick={voiceMarkerTick} sound_tick={_voiceSoundTick} expected={test.VoiceTick}.");
                    if (movement)
                    {
                        var arrived=Field.Actors[owner.ActorId].Position;
                        if (Math.Abs(arrived.X-goal.X)>1f/64 || Math.Abs(arrived.Z-goal.Z)>1f/64) throw new Exception($"Original movement missed its destination: actor={actor} animation={animation} position={arrived} goal={goal}.");
                    }
                    foreach (string effectActor in Definition.EffectActors) if (Field.AnimationStates.ContainsKey(effectActor) || Field.ActorMotion.ContainsKey(effectActor) || Field.Actors[effectActor].Visible) throw new Exception("An inactive pooled drawing retained its animation or motion: "+effectActor);
                    if (!encounter.Commands.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence)).Succeeded || !encounter.Commands.ExecuteImmediate(world,new CombatCommand(CombatOperation.FinishSequence)).Succeeded) throw new Exception("Native visual sequence finalization failed.");
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                }
                Field.AnimationMarker-=voiceMarker;
                cases++;if (movement) travelCases++;else if (death || partyDeath) deathCases++;else attackCasesPlayed++;
            }
            double micros=1e6/System.Diagnostics.Stopwatch.Frequency;
            if (measuredBytes!=0) throw new Exception("Native original attack playback allocated "+measuredBytes+" managed bytes across "+measuredTicks+" ticks.");
            GD.Print($"XENO_NATIVE_ATTACK_PASS cases={cases} hit_cue={(attackCasesPlayed>0?1:0)} native_damage={(attackCasesPlayed+deathCases>0?1:0)} travel_cases={travelCases} death_cases={deathCases} canonical_roster=1 effect_retired=1 inactive_timelines_stopped=1 original_drawings=1 shared_renderer=1 measured_ticks={measuredTicks} playback_bytes={measuredBytes} max_tick_us={maxTick*micros:F3} max_hit_tick_us={maxHitTick*micros:F3} retained_program_bytes={retainedProgram} managed_live={GC.GetTotalMemory(true)}");
            RetireTypedEvents();foreach (var asset in definitions.Values) asset.Dispose();GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString());GetTree().Quit(1); }
    }
}
