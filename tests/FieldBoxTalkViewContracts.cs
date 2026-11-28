// SPDX-License-Identifier: AGPL-3.0-only
using Godot;using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Threading.Tasks;
namespace Xeno.Tests;
// Analysis-only: constructed p56 Maison-complete context and nearby floor pose; no card writes or route promotion.
public partial class FieldBoxTalkViewContracts:Node
{
 TitleLoop loop=null!;DiscFieldView v=null!;
 async Task Tick(string? input=null,int n=1){if(input!=null)RouteBattlePlayer.PressInput(input,true);for(int i=0;i<n;i++){loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}if(input!=null)RouteBattlePlayer.PressInput(input,false);}
 public override async void _Ready(){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int exit=1;try{
 loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);string card=OS.GetCmdlineUserArgs().First(x=>x.StartsWith("--world-card="))[13..];loop.Campaign=TitleLoop.ReadCard(File.ReadAllBytes(card),disc);loop.Campaign.Variables.Write(0,56);loop.Campaign.Variables.Write(0x1c2,loop.Campaign.Variables.Read(0x1c2,false)|3);loop.ChangeField(75,0);
 for(int i=0;i<1200&&(!GodotObject.IsInstanceValid(loop.DiscField)||loop.DiscField!.Host.SceneData==null);i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
 v=loop.DiscField??throw new Exception("No75");await Tick(null,120);int actor=v.State.ControlledEntity;int corner=int.Parse(OS.GetCmdlineUserArgs().FirstOrDefault(x=>x.StartsWith("--corner="))?[9..]??"0");int startX=537+((corner&1)==0?-8:8),startZ=-150+((corner&2)==0?-8:8);v.Host.PlaceActor(actor,startX,startZ);var ways=new Dictionary<string,(double X,double Z)>();ValidateDiscOpening.CameraWays(v,ways);string north=ways.OrderBy(p=>p.Value.Z).First().Key;for(int ticks=0;ticks<120;ticks++){v.Host.TryActorPosition(actor,out var now);if(RouteFieldTalk.BoxReached(v.Host,19,now))break;await Tick(north);}await Tick(north,8);await Tick(null,4);v.Host.TryActorPosition(actor,out var at);GD.Print($"SHOP75_STAGE constructed=p56/1c2bits0,1 corner={corner} controlled={actor} at={at.X>>16},{at.Y>>16},{at.Z>>16} north={north}");
 bool chosen=false;int questions=0;for(int t=0;t<1600&&!loop.GearShop.IsOpen;t++){
 var w=v.Host.DialogueWindows.Windows.FirstOrDefault(w=>w.Closing==0&&w.Owner==19);if(w is {Choice:0,Age:0,Transition:0}){questions++;while(w.ChoiceCursor<2){await Tick("ui_down",2);await Tick(null,8);}GD.Print($"SHOP75_CHOICE cursor={w.ChoiceCursor} first={w.ChoiceFirst} count={w.ChoiceCount}");await Tick("ui_accept",2);await Tick(null,8);chosen=true;}
 else if(t%60==0&&(w==null||w.Text.Stopped!=0)){await Tick("ui_accept",2);await Tick(null,8);}else await Tick();}
 if(!loop.GearShop.IsOpen||loop.GearShop.State!.Merchant.Merchant!=3||!chosen||questions!=1)throw new Exception("Normal interaction did not open exactmerchant3");
 var p=new RouteBattlePlayer.DiscMenuPlayer(enginePilot:3,engineTarget:5,armorPilot:3,armorTarget:7);uint before=loop.Campaign.Gold;for(int t=0;loop.GearShop.IsOpen&&t<4000;t++){string? input=p.Step(loop);if(p.Decision!="")throw new Exception(p.Decision);await Tick(input);}p.Finish(loop);if(p.Decision!=""||loop.GearShop.IsOpen)throw new Exception("Shop did not finish");
 for(int t=0;t<300;t++){var w=v.Host.DialogueWindows.Windows.FirstOrDefault(w=>w.Closing==0&&w.Owner==19);if(t%60==0&&w!=null&&w.Text.Stopped!=0)await Tick("ui_accept",2);else await Tick();}
 var gear=loop.Campaign.Roster.Get(3).Gear;if(gear.EngineId!=5||gear.ArmourId!=7)throw new Exception("Wrong Bart equipment");GD.Print($"FIELD_BOX_TALK_VIEW_PASS merchant=3 questions={questions} engine={gear.EngineId} armour={gear.ArmourId} gold={before}->{loop.Campaign.Gold} request={v.State.Menus.Request:x2} pending={v.State.Menus.Pending}");exit=0;
 }catch(Exception e){GD.PrintErr("FIELD_BOX_TALK_VIEW_ERROR "+e);}GetTree().Quit(exit);}
}
