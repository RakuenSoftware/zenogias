// SPDX-License-Identifier: AGPL-3.0-only
using Godot;using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Threading.Tasks;
namespace Xeno.Tests;
// Isolated source-context fixture: progress65, registration82c/82d/841, clear82e/868 and a nearby gate pose
// are explicitly constructed, never saved/promoted. Native registration makes the player controlled and retires its announcer.
// The complete original gate Talk2, owned dialogue and native mover execute unchanged after setup.
public partial class FieldWalkAwayViewContracts:Node
{
 TitleLoop loop=null!;DiscFieldView v=null!;string? held;
 async Task Tick(string? input=null){if(held!=input){if(held!=null)RouteBattlePlayer.PressInput(held,false);if(input!=null)RouteBattlePlayer.PressInput(input,true);held=input;}loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
 bool Running()=>v.Interpreter.Entities[21].Slots.Any(s=>!s.IsFree&&s.Script==2&&s.Priority==3);
 public override async void _Ready(){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int exit=1;try{
 loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);string card=OS.GetCmdlineUserArgs().First(x=>x.StartsWith("--world-card="))[13..];byte[] original=File.ReadAllBytes(card);loop.Campaign=TitleLoop.ReadCard(original,disc);loop.Campaign.Variables.Write(0,65);loop.Campaign.Variables.Write(0x86,loop.Campaign.Variables.Read(0x86,false)&~0x100);loop.Campaign.Variables.Write(0x82,(loop.Campaign.Variables.Read(0x82,false)|0x3000)&~0x4000);loop.Campaign.Variables.Write(0x84,loop.Campaign.Variables.Read(0x84,false)|2);loop.ChangeField(131,0);
 for(int i=0;i<1200&&(!GodotObject.IsInstanceValid(loop.DiscField)||loop.DiscField!.Host.SceneData==null);i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
 v=loop.DiscField??throw new Exception("No131");for(int i=0;i<120;i++)await Tick();
 for(int i=0;i<1000&&(v.Host.WindowsOpen||v.Host.PlayerControlHeld);i++){var foreground=v.Host.DialogueWindows.Windows.FirstOrDefault(w=>w.Closing==0);if(i%120==0)GD.Print($"WALKAWAY_SETUP tick={i} owner={foreground?.Owner} stopped={foreground?.Text.Stopped} progress={v.Interpreter.Get(0)} flags86={v.Interpreter.Get(0x86):x} hold={v.Host.PlayerControlHeld}");await Tick(foreground!=null&&foreground.Text.Stopped!=0&&i%16<2?"ui_accept":null);if(!GodotObject.IsInstanceValid(v))throw new Exception("Constructed setup unexpectedly departed");}
 if(v.Host.WindowsOpen||v.Host.PlayerControlHeld)throw new Exception("Unrelated constructed scene did not settle");int player=v.State.ControlledEntity;if(player!=3)throw new Exception("Expected source Fei actor3");v.Host.PlaceActor(player,448,-490);
 var ways=new Dictionary<string,(double X,double Z)>();ValidateDiscOpening.CameraWays(v,ways);string north=ways.OrderBy(p=>p.Value.Z).First().Key;for(int i=0;i<8;i++)await Tick(north);await Tick();
 var receipt=new RouteFieldInteraction();bool complete=false;int starts=0;bool previous=false;
 for(int tick=0;tick<700;tick++){
 bool running=Running();if(running&&!previous)starts++;previous=running;
 if(tick%120==0){v.Host.TryActorPosition(player,out var p);v.Host.TryActorPosition(21,out var n);GD.Print($"WALKAWAY_TRACE tick={tick} starts={starts} player={p.X>>16},{p.Y>>16},{p.Z>>16} npc={n.X>>16},{n.Y>>16},{n.Z>>16} control={v.Host.PlayerControlHeld} window={v.Host.WindowsOpen} running={running} started={receipt.Started} north={north}");}
 if(receipt.Observe(v.Interpreter,0,21,loop.DiscMenuOpen||loop.MainMenu.IsOpen,walkAway:true)){complete=true;GD.Print($"WALKAWAY_RELEASE tick={tick} slot_running={running} hold={v.Host.PlayerControlHeld} windows={v.Host.WindowsOpen}");break;}
 var w=v.Host.DialogueWindows.Windows.FirstOrDefault(w=>w.Owner==21&&w.Closing==0);string? want=null;
 if(w!=null){if(w.Text.Stopped!=0&&tick%16<2)want="ui_accept";}else if(!receipt.Started&&tick%16<2)want="ui_accept";
 await Tick(want);
 }
 if(!complete||!Running()||starts!=1||v.Host.PlayerControlHeld||v.Host.WindowsOpen)throw new Exception($"Gate did not release once: complete={complete} running={Running()} starts={starts} held={v.Host.PlayerControlHeld} windows={v.Host.WindowsOpen}");
 // Default receipt remains incomplete while the player stands nearby. No script PCs or story flags determine completion.
 var strong=new RouteFieldInteraction();for(int i=0;i<60;i++){if(strong.Observe(v.Interpreter,0,21,false))throw new Exception("Default Talk completed before native slot end");await Tick();}
 for(int tick=0;tick<500&&Running();tick++)await Tick(north);
 await Tick();if(Running())throw new Exception("Ordinary walk did not finish original distance wait");v.Host.TryActorPosition(player,out var at);v.Host.TryActorPosition(21,out var npc);double distance=Math.Sqrt(Math.Pow((at.X-npc.X)/65536.0,2)+Math.Pow((at.Z-npc.Z)/65536.0,2));
 if(!strong.Observe(v.Interpreter,0,21,false)||distance<200||!original.SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Native end/distance/source immutability failed");
 GD.Print($"FIELD_WALKAWAY_VIEW_PASS original_gate=131 actor=21 starts={starts} released_before_slot_end=1 ordinary_walk=1 distance={distance:F2} default_slot_end=1 at={at.X>>16},{at.Y>>16},{at.Z>>16} analysis_only=1 card_unchanged=1");exit=0;
 }catch(Exception e){GD.PrintErr("FIELD_WALKAWAY_VIEW_ERROR "+e);}if(held!=null)RouteBattlePlayer.PressInput(held,false);GetTree().Quit(exit);}
}
