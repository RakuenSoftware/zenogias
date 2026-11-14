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
  var slot=vm.Entities[1].Slots[1];slot.Script=2;slot.Priority=3;Check(!Observe()&&receipt.Started,"nativeTalk slot not latched");
  host.Control.PlayerHold=-1;slot.Reset();Check(!Observe(),"FE54 director handoff completed early");host.Control.PlayerHold=0;
  var window=host.DialogueWindows.Windows[0];window.Owner=1;window.Closing=0;Check(!Observe(),"owned window completed early");window.Closing=-1;window.Owner=255;
  Check(!Observe(menu:true),"menu handoff completed early");Check(Observe(),"nativeTalk did not complete after release");
  Check(!Observe(point:1)&&!receipt.Started,"next point inherited receipt");
  slot.Script=3;slot.Priority=4;Check(!Observe(point:1,contact:true)&&receipt.Started,"nativeContact slot not latched");slot.Reset();Check(Observe(point:1,contact:true),"contact teleport did not complete");
  receipt.Reset();slot.Script=3;slot.Priority=4;Check(!Observe()&&!receipt.Started,"ambient contact completed a talk goal");slot.Reset();
  receipt.Reset();slot.Script=2;slot.Priority=7;Check(!Observe()&&!receipt.Started,"ordinary main priority became an interaction");slot.Reset();
  window.Owner=0;window.Closing=0;Check(!Observe()&&!receipt.Started,"different actor's window completed point");window.Owner=1;Check(!Observe()&&receipt.Started,"owned window-only start not latched");window.Closing=-1;Check(Observe(),"window-only receipt did not finish");
  receipt.Reset();Check(!Observe()&&!receipt.Started,"reset inherited state");
  Console.WriteLine("FIELD_INTERACTION_CONTRACT_PASS talk_contact_slots=1 owned_window=1 hold_menu=1 point_reset=1 no_pc_story_flags=1");
 }
 static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
}
