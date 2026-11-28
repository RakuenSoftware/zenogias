// SPDX-License-Identifier: AGPL-3.0-only
using System;using System.Linq;using Xeno.Field;using Xeno.Disc;
namespace Xeno.Tests.Domain;
internal static class FieldBoxTalkContracts
{
 public static void Run(){
 byte[] file=new byte[0x84+128+1];BitConverter.GetBytes(2).CopyTo(file,0x80);var host=new UnboundFieldHost{ControlledActor=0,PressedButtons=0x20,Atan2=static(_,_)=>0};var vm=new FieldInterpreter(new FieldScript(file),new FieldVariableBank(new ScriptVariables(),new ScriptVariables()),host);
 host.Actor(0).Height=96;host.Actor(0).Carrier=255;host.Actor(0).Direction106=0x400;host.Actor(1).Height=180;host.Actor(1).Width=240;host.Actor(1).Depth=140;host.Actor(1).ForwardX=900;host.Positions[1]=new(537<<16,145<<16,-353<<16);vm.Entities[1].Flags0=0x2000;vm.Entities[1].Flags4=0;
 int checks=0;void Check(int x,int y,int z,bool expected){host.Positions[0]=new(x<<16,y<<16,z<<16);foreach(var slot in vm.Entities[1].Slots)slot.Reset();bool arrival=RouteFieldTalk.BoxReached(host,1,host.Positions[0]);vm.TalkContact(0);bool native=vm.Entities[1].Slots.Any(s=>s.Script==2&&s.Priority==3);if(arrival!=expected||native!=expected)throw new Exception($"BoxTalk {x},{y},{z}: driver={arrival} native={native} expected={expected}");checks++;}
 // Actual75 counter; the old centre-radius56 rejects every safe southern approach. Forward offset is irrelevant to box bounds.
 Check(537,145,-200,true);foreach(int x in new[]{529,545})foreach(int z in new[]{-213,-197})Check(x,145,z,true);
 Check(281,145,-353,true);Check(793,145,-353,true);Check(280,145,-353,false);Check(794,145,-353,false);Check(537,145,-196,false);Check(537,145,-510,false);
 Check(537,242,-205,false);Check(537,-36,-205,false);Check(537,241,-205,true);Check(537,-35,-205,true);
 // Packed native geometry has a one-unit skew when the signed low coordinate crosses zero.
 host.Positions[1]=default;host.Actor(1).Width=1;host.Actor(1).Depth=1;host.Actor(1).Height=20;
 Check(17,0,0,false);Check(17,0,-1,true);Check(-17,0,-1,false);Check(-17,0,0,true);
 // A door outside the floor still has a reachable Talk interior; a different height must not become a goal.
 WalkmeshLayer Floor(short y)=>new(){Vertices=[0,y,0,0,y,100,100,y,100,100,y,0],Triangles=[new(0,1,2,-1,-1,1,0,0,0),new(0,2,3,0,-1,-1,0,0,0)]};
 host.Positions[1]=new(110<<16,0,50<<16);host.Actor(1).Width=10;host.Actor(1).Depth=10;host.Actor(1).Height=20;
 var floors=new[]{Floor(-104),Floor(0),Floor(0)};var goals=RouteFieldTalk.Candidates(floors,host,1);
 if(goals.Count==0||goals.Keys.Any(n=>n>>16!=1)||goals.Values.Any(g=>g.X>=110||!RouteFieldTalk.BoxReached(host,1,new(g.X<<16,0,g.Z<<16))))throw new Exception("Box approach missed floor interior or admitted wrong height/camera layer");
 host.Positions[1]=new(500<<16,0,50<<16);if(RouteFieldTalk.Candidates(floors,host,1).Count!=0)throw new Exception("Box without grounded interior received approach");
 Console.WriteLine($"FIELD_BOX_TALK checks={checks} original_talkcontact=matched failed=0");
 }
}
