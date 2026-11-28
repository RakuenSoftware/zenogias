// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xeno.Combat;
using Xeno.Battle;
namespace Xeno.Tests;
/// <summary>Isolated original battle with ordinary player buttons and immutable earned resources. No checkpoint/win claim.</summary>
public partial class ItemPlaybackViewContracts : Node
{
 public override async void _Ready()
 {
  await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int code=1;
  try
  {
   string[] args=OS.GetCmdlineUserArgs();string card=args.Single(a=>a.StartsWith("--world-card="))[13..];byte[] before=File.ReadAllBytes(card);
   int renderEvery=args.FirstOrDefault(a=>a.StartsWith("--render-every=")) is { } cadence?int.Parse(cadence[15..]):8;
   if(renderEvery<1)throw new Exception("Invalid render cadence");
   var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Campaign=TitleLoop.ReadCard(before,DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
   loop.StartDiscBattle(new BattleHandoff(158,5,false,null,BattleEntryMode.Scripted));
   for(int f=0;f<2400&&(loop.DiscBattle==null||loop.Paused)&&loop.Failure=="";f++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
   var view=loop.DiscBattle??throw new Exception(loop.Failure);var p=view.Playback;var state=view.Encounter.State;
   bool outsideRejected=false;int initialHits=p.Hits;
   try{p.HitCue(p.Sprites[0]!);}catch(BattleEffectException e){outsideRejected=e.Message.Contains("outside an action");}
   if(!outsideRejected||p.Hits!=initialHits)throw new Exception("Unowned result cue was accepted");
   GD.Print("ITEM_OUTSIDE_ACTION_REJECTED unchanged=1");
   var player=new RouteBattlePlayer(s=>GD.Print("ITEM_PLAYER "+s));
   int Buttons(string? a)=>a switch {null=>0,"ui_accept"=>0x20,"ui_cancel"=>0x40,"field_jump"=>0x80,"battle_medium"=>0x10,"ui_up"=>0x1000,"ui_right"=>0x2000,"ui_down"=>0x4000,"ui_left"=>0x8000,_=>throw new Exception(a)};
   bool item=false, selected=false,itemDone=false;string last="";
   bool returnCase=args.Contains("--return-case");long returnReceipt=-1;
   var closed=typeof(BattlePlayback).GetField("_sequenceClosed",BindingFlags.Instance|BindingFlags.NonPublic)!;
   var closedStates=new System.Collections.Generic.HashSet<(int Cursor,int Wait)>();
   long receipt=-1,hpAfterCalculation=-1;int itemId=-1,hitsBefore=-1;
   var inventory=loop.Campaign!.Inventory.Categories[0].Where(e=>e.Item>0).ToDictionary(e=>e.Item,e=>e.Quantity);
   void Policy(string name,object value)=>typeof(RouteBattlePlayer).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(player,value);
   for(int f=0;f<12000;f++)
   {
    // Choose an item on the first legal player turn even when the earned HP does not need it.
    // This changes only this test player's intent; the native menu and item commands receive ordinary buttons.
    if(!selected&&view.Encounter.PlayerCanAct)
    {
     _=player.Step(view.Encounter);
     var intent=typeof(RouteBattlePlayer).GetNestedType("Intent",BindingFlags.NonPublic)!;
     Policy("_intent",Enum.Parse(intent,"HealItem"));Policy("_wantIndex",1);Policy("_wantTarget",0);Policy("_hold",0);Policy("_rest",0);selected=true;
    }
    int buttons=Buttons(player.Step(view.Encounter));
    if(!item&&state.Queue.Program==BattleProgram.PlayerItem&&state.Queue.Playback.AwaitingPlayback)
    {
     item=true;receipt=state.Queue.Playback.Requested;itemId=state.Queue.Playback.Current.Argument;hitsBefore=p.Hits;hpAfterCalculation=state[0].Hp;
     GD.Print($"ITEM_ACTION item={itemId} effect={state.Queue.Playback.Current.Animation} amount={state.Queue.Playback.Current.Impact[0].Amount} type={state.Queue.Playback.Current.Impact[0].Type} receipt={receipt}");
    }
    if(item)
    {
     if(!itemDone&&(bool)closed.GetValue(p)!&&p.Vm.CountedTasks>0)
     {
      var actor=p.Sprites[0]!;if(actor.Animation!=1)throw new Exception("Closed item did not retain its stance");
      closedStates.Add((actor.Cursor,actor.Wait));
     }
     string now=$"{state.Queue.Playback.AwaitingPlayback}/{state.Queue.Playback.Index}/{state.Queue.Playback.Count} {p.Describe()}";
     if(now!=last){GD.Print($"ITEM_FRAME f={f} hp={state[0].Hp} hits={p.Hits} queue={now}");last=now;}
    }
    view.Tick(buttons);
    if(f%renderEvery==0)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
    if(item&&!itemDone&&state.Queue.Playback.Completed>=receipt)
    {
     if(p.Hits!=hitsBefore+1||p.Vm.CountedTasks!=0||p.Vm.CountTasks||closedStates.Count<3)throw new Exception("Item did not own exactly one complete native hit cue and task window");
     if(state[0].Hp!=hpAfterCalculation||loop.Campaign.Inventory.Quantity(itemId)!=inventory[itemId]-1)throw new Exception("Healing or item consumption changed during presentation");
     // Continue the actual effects interpreter after retirement: no late result cue may escape the action receipt.
     for(int tail=0;tail<32;tail++){p.Frame();if(tail%8==0)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);}
     if(p.Hits!=hitsBefore+1||!before.AsSpan().SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Late cue or changed immutable card");
     GD.Print($"ITEM_PLAYBACK_PASS frames={f} item={itemId} consumed=1 cues=1 no_double_heal=1 task_window_closed=1 closed_stance_progressed=1 tail=32 card_unchanged=1");
     itemDone=true;
    }
    if(itemDone&&returnCase&&state.Queue.Actor is { Slot:<3 }&&state.Queue.Program==BattleProgram.PlayerAttack&&state.Queue.Playback.AwaitingPlayback&&state.Queue.Playback.Current.Kind==BattleActionKind.Return)returnReceipt=state.Queue.Playback.Requested;
    if(itemDone&&(!returnCase||returnReceipt>=0&&state.Queue.Playback.Completed>=returnReceipt))
    {
     if(p.Vm.CountedTasks!=0||p.Vm.CountTasks||!before.AsSpan().SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Return count window or card changed");
     if(returnCase)GD.Print("ITEM_RETURN_PASS ordinary_attack_return_completed=1 task_window_closed=1");
     view.GetParent().RemoveChild(view);view.QueueFree();for(int fence=0;fence<8;fence++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
     if(GodotObject.IsInstanceValid(view))throw new Exception("Battle did not free");code=0;break;
    }
   }
   if(!item)throw new Exception("No ordinary item action observed");
  }
  catch(Exception e){GD.PrintErr("ITEM_PLAYBACK_ERROR "+e);}
  GetTree().Quit(code);
 }
}
