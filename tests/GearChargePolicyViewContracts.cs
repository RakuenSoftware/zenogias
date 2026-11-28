// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Xeno.Combat;
using Xeno.Disc;
namespace Xeno.Tests;
/// <summary>Explicit low-fuel active-Booster command-state UNIT; normal pad recovery, never campaign/card proof.</summary>
public partial class GearChargePolicyViewContracts:Node
{
 public override async void _Ready()
 {
  await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
  int result=1,tick=0;string output=OS.GetCmdlineUserArgs().Single(x=>x.StartsWith("--output="))[9..],failure="";Directory.CreateDirectory(output);
  var samples=new List<object>();var pads=new List<object>();var loop=GetNode<TitleLoop>("/root/TitleLoop");bool staged=false,off=false,charged=false,physical=false;long lastTurn=-1;int input=0,left=0,rest=0,held=0;
  (int Mask,string Action)[] buttons=[(0x20,"ui_accept"),(0x40,"ui_cancel"),(0x80,"field_jump"),(0x10,"battle_medium"),(0x1000,"ui_up"),(0x2000,"ui_right"),(0x4000,"ui_down"),(0x8000,"ui_left")];
  try
  {
   loop.Paused=true;loop.SetPhysicsProcess(false);var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");assets.ReloadAssets();if(assets.Failure!="")throw new Exception(assets.Failure);
   var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);var world=XenoNewGame.Create(disc);world.Roster.SetActive([0]);var pilot=world.Roster.Get(0);world.AssignGear(pilot,0);pilot.Mounted=true;pilot.Abilities2=0x1a00;
   pilot.Gear.FrameId=4;pilot.Gear.EngineId=8;pilot.Gear.ArmourId=8;DiscMenuCatalogs.For(disc).GearEquipment.Recalculate(pilot);pilot.Gear.Hp=pilot.Gear.MaxHp;pilot.Gear.Fuel=40;
   loop.Campaign=world;loop.StartDiscBattle(new BattleHandoff(175,1,false,null,BattleEntryMode.Encounter));
   GD.Print("EXPLICIT_GEAR_CHARGE_UI_UNIT initial=newKernel soloFei mountedGear0 frame4engine8armor8 lowFuel40 native175.1 noCards noSave noOutcome activeBoosterStagedOnlyAtFirstCommandBeforeMeasurement");
   for(tick=0;tick<10000;tick++)
   {
    if(loop.Failure!="")throw new Exception(loop.Failure);
    var view=loop.DiscBattle;input=0;
    if(GodotObject.IsInstanceValid(view))
    {
     var fight=view!.Encounter;var state=fight.State;var actor=state[0];
     if(!staged && fight.PlayerCanAct)
     {
      // Declared initial command-state assumptions, before measurement only. All following actions are ordinary inputs.
      pilot.Gear.Fuel=40;pilot.Gear.Status80|=0x8000;pilot.Status84|=0x8000;actor.AttackLevel=0;state.GearTurnLevel=0;staged=true;
      await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
      using var picture=GetViewport().GetTexture().GetImage();picture.SavePng(Path.Combine(output,"initial-active-booster.png"));
     }
     if(staged)
     {
      off|=(pilot.Gear.Status80&0x8000)==0;
      charged|=off && pilot.Gear.Fuel>=70;
      physical|=charged && state.Queue.Program==BattleProgram.PlayerAttack && state.Queue.Playback.Phase==Wol.Engine.Combat.SequencePhase.Playing && state.Queue.Playback.AwaitingPlayback && state.Queue.Playback.Current.Kind==BattleActionKind.Attack;
      if(tick%30==0 || state.Cycle.Requested!=lastTurn){lastTurn=state.Cycle.Requested;var row=new{tick,turn=lastTurn,fuel=pilot.Gear.Fuel,maxFuel=pilot.Gear.MaxFuel,active=(pilot.Gear.Status80&0x8000)!=0,level=actor.AttackLevel,menu=state.Controls.Menu,canAct=fight.PlayerCanAct,program=state.Queue.Program.ToString(),off,charged,physical};samples.Add(row);GD.Print("GEAR_CHARGE_UI "+JsonSerializer.Serialize(row));}
      if(physical)
      {
       await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
       using var picture=GetViewport().GetTexture().GetImage();picture.SavePng(Path.Combine(output,"ordinary-attack-after-charge.png"));
       if(!off || !charged)throw new Exception("Normal UI attack did not follow ordinary Booster OFF/Charge");
       GD.Print($"GEAR_CHARGE_UI_PASS tick={tick} off={off} charged={charged} fuel={pilot.Gear.Fuel} physical={physical} no_outcome=true");result=0;break;
      }
      if(left>0){input=held;left--;if(left==0)rest=6;}
      else if(rest>0)rest--;
      else if(fight.PlayerCanAct){input=GearPlayer.Command(fight,booster:true);if(input!=0){held=input;left=5;pads.Add(new{tick,input,menu=state.Controls.Menu});}}
     }
    }
    foreach(var(_,a)in buttons)Input.ActionRelease(a);foreach(var(m,a)in buttons)if((input&m)!=0)Input.ActionPress(a);
    loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
   }
   if(result!=0)throw new Exception("Normal Gear UI recovery bound reached without ordinary attack");
  }
  catch(Exception e){failure=e.ToString();GD.PrintErr("GEAR_CHARGE_UI_FAIL "+e);}
  finally{foreach(var(_,a)in buttons)Input.ActionRelease(a);File.WriteAllText(Path.Combine(output,"receipt.json"),JsonSerializer.Serialize(new{scope="EXPLICIT_UNIT_NOT_CAMPAIGN",result,tick,staged,off,charged,physical,failure,samples,pads,cards=false,noSave=true,noOutcome=true},new JsonSerializerOptions{WriteIndented=true}));}
  GetTree().Quit(result);
 }
}
