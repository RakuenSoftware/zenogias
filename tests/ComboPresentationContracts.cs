// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using Xeno.Combat;
using Xeno.Disc;
using Wol.Engine.Combat;

namespace Xeno.Tests;

/// <summary>Explicit isolated native-disc Combo presentation fixture; no cards, campaign progression or victory proof.</summary>
public partial class ComboPresentationContracts : Node
{
    private TitleLoop _loop=null!;
    private DiscBattleView _view=null!;
    private string _output="";
    private int _ticks,_checks;
    private void Check(bool value,string message){if(!value)throw new Exception(message);_checks++;}
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int result=1;
        try
        {
            foreach(string arg in OS.GetCmdlineUserArgs())if(arg.StartsWith("--output="))_output=arg[9..];
            Check(_output!="" && System.IO.Path.IsPathRooted(_output),"Independent fixture output required.");
            System.IO.Directory.CreateDirectory(_output);
            _loop=GetNode<TitleLoop>("/root/TitleLoop");_loop.Paused=true;_loop.SetPhysicsProcess(false);
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");assets.ReloadAssets();Check(assets.Failure=="",assets.Failure);
            var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            var world=XenoNewGame.Create(disc);var bart=world.Roster.Get(3);bart.Available=true;bart.Mounted=false;world.Roster.SetActive([3]);
            _loop.Campaign=world;
            GD.Print("COMBO_GPU_FIXTURE explicit_unit_state=true campaign=false cards=false field=15 formation=0 party=Bart; native encounter tables/models/effects unchanged");
            _loop.StartDiscBattle(new BattleHandoff(15,0,false,null,BattleEntryMode.Scripted));
            for(int frame=0;frame<240 && !IsInstanceValid(_loop.DiscBattle) && _loop.Failure=="";frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            Check(_loop.Failure=="" && IsInstanceValid(_loop.DiscBattle),"Native battle view failed to load: "+_loop.Failure);
            _view=_loop.DiscBattle!;_view.AcknowledgePlayback=false;
            var encounter=_view.Encounter;var state=encounter.State;
            Check(encounter.EventProgram==null,"Presentation fixture must have no story event program.");
            for(int tick=0;tick<1600 && !(encounter.PlayerCanAct && state.Cycle.Slot==0 && state.Selection.Stage==BattleSelectionStage.Idle);tick++)await Tick();
            Check(encounter.PlayerCanAct && state.Cycle.Slot==0 && !state[0].Mounted && state.Controls.Menu==1,"Native player ring never became ready.");
            Check(ReferenceEquals(state[0].Character,bart),"Actual roster/body identity was replaced.");
            Check(bart.ApStock==0,"New encounter retained prior-battle AP.");
            // Authorized isolated unit state: fund presentation with a stated test budget/learned Hagan, keep recipients alive.
            bart.ApStock=28;bart.Abilities0=0x8000;
            for(int slot=3;slot<BattleState.SlotCount;slot++)if(state[slot].Filled)state[slot].Character.Hp=state[slot].Character.MaxHp=30000;
            GD.Print("COMBO_GPU_FIXTURE injected_unit_budget=28 learned=0x8000 enemy_hp_sentinel=30000 no_native_save_or_story_outcome");
            await Capture("01-ring-attack");
            await Tap("ui_right");Check(state.Controls.Menu==7,"Right did not reach native Combo page7.");await Capture("02-ring-combo");
            await Tap("ui_down");Check(state.Controls.Menu==8,"Combo Down did not reach secondary Item page8.");
            await Tap("ui_accept");Check(state.Selection.Kind==BattleSelectionKind.Items && state.Selection.Stage==BattleSelectionStage.List,"Native page8 did not open ordinary Item list.");await Capture("03-secondary-item-list");
            await Tap("ui_cancel");Check(state.Selection.Stage==BattleSelectionStage.Idle && state.Controls.Menu==8 && bart.ApStock==28,"Item cancel changed Combo budget/command.");
            await Tap("ui_right");Check(state.Controls.Menu==7,"Secondary Item Right did not return to Combo.");
            await Tap("ui_accept");Check(state.Selection.Kind==BattleSelectionKind.Combo && state.Selection.Stage==BattleSelectionStage.List,"Combo list did not open.");
            var combo=state.ComboSelection;Check(combo.LearnedCount==1 && combo.Row(0)==0 && combo.Cost(0)==4 && combo.Count==0 && combo.Budget==28,"Native Hagan compact row/cost/budget differs.");await Capture("04-combo-list");
            await Tap("ui_accept");Check(combo.Count==1 && combo.Budget==24 && bart.ApStock==28,"Append did not remain a refundable local selection.");
            await Tap("ui_cancel");Check(combo.Count==0 && combo.Budget==28 && bart.ApStock==28,"Ordinary undo failed native refund.");
            await Tap("ui_accept");await Tap("ui_accept");Check(combo.Count==2 && combo.Queued[0]==0 && combo.Queued[1]==0 && combo.Budget==20 && bart.ApStock==28,"Two ordinary Hagan appends did not preserve bank until commit.");await Capture("05-two-queued");
            await Tap("field_jump");Check(state.Selection.Cursor==7,"Native Square shortcut did not select End.");await Tap("ui_accept");Check(state.Selection.Stage==BattleSelectionStage.Targeting,"End did not open native opponent target selector.");await Capture("06-opponent-target");
            await Tap("ui_cancel");Check(state.Selection.Stage==BattleSelectionStage.List && combo.Count==2 && combo.Budget==20 && bart.ApStock==28,"Target cancel spent bank/changed queue.");await Capture("07-target-cancel-keeps-queue");
            await Tap("ui_accept");Check(state.Selection.Stage==BattleSelectionStage.Targeting,"Reconfirm End did not reopen targeting.");
            int target=state.Selection.Target;Check(target>=3 && target<BattleState.SlotCount && state[target].Filled,"Native target is not a real opponent.");
            long turn=state.Cycle.Requested;
            await Tap("ui_accept");Check(bart.ApStock==20,"Native target confirm did not spend exactly8 banked AP.");
            long queue=state.Queue.Requested;Check(state.Queue.ExpectedProgram==BattleProgram.PlayerCombo && state.Combo,"Target confirm did not queue a real native Combo.");
            int attacks=0,returns=0;long action=-1;int age=0;bool recorded=false;int[] kinds=[];
            for(int tick=0;tick<3000;tick++)
            {
                if(state.Queue.Program==BattleProgram.PlayerCombo && state.Queue.Playback.Phase==SequencePhase.Playing)
                {
                    var playback=state.Queue.Playback;
                    if(playback.Requested!=action)
                    {
                        action=playback.Requested;age=0;var current=playback.Current;
                        if(current.Kind==BattleActionKind.Attack && current.Owner==0){Check(current.DamageRecord==7 && current.TargetMask==(1<<target),"Combo substituted another attack/target.");attacks++;}
                        if(current.Kind==BattleActionKind.Return)returns++;
                        GD.Print($"COMBO_GPU_ACTION tick={_ticks} queue={queue} action={action} kind={current.Kind} record={current.DamageRecord} mask={current.TargetMask:x} combo={state.Combo} drawings={_view.Playback.Drawings} hits={_view.Playback.Hits}");
                    }
                    if(!recorded)
                    {
                        kinds=Enumerable.Range(0,state.Records.Index+1).Select(i=>state.Records.KindOf(i,"Combo presentation regression")).ToArray();
                        Check(kinds.Count(k=>k==7)==2 && kinds.Contains(0xfe),"Native records lack two Hagan rows/Return.");recorded=true;
                    }
                    if(playback.Current.Kind==BattleActionKind.Attack && ++age==24)await Capture($"08-attack-{attacks}");
                    if(playback.Current.Kind==BattleActionKind.Return && age++==0)await Capture("09-native-return");
                }
                if(state.Queue.Completed>=queue && state.Cycle.Completed>=turn)break;
                await Tick();
            }
            Check(recorded && attacks==2 && returns==1 && state.Queue.Completed>=queue && state.Cycle.Completed>=turn,"Actual drawn Combo queue/return did not complete.");
            Check(!state.Combo && bart.ApStock==20,"Command completion retained Combo flag or refunded perturn AP.");
            Check(_view.Playback.Drawings>0 && _view.Playback.Hits>0 && !_view.AcknowledgePlayback,"Effects were not actually drawn/acknowledged by the real view.");
            await Capture("10-completed-no-refund");
            System.IO.File.WriteAllText(System.IO.Path.Combine(_output,"receipt.json"),System.Text.Json.JsonSerializer.Serialize(new{kind="ISOLATED_COMBO_GPU_UNIT_FIXTURE",campaign=false,cards=false,checks=_checks,ticks=_ticks,bankBefore=28,bankAfter=bart.ApStock,attacks,returns,records=kinds,drawings=_view.Playback.Drawings,hits=_view.Playback.Hits,comboFlag=state.Combo,queue,completed=state.Queue.Completed},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            GD.Print($"COMBO_GPU_PRESENTATION_PASS checks={_checks} attacks={attacks} returns={returns} bank=28->20 native_records={string.Join(',',kinds)} actual_drawings={_view.Playback.Drawings} campaign=false cards=false");result=0;
        }
        catch(Exception error){GD.PrintErr("COMBO_GPU_PRESENTATION_FAIL "+error);}
        finally{foreach(string key in new[]{"ui_accept","ui_cancel","ui_right","ui_left","ui_up","ui_down","field_jump"})Input.ActionRelease(key);}
        GetTree().Quit(result);
    }
    private async System.Threading.Tasks.Task Tick(){_loop._PhysicsProcess(1.0/60);_ticks++;await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(_loop.Failure!="")throw new Exception(_loop.Failure);}
    private async System.Threading.Tasks.Task Tap(string action){Input.ActionPress(action);for(int i=0;i<8;i++)await Tick();Input.ActionRelease(action);for(int i=0;i<8;i++)await Tick();}
    private async System.Threading.Tasks.Task Capture(string name){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);string path=System.IO.Path.Combine(_output,name+".png");GetViewport().GetTexture().GetImage().SavePng(path);GD.Print("COMBO_GPU_CAPTURE "+path);}
}
