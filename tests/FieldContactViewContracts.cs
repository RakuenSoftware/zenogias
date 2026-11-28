// SPDX-License-Identifier: AGPL-3.0-only
using Godot;using System;using System.IO;using System.Linq;using System.Collections.Generic;
namespace Xeno.Tests;
/// <summary>Isolated original69 gondola contact, constructed nearby pose; native choreography and normal pad only.</summary>
public partial class FieldContactViewContracts:Node
{
 public override async void _Ready(){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int code=1;try{
 var args=OS.GetCmdlineUserArgs();bool queuedNo=args.Contains("--queued-no"),readPause=!args.Contains("--without-read-pause");int phase=int.Parse(args.FirstOrDefault(a=>a.StartsWith("--confirm-phase="))?[16..]??"0");var reader=new RouteDialogueReadPause();var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);loop.Campaign=TitleLoop.ReadCard(File.ReadAllBytes(args.First(a=>a.StartsWith("--world-card="))[13..]),disc);loop.ChangeField(69,0);
 for(int i=0;i<1200&&(!GodotObject.IsInstanceValid(loop.DiscField)||loop.DiscField!.Host.SceneData==null);i++){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
 var v=loop.DiscField??throw new Exception("No field69");var host=v.Host;int controlled=v.State.ControlledEntity;host.PlaceActor(controlled,173,535);host.PlaceActor(5,240,570);
 var receipt=new RouteFieldInteraction();var ways=new Dictionary<string,(double X,double Z)>();string? held=null;int starts=0,questions=0,readingLeft=0;bool active=false,choosing=false,complete=false;RouteBattlePlayer? battlePlayer=null;Xeno.Combat.BattleEncounter? encounter=null;
 for(int tick=0;tick<40000;tick++){
 if(loop.DiscBattleRequest!=null||GodotObject.IsInstanceValid(loop.DiscBattle)){
 if(loop.DiscBattle is{} battle){if(encounter!=battle.Encounter){encounter=battle.Encounter;battlePlayer=new RouteBattlePlayer(message=>{});}string? action=loop.Paused?null:battlePlayer!.Step(encounter,battle.PresentedAction);if(action!=held){if(held!=null)RouteBattlePlayer.PressInput(held,false);if(action!=null)RouteBattlePlayer.PressInput(action,true);held=action;}}
 loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);continue;}
 if(battlePlayer!=null){if(held!=null){RouteBattlePlayer.PressInput(held,false);held=null;}GD.Print("CONTACT_BATTLE_RETURN field="+loop.FieldId);battlePlayer=null;encounter=null;}
 bool slot=v.Interpreter.Entities[14].Slots.Any(s=>!s.IsFree&&s.Script==3&&s.Priority==4);if(slot&&!active)starts++;active=slot;
 bool choice=host.DialogueWindows.Windows.Any(w=>w.Owner==14&&w.Closing==0&&w.Choice==0);if(choice&&!choosing)questions++;choosing=choice;
 if(queuedNo&&questions==1&&v.Interpreter.Entities[14].DialogueChoice==3&&!host.WindowsOpen&&v.State.Control.PlayerHold==0){complete=true;GD.Print($"CONTACT_NO_ACCEPTED tick={tick} native_answer=3 starts={starts}");break;}
 if(tick%600==0){host.TryActorPosition(controlled,out var debugAt);GD.Print($"CONTACT_READ_TRACE tick={tick} actor={controlled} at={debugAt.X>>16},{debugAt.Y>>16},{debugAt.Z>>16} hold={v.State.Control.PlayerHold} starts={starts} questions={questions} pc={v.Interpreter.Entities[14].Pc:x} windows={host.WindowsOpen}");}
 if(receipt.Observe(v.Interpreter,0,14,loop.DiscMenuOpen||loop.MainMenu.IsOpen,contact:true)){complete=true;host.TryActorPosition(controlled,out var at);GD.Print($"CONTACT_RECEIPT tick={tick} at={at.X>>16},{at.Y>>16},{at.Z>>16} field={v.FieldId} starts={starts} questions={questions}");break;}
 string? want=null;
 if(host.WindowsOpen){if((tick+phase)%12<4)want="ui_accept";}
 if(queuedNo){var foreground=host.DialogueWindows.Windows.FirstOrDefault(w=>w.Closing==0&&w.Age==0);if(foreground?.Choice==0){reader.Observe(foreground);want=(tick+phase)%12<4?(foreground.ChoiceCursor==1?"ui_accept":"ui_down"):null;}else if(readPause){if(readingLeft>0){readingLeft--;want=null;}else{int reading=reader.Observe(foreground);if(reading!=0){readingLeft=reading==2?Math.Max(2,v.FrameVblanks)*2-1:0;want=null;}}}}
 // The constructed pose is already inside the native contact box: idle physics, not a direction, starts script3.
 if(want!=held){if(held!=null)RouteBattlePlayer.PressInput(held,false);if(want!=null)RouteBattlePlayer.PressInput(want,true);held=want;}
 loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);
 }
 if(held!=null)RouteBattlePlayer.PressInput(held,false);host.TryActorPosition(controlled,out var end);
 double moved=Math.Sqrt(Math.Pow((end.X>>16)-173,2)+Math.Pow((end.Z>>16)-570,2));
 if(!complete||starts!=1||questions!=1||(queuedNo?moved>100:moved<500))throw new Exception($"Gondola not completed once: complete={complete} starts={starts} questions={questions} queuedNo={queuedNo} end={end}");
 GD.Print($"FIELD_CONTACT_VIEW_PASS native_contact3=1 normal_yes={(queuedNo?0:1)} queued_no={(queuedNo?1:0)} read_pause={(readPause?1:0)} phase={phase} samefield_transport={(queuedNo?0:1)} final={end.X>>16},{end.Y>>16},{end.Z>>16}");code=0;
 }catch(Exception e){GD.PrintErr("FIELD_CONTACT_VIEW_ERROR "+e);}GetTree().Quit(code);}
}
