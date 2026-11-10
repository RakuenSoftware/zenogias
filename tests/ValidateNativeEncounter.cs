using Godot;
using System;
using System.Text.Json;
using Wol.Engine;
using Wol.Engine.Flow;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Complete original encounter through the campaign host, including the field's owned return receipt.</summary>
public partial class ValidateNativeEncounter:Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            // --assets-root=<installation> selects the owned installation the packages below supplement.
            foreach (string argument in OS.GetCmdlineUserArgs())
                if(argument.StartsWith("--assets-root=")) {assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var additions=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var entry in additions.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=folder+"/"+entry.Value.GetProperty("file").GetString();
                }
                else if (argument.StartsWith("--event=")) { int split=argument.IndexOf('=',8);assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..]; }
            }
            foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--interface-root=",StringComparison.Ordinal))
            {
                string root=argument[17..].TrimEnd('/');
                if (!(root.StartsWith("res://",StringComparison.Ordinal) || root.StartsWith("user://",StringComparison.Ordinal))) throw new ArgumentException("Use a Godot resource or user directory for interface qualification.");
                if (DirAccess.MakeDirRecursiveAbsolute(root)!=Error.Ok) throw new InvalidOperationException("Cannot prepare the interface fixture directory.");
                var keys=new System.Collections.Generic.List<string>();
                foreach (string key in assets.ResolvedAssets.Keys) if (key.StartsWith("battle.",StringComparison.Ordinal) && (key.Contains(".interface",StringComparison.Ordinal) || key.EndsWith(".result_interface",StringComparison.Ordinal))) keys.Add(key);
                foreach (string key in keys)
                {
                    byte[] bytes=FileAccess.GetFileAsBytes(assets.ResolvedAssets[key]);string path=root+"/"+key+".json";
                    using var output=FileAccess.Open(path,FileAccess.ModeFlags.Write);
                    if(output==null)throw new InvalidOperationException("Cannot write the interface fixture.");
                    output.StoreBuffer(bytes);assets.ResolvedAssets[key]=path;
                }
                if(keys.Count<2)throw new InvalidOperationException("Missing the command and Result interface definitions.");
                GD.Print("XENO_NATIVE_INTERFACE_PATHS scheme=",root.StartsWith("res://",StringComparison.Ordinal)?"res":"user"," definitions=",keys.Count);
            }
            bool escape=Array.IndexOf(OS.GetCmdlineUserArgs(),"--escape")>=0,defeat=Array.IndexOf(OS.GetCmdlineUserArgs(),"--defeat")>=0;
            bool batchDeath=Array.IndexOf(OS.GetCmdlineUserArgs(),"--batch-death")>=0,batchPrepared=false,batchStarted=false,batchFinished=false;
            BattleEffectInvocation? firstDeath=null,secondDeath=null;long batchReceipt=0;
            bool sequenceCheck=Array.IndexOf(OS.GetCmdlineUserArgs(),"--sequence-check")>=0,sequencePaused=false,sawShow=false,sawHide=false,sawZero=false,sawStrike=false;
            long delayFirstTick=-1;
            bool holdResults=Array.IndexOf(OS.GetCmdlineUserArgs(),"--hold-result-confirm")>=0,heldResultChecked=false;int heldResultTicks=0;
            string capture="";foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--capture=")) capture=argument[10..];
            bool captured=false;int groundTicks=0;BattleState? finalState=null;
            loop.ChangeField(15);
            XenoWorld? campaign=null;CharacterState? fei=null;FieldView? source=null;
            FlowRuntime<XenoWorld,XenoPresentation>? originalEvents=null;long parkedClock=-1;
            long loadBytes=0,loadStart=0,loadHeap=0;
            bool invoked=false,sawBattle=false,sawResults=false,defended=false;int attacks=0,enemyAttacks=0,ready=0,publishedInputs=0;long lastReceipt=0,tickBytes=0,maxTick=0;int measuredTicks=0;
            for (int tick=0;tick<60000;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue; }
                if (defeat && sawBattle && loop.FieldId<0 && loop.Title!=null)
                {
                    if(batchDeath && (!batchStarted || !batchFinished))throw new InvalidOperationException("The multi-target death batch did not finish through its actual drawings.");
                    if (loop.Campaign!=null || loop.NativeBattle!=null || IsInstanceValid(source)) throw new InvalidOperationException("Defeat retained its campaign or suspended field.");
                    if(finalState==null || finalState.Rewards.ResultCode!=0x81 || !finalState.Rewards.Finalized || finalState.Rewards.Ready || finalState.Rewards.GoldCommitted || finalState.Rewards.Delivered || finalState.Queue.Requested!=finalState.Queue.Completed || finalState.Queue.Playback.AwaitingPlayback)throw new InvalidOperationException("Defeat bypassed native playback or awarded victory rewards.");
                    if (tickBytes!=0) throw new InvalidOperationException("Native combat playback allocated "+tickBytes+" bytes.");
                    GD.Print($"XENO_NATIVE_COMBAT_TICKS measured={measuredTicks} bytes={tickBytes} max_us={maxTick*1e6/System.Diagnostics.Stopwatch.Frequency:F3}");
                    GD.Print("XENO_NATIVE_DEFEAT_PASS original_death=1 title_return=1 scene_retired=1 canonical_record=1");GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);return;
                }
                var view=loop.FieldView??throw new InvalidOperationException("The host has no current scene.");
                if (campaign==null) { campaign=loop.Campaign!;fei=campaign.Roster.Get(0);source=view; }
                if (!ReferenceEquals(loop.Campaign,campaign) || !ReferenceEquals(campaign.Roster.Get(0),fei)) throw new InvalidOperationException("Combat replaced the campaign or Fei record.");
                if (!invoked && view.ScriptState!.InitializedCount==view.ScriptState.Entities.Length)
                {
                    loadHeap=GC.GetTotalMemory(true);loadBytes=GC.GetTotalAllocatedBytes(true);loadStart=System.Diagnostics.Stopwatch.GetTimestamp();
                    invoked=true;originalEvents=view.ScriptEvents;view.ScriptEvents!.Start(view.ScriptEvents.ProgramCount-1);view.ScriptEvents.Drain();
                }
                if (view.Encounter is { } encounter)
                {
                    if(!sawBattle)
                    {
                        long loaded=GC.GetTotalAllocatedBytes(true)-loadBytes;
                        double seconds=(System.Diagnostics.Stopwatch.GetTimestamp()-loadStart)/(double)System.Diagnostics.Stopwatch.Frequency;
                        long heap=GC.GetTotalMemory(true);
                        using var process=System.Diagnostics.Process.GetCurrentProcess();
                        GD.Print($"XENO_NATIVE_COMBAT_LOAD allocated_bytes={loaded} before_managed_bytes={loadHeap} retained_managed_bytes={heap} peak_working_set={process.PeakWorkingSet64} seconds={seconds:F3} programs={view.ScriptEvents!.ProgramCount}");
                        if(Array.IndexOf(OS.GetCmdlineUserArgs(),"--heap-profile")>=0)await ToSignal(GetTree().CreateTimer(30),SceneTreeTimer.SignalName.Timeout);
                    }
                    sawBattle=true;var state=encounter.State;finalState=state;
                    if((batchDeath || sequenceCheck) && !batchPrepared)
                    {
                        batchPrepared=true;
                        if(campaign.Roster.Active.Count!=2 || batchDeath && !defeat)throw new InvalidOperationException("The presentation qualification requires two original party members; the death batch requires defeat return.");
                        foreach(var member in campaign.Roster.Active) {member.Hp=sequenceCheck?50000:1;member.Evade=0;}
                        int owner=-1;BattleAction strike=default;
                        foreach(int candidate in state.Cycle.Enemies)
                        {
                            var decision=encounter.Decide(candidate,BattleProgram.Turn);if(!decision.Succeeded)throw new InvalidOperationException(decision.Error);
                            foreach(var action in state.Decisions.Plan)if(action.Kind==BattleActionKind.Attack) {strike=action with {TargetMask=3};owner=candidate;break;}
                            if(owner>=0)break;
                        }
                        if(owner<0)throw new InvalidOperationException("The original formation has no attack to qualify.");
                        var enemy=state[owner];
                        if(batchDeath) {enemy.Character.Hit=255;enemy.Character.Attack=255;}
                        state.Decisions.Plan.Clear();
                        if(sequenceCheck)
                        {
                            state.Decisions.Plan.Add(new(BattleActionKind.Delay,Delay:2));state.Decisions.Plan.Add(new(BattleActionKind.ShowName,Name:10));
                            state.Decisions.Plan.Add(new(BattleActionKind.HideName));state.Decisions.Plan.Add(new(BattleActionKind.Delay));
                        }
                        state.Decisions.Plan.Add(strike);
                        state.Phase=BattlePhase.Enemy;state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=owner;state.Cycle.Requested=1;
                        state.Queue.Requested=1;state.Queue.ExpectedActor=enemy;state.Queue.ExpectedProgram=BattleProgram.Turn;
                        var begin=encounter.Commands.ExecuteImmediate(campaign,new(CombatOperation.BeginSequence,enemy));if(!begin.Succeeded)throw new InvalidOperationException(begin.Error);
                        var calculated=encounter.Calculate(owner);if(!calculated.Succeeded)throw new InvalidOperationException(calculated.Error);
                        if(batchDeath && state.Queue.Playback.Preparation[0].DefeatedMask!=3)throw new InvalidOperationException("The original attack did not defeat both actual roster members.");
                        if(sequenceCheck)
                        {
                            state.Decisions.Plan.Add(new(BattleActionKind.Delay,Delay:99));
                            if(state.Queue.Playback.Preparation[0].Delay!=2 || state.Queue.Playback.Requested!=0 || state.Queue.PlanCompleted!=state.Queue.PlanRequested)throw new InvalidOperationException("Preparation lost ownership or published playback before its source update.");
                        }
                        state.Queue.Playback.AppendPrepared(new(BattleActionKind.Return) {Home=enemy.Home});
                        if(batchDeath)
                        {
                        using var drawing=JsonDocument.Parse(System.IO.File.ReadAllText(assets.ResolvedAssets[$"battle.15.{encounter.Formation}.cinematic"]));
                        foreach(var clip in drawing.RootElement.GetProperty("battle_clips").EnumerateArray())
                        {
                            int slot=clip.GetProperty("actor").GetInt32();
                            if(slot>1 || clip.GetProperty("kind").GetString()!="death" || clip.GetProperty("character").GetInt32()!=state[slot].Character.Id)continue;
                            string key=clip.GetProperty("request")[1].GetString()!;int index=0;
                            foreach(var definition in drawing.RootElement.GetProperty("world").GetProperty("battle_effects").EnumerateObject())
                            {
                                if(!(definition.Value.TryGetProperty("requested",out _) || definition.Value.TryGetProperty("completed",out _) || definition.Value.TryGetProperty("running",out _)))continue;
                                if(definition.Name==key) {if(slot==0)firstDeath=view.ScriptState!.Effects.Invocations[index];else secondDeath=view.ScriptState!.Effects.Invocations[index];break;}index++;
                            }
                        }
                        if(firstDeath==null || secondDeath==null)throw new InvalidOperationException("The party has no bound original death programs.");
                        }
                    }
                    if(sequenceCheck && batchPrepared)
                    {
                        var playback=state.Queue.Playback;
                        if(playback.Requested==1)
                        {
                            if(delayFirstTick<0)delayFirstTick=view.Field.ActorPresentationTick;
                            bool done=playback.Completed==1;long delayElapsed=view.Field.ActorPresentationTick-delayFirstTick;
                            if(done!=(delayElapsed>=2))throw new InvalidOperationException("The two-update delay changed duration.");
                            if(!sequencePaused)
                            {
                                sequencePaused=true;long clock=view.Field.ActorPresentationTick;loop.Paused=true;
                                for(int paused=0;paused<100;paused++)loop._PhysicsProcess(1d/60);
                                loop.Paused=false;
                                if(view.Field.ActorPresentationTick!=clock || playback.Completed!=0)throw new InvalidOperationException("A paused actor clock advanced its delay.");
                            }
                        }
                        else if(playback.Requested==2)
                        {
                            if(playback.Current.Kind!=BattleActionKind.ShowName || playback.Completed!=2 || !view.Field.ScreenQuads["battle.attack_name."+(state.Queue.Actor!.Slot-2)].Active)throw new InvalidOperationException("The original attack name was not drawn on its source update.");sawShow=true;
                        }
                        else if(playback.Requested==3)
                        {
                            if(!sawShow || playback.Current.Kind!=BattleActionKind.HideName || playback.Completed!=3 || view.Field.ScreenQuads["battle.attack_name."+(state.Queue.Actor!.Slot-2)].Active)throw new InvalidOperationException("The original attack name did not hide on the following source update.");sawHide=true;
                        }
                        else if(playback.Requested==4)
                        {
                            if(!sawHide || playback.Current.Kind!=BattleActionKind.Delay || playback.Completed!=4)throw new InvalidOperationException("The zero delay failed to consume its own source update.");sawZero=true;
                        }
                        else if(playback.Requested==5)
                        {
                            if(!sawZero || playback.Current.Kind!=BattleActionKind.Attack || state.Cycle.Completed!=0)throw new InvalidOperationException("The attack bypassed its source operations or completed its turn before playback.");sawStrike=true;
                        }
                        if(state.Queue.Completed==1)
                        {
                            if(!sawStrike || !sequencePaused || playback.Requested!=6 || playback.Completed!=6 || state.Queue.Program!=BattleProgram.Turn || state.Decisions.EndTurnSlot!=-1)throw new InvalidOperationException("The sequence failed to retire its exact attack/return receipts.");
                            GD.Print("XENO_NATIVE_SEQUENCE_PRESENTATION_PASS owned_plan=1 calculation_barrier=1 source_delay=2 paused_updates=100 zero_delay=1 show_hide=1 exact_attack_receipt=1 return_awaited=1 own_turn_no_post_program=1");GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);return;
                        }
                    }
                    if(batchDeath && batchPrepared)
                    {
                        bool first=firstDeath!.Requested!=0,second=secondDeath!.Requested!=0;
                        if(first!=second)throw new InvalidOperationException("A multi-target hit serialized its death drawings.");
                        if(first && !batchStarted)
                        {
                            batchStarted=true;batchReceipt=state.Queue.Playback.Requested;
                            if(state.Queue.Playback.Current.Kind!=BattleActionKind.Attack || state.Queue.Playback.Completed==batchReceipt)throw new InvalidOperationException("Death drawings started after the attack receipt retired.");
                        }
                        if(batchStarted)
                        {
                            if(firstDeath.Requested!=1 || secondDeath.Requested!=1)throw new InvalidOperationException("A death drawing restarted.");
                            bool done=firstDeath.Completed==firstDeath.Requested && secondDeath.Completed==secondDeath.Requested;
                            if(!done && state.Queue.Playback.Completed>=batchReceipt)throw new InvalidOperationException("Return began before all death drawings retired.");
                            if(done && !batchFinished) {batchFinished=true;GD.Print("XENO_NATIVE_DEATH_BATCH_PASS bodies=2 same_source_tick=1 all_bodies_awaited=1 no_restarts=1 original_drawings=1");}
                        }
                    }
                    if(groundTicks++<2)for(int slot=0;slot<11;slot++)if(state[slot].Filled)
                    {
                        var point=view.Field.Actors[state[slot].ActorId].Position;var surface=view.Field.SurfacePosition(point,-1,view.Field.WalkmeshLayers[0]);
                        if(!surface.Ok || point.DistanceTo(surface.Position)>.0001f)throw new InvalidOperationException("First combat frame lost its original terrain support: "+slot);
                    }
                    if(parkedClock<0) parkedClock=originalEvents!.Tick;
                    if(originalEvents!.Tick!=parkedClock) throw new InvalidOperationException("The retained field advanced during combat.");
                    for (int slot=0;slot<campaign.Roster.Active.Count;slot++) if (!ReferenceEquals(state[slot].Character,campaign.Roster.Active[slot])) throw new InvalidOperationException("Combat owns a character copy.");
                    if (state.Queue.Playback.AwaitingPlayback && lastReceipt!=state.Queue.Playback.Requested)
                    {
                        lastReceipt=state.Queue.Playback.Requested;if (state.Queue.Playback.Current.Kind==BattleActionKind.Attack) { attacks++;if (state.Queue.Actor!.Slot>=3) enemyAttacks++; }
                        // Retail 80087af0 -> 80079840: a party attack input publishes the enemy target's reaction inputs
                        // (word 7 attacker mask, bytes 9..13 descriptor and record) before its own commit.
                        ref readonly var played=ref state.Queue.Playback.Current;
                        if(played.Kind==BattleActionKind.Attack && state.Queue.Program==BattleProgram.PlayerAttack && state.Queue.Actor!.Slot<3 && played.Target>=3)
                        {
                            var inputs=state.Decisions.Enemies[played.Target-3];
                            if(inputs.Words[7]!=1<<state.Queue.Actor.Slot || inputs.Bytes[13]!=(byte)played.DamageRecord || inputs.Bytes[9]!=state.LastAttack.Kind || inputs.Bytes[9]==0)
                                throw new InvalidOperationException($"A party attack did not publish its target's reaction inputs: word7={inputs.Words[7]} byte9={inputs.Bytes[9]} byte13={inputs.Bytes[13]} record={played.DamageRecord}.");
                            publishedInputs++;
                        }
                    }
                    bool waitEnemy=Array.IndexOf(OS.GetCmdlineUserArgs(),"--wait-enemy")>=0 && enemyAttacks==0;
                    if (encounter.PlayerCanAct && (defeat || waitEnemy))
                    {
                        if (state.FormationCommitted) { if (!encounter.EndAttack()) throw new InvalidOperationException("The native return command failed."); }
                        else if (defeat || state.SelectedTarget>=3 && state[state.Cycle.Slot].Row==state[state.SelectedTarget].Row)
                        { if (!encounter.Defend()) throw new InvalidOperationException("The original Defend command failed.");defended=true; }
                    }
                    int buttons=0;
                    if ((tick&1)==0 && encounter.PlayerCanAct && !defeat) buttons=escape?(state.Controls.EscapeCommand?0x20:0x8000):(waitEnemy || state.RemainingAp<3) && state.Controls.AttackPage?0x80:0x20;
                    if (escape && state.Phase==BattlePhase.Escaped) sawResults=true;
                    bool holding=false;
                    if (state.Phase==BattlePhase.Victory)
                    {
                        sawResults=true;
                        if(state.Rewards.SilentResult)
                        {
                            foreach(var display in view.Field.ScreenQuads)if(display.Key.StartsWith("battle.result.",StringComparison.Ordinal) && display.Value.Active)throw new InvalidOperationException("Silent Result displayed a result page.");
                        }
                        else if(holdResults && !heldResultChecked)
                        {
                            holding=true;Input.ActionPress("ui_accept");heldResultTicks++;
                            if(heldResultTicks>=120 && !state.Rewards.CountingExperience)
                            {
                                if(state.Rewards.Delivered || view.Field.ScreenQuads.TryGetValue("battle.result.progression",out var page) && page.Active)throw new InvalidOperationException("Held confirm advanced beyond the original summary.");
                                heldResultChecked=true;holding=false;Input.ActionRelease("ui_accept");buttons=0;
                                GD.Print("XENO_NATIVE_COMBAT_RESULT_HOLD_PASS source_ticks=",heldResultTicks," no_page_skip=1 fresh_press_required=1");
                            }
                        }
                        else if(tick%10==0)buttons=0x20;
                    }
                    if(!holding)view.SetSourceInput(buttons);
                    if (escape && state.Phase==BattlePhase.Escaped) sawResults=true;
                    if (!defeat && state.Phase==BattlePhase.Defeat) throw new InvalidOperationException("The source campaign party lost the qualification battle.");
                }
                else if (sawBattle && loop.NativeBattle==null)
                {
                    if (view!=source || view.ScriptEvents!=originalEvents || originalEvents!.Status(originalEvents.ProgramCount-1)!=FlowStatus.Complete || !view.Field.Camera.Current || campaign.Battle!=null || !sawResults || !escape && attacks<1) throw new InvalidOperationException("The original encounter did not retire and resume its exact field.");
                    if (defended && !escape && enemyAttacks==0) throw new InvalidOperationException("The qualification encounter never played its enemy attack.");
                    if (++ready==60)
                    {
                        if(holdResults && !heldResultChecked)throw new InvalidOperationException("The held-confirm qualification never reached its summary.");
                        if (tickBytes!=0) throw new InvalidOperationException("Native combat playback allocated "+tickBytes+" bytes.");
                        GD.Print($"XENO_NATIVE_COMBAT_TICKS measured={measuredTicks} bytes={tickBytes} max_us={maxTick*1e6/System.Diagnostics.Stopwatch.Frequency:F3}");
                        if(!escape && publishedInputs<1)throw new InvalidOperationException("No party attack published reaction inputs.");
                        GD.Print($"XENO_NATIVE_COMBAT_REACTION_INPUTS published={publishedInputs}");
                        GD.Print($"{(escape?"XENO_NATIVE_ESCAPE_HOST_PASS":"XENO_NATIVE_ENCOUNTER_PASS")} attacks={attacks} enemy_attacks={enemyAttacks} results=1 field_resume=1 same_campaign=1 same_fei=1 native_rules=1 original_drawings=1");
                        GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);return;
                    }
                }
                bool measure=view.Encounter is { } playing && playing.State.Queue.Playback.AwaitingPlayback && playing.State.Cycle.Stage!=TurnStage.Finished && playing.State.Queue.Playback.Current.Kind is BattleActionKind.Attack or BattleActionKind.Approach or BattleActionKind.Return;
                long before=GC.GetAllocatedBytesForCurrentThread(),started=System.Diagnostics.Stopwatch.GetTimestamp();
                loop._PhysicsProcess(1d/60);
                long elapsed=System.Diagnostics.Stopwatch.GetTimestamp()-started,allocated=GC.GetAllocatedBytesForCurrentThread()-before;
                if (measure)
                {
                    measuredTicks++;tickBytes+=allocated;maxTick=Math.Max(maxTick,elapsed);
                    if (allocated!=0) GD.Print($"XENO_NATIVE_COMBAT_ALLOCATION tick={view.Field.ActorPresentationTick} bytes={allocated} phase={view.Encounter?.State.Queue.Playback.Phase} action={(view.Encounter?.State.Queue.Playback.Phase==Wol.Engine.Combat.SequencePhase.Playing?view.Encounter.State.Queue.Playback.Current.Kind:BattleActionKind.End)} active={view.ScriptState?.Effects.Active}");
                }
                if (!captured && capture!="" && view.Encounter is { } shown && shown.State.Queue.Playback.AwaitingPlayback && shown.State.Queue.Playback.Current.Kind==BattleActionKind.Attack)
                {
                    captured=true;for (int frame=0;frame<3;frame++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    using var image=GetViewport().GetTexture().GetImage();image.SavePng(capture);
                }
                if (tick%30==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException($"The native encounter did not finish: battle={sawBattle} results={sawResults} attacks={attacks} phase={loop.FieldView?.Encounter?.State.Phase}.");
        }
        catch (Exception error) { GD.PushError(error.ToString());GetTree().Quit(1); }
        finally { Input.ActionRelease("ui_accept"); }
    }
}
