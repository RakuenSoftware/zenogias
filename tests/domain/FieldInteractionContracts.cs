// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Field;
namespace Xeno.Tests.Domain;
internal static class FieldInteractionContracts
{
 public static void Run()
 {
  byte[] bytes=new byte[0x84+128+1];BitConverter.GetBytes(2).CopyTo(bytes,0x80);var host=new UnboundFieldHost();var vm=new FieldInterpreter(new FieldScript(bytes),new FieldVariableBank(new ScriptVariables(),new ScriptVariables()),host);var receipt=new RouteFieldInteraction();
  bool Observe(int point=0,int owner=1,bool menu=false,bool contact=false)=>receipt.Observe(vm,point,owner,menu,contact);
  Check(!Observe()&&!receipt.Started,"idle target completed");
  // Position/confirm attempts cannot complete an explicit inactive target. This is the same arrival
  // policy used by Opening, combined with its real receipt observer rather than a fitted timeout.
  int actorArrivals=0;
  vm.Entities[1].Flags0|=1;
  for(int tick=0;tick<180;tick++)
   Check(RouteFieldInteraction.AwaitUnobservedTalk(true,ref actorArrivals)&&!Observe()&&!receipt.Started,
    "unaccepted explicit Talk timed out into success");
  vm.Entities[1].Flags0&=~1u;
  int numericArrivals=0;
  for(int tick=1;tick<60;tick++)Check(RouteFieldInteraction.AwaitUnobservedTalk(false,ref numericArrivals),"numeric Talk ended early");
  Check(!RouteFieldInteraction.AwaitUnobservedTalk(false,ref numericArrivals)&&numericArrivals==60,"numeric Talk legacy arrival changed");
  var slot=vm.Entities[1].Slots[1];slot.Script=2;slot.Priority=3;Check(!Observe()&&receipt.Started,"nativeTalk slot not latched");
  host.Control.PlayerHold=-1;slot.Reset();Check(!Observe(),"FE54 director handoff completed early");host.Control.PlayerHold=0;
  var window=host.DialogueWindows.Windows[0];window.Owner=1;window.Closing=0;Check(!Observe(),"owned window completed early");window.Closing=-1;window.Owner=255;
  Check(!Observe(menu:true),"menu handoff completed early");Check(Observe(),"nativeTalk did not complete after release");
  receipt.Reset();slot.Script=2;slot.Priority=3;Check(!Observe(),"delegating Talk ended early");slot.Reset();
  window.Owner=0;window.Closing=0;Check(!Observe()&&receipt.Started,"delegated window released admitted interaction");
  window.Closing=-1;Check(Observe(),"delegated window close did not complete interaction");
  Check(!Observe(point:1)&&!receipt.Started,"next point inherited receipt");
  slot.Script=3;slot.Priority=4;Check(!Observe(point:1,contact:true)&&receipt.Started,"nativeContact slot not latched");slot.Reset();Check(Observe(point:1,contact:true),"contact teleport did not complete");
  receipt.Reset();slot.Script=3;slot.Priority=4;Check(!Observe()&&!receipt.Started,"ambient contact completed a talk goal");slot.Reset();
  receipt.Reset();slot.Script=2;slot.Priority=7;Check(!Observe()&&!receipt.Started,"ordinary main priority became an interaction");slot.Reset();
  window.Owner=0;window.Closing=0;Check(!Observe()&&!receipt.Started,"different actor's window completed point");window.Owner=1;Check(!Observe()&&receipt.Started,"owned window-only start not latched");window.Closing=-1;Check(!Observe()&&!receipt.Started,"closed window-only episode admitted or blocked a new Talk");
  slot.Script=2;slot.Priority=3;Check(!Observe(),"fresh Talk completed while running");slot.Reset();Check(Observe(),"fresh Talk after stale window did not finish");
  receipt.Reset();Check(!Observe()&&!receipt.Started,"reset inherited state");
  receipt.Reset();slot.Script=2;slot.Priority=3;receipt.AfterMenu(vm,1,false);
  Check(!Observe(point:2)&&receipt.WaitingForPrevious&&!receipt.Started,"menu tail became the next same-owner talk");slot.Reset();
  window.Owner=1;window.Closing=0;Check(!Observe(point:2)&&receipt.WaitingForPrevious,"old post-menu window became a new interaction");window.Closing=-1;
  Check(!Observe(point:2)&&!receipt.WaitingForPrevious&&!receipt.Started,"old menu completion retired a new point");
  slot.Script=2;slot.Priority=3;Check(!Observe(point:2)&&receipt.Started,"fresh same-owner talk was not armed");slot.Reset();Check(Observe(point:2),"fresh same-owner talk did not finish");
  // Walk-away is explicit: a real Talk2 AND its own window episode are necessary, and native control/menu release wins.
  receipt.Reset();slot.Script=2;slot.Priority=3;
  Check(!receipt.Observe(vm,3,1,false,walkAway:true),"windowless active talk released early");
  window.Owner=0;window.Closing=0;Check(!receipt.Observe(vm,3,1,false,walkAway:true),"foreign window enabled walkaway");
  window.Owner=1;Check(!receipt.Observe(vm,3,1,false,walkAway:true),"open owned window released early");
  window.Closing=-1;host.Control.PlayerHold=-1;Check(!receipt.Observe(vm,3,1,false,walkAway:true),"window close preceded native unlock");
  host.Control.PlayerHold=0;Check(!receipt.Observe(vm,3,1,true,walkAway:true),"walkaway ignored menu handoff");
  Check(!receipt.Observe(vm,3,1,false),"default slot-ended contract weakened");
  Check(receipt.Observe(vm,3,1,false,walkAway:true),"owned dialogue/control release did not permit walkaway");
  receipt.AfterMenu(vm,1,false);Check(!receipt.Observe(vm,4,1,false,walkAway:true)&&receipt.WaitingForPrevious,"old gate slot became fresh interaction");
  slot.Reset();Check(!receipt.Observe(vm,4,1,false,walkAway:true)&&!receipt.Started,"old gate end completed new talk");
  window.Owner=1;window.Closing=0;receipt.Reset();Check(!receipt.Observe(vm,5,1,false,walkAway:true),"window without Talk slot completed");window.Closing=-1;
  Check(!receipt.Observe(vm,5,1,false,walkAway:true),"window-only walkaway bypassed Talk requirement");
  receipt.Reset();window.Owner=1;window.Closing=0;receipt.Observe(vm,6,1,false,walkAway:true);window.Closing=-1;
  slot.Script=2;slot.Priority=3;Check(!receipt.Observe(vm,6,1,false,walkAway:true),"preexisting window episode enabled fresh windowless Talk");slot.Reset();
  receipt.Reset();slot.Script=3;slot.Priority=4;window.Owner=1;window.Closing=0;receipt.Observe(vm,6,1,false,contact:true,walkAway:true);window.Closing=-1;
  Check(!receipt.Observe(vm,6,1,false,contact:true,walkAway:true),"walkaway weakened contact lifetime");slot.Reset();
  // A close episode drains by native frames, including a last choice with no future queued answers.
  // Multiple outer polls cannot spend that pause; changing field owners cannot inherit it.
  var drain=new RouteDialogueReadPause();var windows=new FieldDialogueWindows();
  Check(!drain.ObserveClosed(windows,10),"initial windowless scene was paused");
  windows.Windows[0].Owner=1;windows.Windows[0].Closing=0;windows.Windows[0].Choice=0;
  Check(!drain.ObserveClosed(windows,11),"open choice was drained");
  windows.Windows[0].Closing=-1;
  Check(drain.ObserveClosed(windows,12)&&drain.ObserveClosed(windows,12)&&drain.ObserveClosed(windows,13),"close pause used outer polls instead of native frames");
  Check(!drain.ObserveClosed(windows,14),"close pause blocked a later windowless wait");
  windows.Windows[0].Closing=0;drain.ObserveClosed(windows,15);windows.Windows[0].Closing=-1;drain.ObserveClosed(windows,16);
  Check(!drain.ObserveClosed(new FieldDialogueWindows(),0),"new field inherited close pause");
  // A free-control label does not steal scheduled movement. Native control, choice and explicit
  // interaction ownership are independent blockers even when the label itself does not lock control.
  var labelWindows=new FieldDialogueWindows();var label=labelWindows.Windows[0];label.Closing=0;label.Choice=-1;
  Check(RouteDialogueReadPause.MovementOwnsInput(labelWindows,true,true,false,true),"noncontrolling label stopped scheduled movement");
  Check(!RouteDialogueReadPause.MovementOwnsInput(labelWindows,false,true,false,true),"ambient dialogue acquired movement ownership");
  Check(!RouteDialogueReadPause.MovementOwnsInput(labelWindows,true,false,false,true),"native hold lost dialogue ownership");
  Check(!RouteDialogueReadPause.MovementOwnsInput(labelWindows,true,true,true,true),"explicit interaction lost dialogue ownership");
  Check(!RouteDialogueReadPause.MovementOwnsInput(labelWindows,true,true,false,false),"script-owned story was treated as player-controlled movement");
  label.Choice=0;Check(!RouteDialogueReadPause.MovementOwnsInput(labelWindows,true,true,false,true),"choice lost dialogue ownership");
  label.Choice=-1;label.Closing=-1;
  Check(RouteDialogueReadPause.MovementOwnsInput(labelWindows,true,true,false,true),"timed movement stopped at popup close");
  // Original instruction handlers: a locked scene may wait for Circle without a window. The route must keep its
  // ordinary ambient scene confirm while withholding fresh Talk attempts until the native slot has ended.
  byte[] waitFile=new byte[0x84+128+12];BitConverter.GetBytes(2).CopyTo(waitFile,0x80);
  new byte[]{0,0xfe,0x54,0x31,0x20,0,3,0,0xfe,0x53,0}.CopyTo(waitFile,0x84+128);
  var waitHost=new UnboundFieldHost();waitHost.Control.Running=-1;waitHost.Control.Ready=-1;var waitVm=new FieldInterpreter(new FieldScript(waitFile),new FieldVariableBank(new ScriptVariables(),new ScriptVariables()),waitHost);
  waitVm.Select(1);waitVm.Entity.CurrentSlot=0;waitVm.Entity.Current.Script=2;waitVm.Entity.Current.Priority=3;waitVm.Entity.Pc=1;waitVm.SlotEnded=true;
  var waitReceipt=new RouteFieldInteraction();waitVm.Run(8);Check(waitHost.PlayerControlHeld&&!waitReceipt.Observe(waitVm,0,1,false)&&waitReceipt.Started,"native FE54/31 wait was not retained");
  waitHost.Buttons=0x20;waitVm.Run(8);Check(!waitHost.PlayerControlHeld&&waitReceipt.Observe(waitVm,0,1,false),"ordinary Circle did not finish native31/FE53/00 interaction");
  Console.WriteLine("FIELD_INTERACTION_CONTRACT_PASS talk_contact_slots=1 owned_window=1 hold_menu=1 point_reset=1 no_pc_story_flags=1");
 }
 static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
}
