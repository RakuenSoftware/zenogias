// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Field;
namespace Xeno.Tests.Domain;
internal static class FieldActorAvoidanceContracts
{
 public static void Run()
 {
  byte[] file=new byte[0x84+128+1];BitConverter.GetBytes(2).CopyTo(file,0x80);
  var host=new UnboundFieldHost{ControlledActor=0};var vm=new FieldInterpreter(new FieldScript(file),new FieldVariableBank(new ScriptVariables(),new ScriptVariables()),host);
  vm.Entities[0].Flags0=0x04024230;vm.Entities[0].Flags4=0x04000400;vm.Entities[1].Flags0=0x130;vm.Entities[1].Flags4=0x00410000;
  host.Positions[0]=new(7<<16,-59<<16,-1140<<16);host.Positions[1]=new(-25<<16,-59<<16,-1133<<16);
  for(int a=0;a<2;a++){host.Actor(a).Radius=16;host.Actor(a).Height=96;host.Actor(a).Carrier=0xff;}
  var ways=new Dictionary<string,(double X,double Z)>{{"e",(1,0)},{"n",(0,-1)},{"w",(-1,0)},{"s",(0,1)},{"ne",(1,-1)},{"nw",(-1,-1)},{"sw",(-1,1)},{"se",(1,1)}};
  string? Pick(int target=-1)=>RouteFieldAvoidance.Alternative(host,vm,null,host.Positions[0],ways,"sw",-516,514,target,out _);
  Check(Pick()=="s","actual NPC8 did not select the unblocked south heading");
  // The canonical original-handler port independently proves the selected native circular contact blocks SW.
  host.Actor(0).Velocity=new(-0x87c00,0,0x87c00);vm.ControlledContacts(0);Check(host.Actor(0).Velocity==default,"SW unexpectedly passed the unpushable native circle");
  host.Actor(0).Velocity=new(0,0,12<<16);vm.ControlledContacts(0);Check(host.Actor(0).Velocity.Z==12<<16,"safe south heading was blocked");host.Actor(0).Velocity=default;
  Check(Pick(1)==null,"explicit actor arrival/facing target was avoided");
  host.Positions[1]=new(-25<<16,-400<<16,-1133<<16);Check(Pick()==null,"actor at a different height was avoided");host.Positions[1]=new(-25<<16,-59<<16,-1133<<16);
  foreach(uint flag in new uint[]{1,0x80,0x2000}){vm.Entities[1].Flags0=0x130|flag;Check(Pick()==null,"non-round/disabled/pass-through actor was avoided");}vm.Entities[1].Flags0=0x130;
  vm.Entities[1].Flags4|=0x80;Check(Pick()==null,"model surface was treated as a round obstacle");vm.Entities[1].Flags4&=~0x80u;
  host.PartyActorsSuspended=true;Check(Pick()==null,"suspended party used NPC collision");host.PartyActorsSuspended=false;
  vm.Entities[0].Flags0|=0x800;Check(Pick()==null,"jumping path was redirected");vm.Entities[0].Flags0&=~0x800u;
  host.Actor(1).Height=10;Check(Pick()==null,"standable actor top was avoided");host.Actor(1).Height=96;
  host.Actor(0).Carrier=1;Check(Pick()==null,"carrier path was redirected");host.Actor(0).Carrier=0xff;
  host.Actor(0).Material=0x400000;Check(Pick()==null,"steep-surface native NPC bypass was redirected");host.Actor(0).Material=0;
  vm.Entities[0].Flags0|=0x80;Check(Pick()==null,"controlled pass-through class was redirected");vm.Entities[0].Flags0&=~0x80u;
  host.Positions[1]=new(-250<<16,-59<<16,-1133<<16);Check(Pick()==null,"unobstructed heading changed");
  host.Actor(1).Velocity=new(225<<16,0,0);Check(Pick()=="s","moving actor's native next-position footprint was missed");host.Actor(1).Velocity=default;
  host.Positions[1]=new(-25<<16,-59<<16,-1133<<16);host.Actor(1).Velocity=new(-225<<16,0,0);Check(Pick()==null,"actor moving away still blocked its old position");host.Actor(1).Velocity=default;
  Console.WriteLine("FIELD_ACTOR_AVOIDANCE_CONTRACT_PASS actual_circle_block=1 safe_south=1 target_height_flags_models_airborne_carrier_preserved=1 moving_actor_prediction=1");
 }
 static void Check(bool value,string message){if(!value)throw new Exception(message);}
}
