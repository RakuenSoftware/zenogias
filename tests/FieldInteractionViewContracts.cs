// SPDX-License-Identifier: AGPL-3.0-only
using Godot;using System;using System.IO;using System.Linq;
namespace Xeno.Tests;
/// <summary>Isolated original generator script, normal pad only after constructed source pose. No save/campaign promotion.</summary>
public partial class FieldInteractionViewContracts:Node
{
 public override async void _Ready(){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int code=1;try{
 var args=OS.GetCmdlineUserArgs();bool baseline=args.Contains("--baseline");var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);loop.Campaign=TitleLoop.ReadCard(File.ReadAllBytes(args.First(a=>a.StartsWith("--world-card="))[13..]),disc);loop.ChangeField(69,0);
 for(int i=0;i<1200&&(!GodotObject.IsInstanceValid(loop.DiscField)||loop.DiscField!.Host.SceneData==null);i++){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
 var v=loop.DiscField??throw new Exception("No field69");var host=v.Host;int controlled=v.State.ControlledEntity;host.PlaceActor(controlled,1086,-240);
 // Face the actual generator using the same native direction lookup as the route driver; no actor/flag/PC writes.
 var ways=new System.Collections.Generic.Dictionary<string,(double X,double Z)>();string? facing=null;
 for(int i=0;i<8;i++){ValidateDiscOpening.CameraWays(v,ways);string face=ways.OrderByDescending(p=>-p.Value.X).First().Key;if(face!=facing){if(facing!=null)RouteBattlePlayer.PressInput(facing,false);RouteBattlePlayer.PressInput(face,true);facing=face;}loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}if(facing!=null)RouteBattlePlayer.PressInput(facing,false);
 var receipt=new RouteFieldInteraction();int arrived=0,questions=0,changes=0;bool wasChoosing=false;bool power=(v.Interpreter.Get(0xc0)&64)!=0;bool initialPower=power;string? held=null;bool complete=false;
 if(initialPower)throw new Exception("Source card already has power; requires off initial state.");
 for(int tick=0;tick<6000;tick++){
 bool window=host.WindowsOpen;bool choosing=host.DialogueWindows.Windows.Any(w=>w.Owner==6&&w.Closing==0&&w.Choice==0);if(choosing&&!wasChoosing){questions++;GD.Print($"GENERATOR_QUESTION tick={tick} number={questions} queued_remaining={2-questions}");}wasChoosing=choosing;
 bool now=(v.Interpreter.Get(0xc0)&64)!=0;if(now!=power){power=now;changes++;GD.Print($"GENERATOR_POWER tick={tick} on={power} changes={changes}");}
 if(!baseline&&receipt.Observe(v.Interpreter,0,6,loop.DiscMenuOpen||loop.MainMenu.IsOpen)){complete=true;GD.Print($"GENERATOR_RECEIPT tick={tick} questions={questions} power={power}");break;}
 bool control=!window&&!host.PlayerControlHeld;string? want=null;
 if(control){if(!baseline&&receipt.Started)want=null;else if(++arrived<60)want=arrived%12<4?"ui_accept":null;else{complete=true;break;}}
 else if(window&&tick%12<4)want="ui_accept";
 if(want!=held){if(held!=null)RouteBattlePlayer.PressInput(held,false);if(want!=null)RouteBattlePlayer.PressInput(want,true);held=want;}
 loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);
 }
 if(held!=null)RouteBattlePlayer.PressInput(held,false);
 if(!complete||(!baseline&&(questions!=1||!power||changes!=1))||(baseline&&questions<2))throw new Exception($"Unexpected complete={complete} questions={questions} changes={changes} power={power}");
 GD.Print($"FIELD_INTERACTION_VIEW_PASS baseline={baseline} questions={questions} power_changes={changes} on={power} queued_remaining={2-questions}");code=0;
 }catch(Exception e){GD.PrintErr("FIELD_INTERACTION_VIEW_ERROR "+e);}GetTree().Quit(code);}
}
