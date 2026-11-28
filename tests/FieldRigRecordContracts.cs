// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using Xeno.Field;
namespace Xeno.Tests;
/// <summary>Isolated actual-disc field62 startup and model/sprite rig-record ownership contract.</summary>
public partial class FieldRigRecordContracts : Node
{
 public override async void _Ready()
 {
  await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int result=1;
  try
  {
   var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);
   var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
   string card=OS.GetCmdlineUserArgs().FirstOrDefault(a=>a.StartsWith("--world-card="))?[13..]??throw new Exception("Provide an earned --world-card=PATH.");
   loop.Campaign=TitleLoop.ReadCard(File.ReadAllBytes(card),disc);loop.ChangeField(62);
   for(int i=0;i<600&&(!GodotObject.IsInstanceValid(loop.DiscField)||loop.DiscField!.Host.SceneData==null);i++)
   {await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
   var view=loop.DiscField??throw new Exception("No field62.");var host=view.Host;var vm=view.Interpreter;
   var slots=host.RigSlots.OrderBy(r=>r.Slot).ToArray();
   foreach(var rig in slots)GD.Print($"RIG_RECORD_SOURCE slot={rig.Slot} actor={rig.Actor} resource={rig.Controller.Skeleton.Rig!.Resource} records={rig.Controller.Skeleton.Count}");
   if(slots.Length!=3||slots[1].Controller.Skeleton.Count!=44)throw new Exception("Unexpected actual field62 rig data.");
   var parents=Enumerable.Range(9,6).Select(a=>host.Scene.Actors[a.ToString()].GetParent()).ToArray();
   for(int actor=9;actor<15;actor++)GD.Print($"RIG_RECORD_ACTOR actor={actor} obj={vm.Entities[actor].ObjectFlags:x4} f0={vm.Entities[actor].Flags0:x8} f4={vm.Entities[actor].Flags4:x8} record={host.Actor(actor).RigRecord:x4}");
   for(int actor=9;actor<15;actor++)
    if((vm.Entities[actor].ObjectFlags&0x60)!=0x20 || (host.Actor(actor).RigRecord>>12)!=1 || (host.Actor(actor).RigRecord&0xfff)<44)throw new Exception("Actual source no longer exercises unused hidden model rig records.");
   for(int frame=0;frame<4;frame++){host.RigFrame();await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
   for(int actor=9;actor<15;actor++)if(host.Scene.Actors[actor.ToString()].GetParent()!=parents[actor-9])throw new Exception("Hidden model was reparented before drawing.");
   // Isolated dispatcher contract: a later model drawing resolves a valid record; ffff still detaches it.
   vm.Entities[9].ObjectFlags&=unchecked((ushort)~0x60);host.Actor(9).RigRecord=0x1001;host.ActorChanged(9,ActorChange.RigRecord);host.RigFrame();
   if(host.Scene.Actors["9"].GetParent()?.Name!="Bone0")throw new Exception("Valid model rig record no longer attaches.");
   host.Actor(9).RigRecord=0x1036;host.ActorChanged(9,ActorChange.RigRecord);bool refused=false;
   try{host.RigFrame();}catch(Xeno.Battle.GearProgramException){refused=true;}
   if(!refused)throw new Exception("Invalid model record was silently admitted.");
   vm.Entities[9].ObjectFlags|=0x40;host.RigFrame();
   vm.Entities[9].ObjectFlags&=unchecked((ushort)~0x40);vm.Entities[9].ObjectFlags|=0x20;host.RigFrame();
   vm.Entities[9].ObjectFlags&=unchecked((ushort)~0x20);refused=false;
   try{host.RigFrame();}catch(Xeno.Battle.GearProgramException){refused=true;}
   if(!refused)throw new Exception("Showing a pending invalid model did not retry validation.");
   host.Actor(9).RigRecord=0xffff;host.ActorChanged(9,ActorChange.RigRecord);host.RigFrame();
   if(host.Scene.Actors["9"].GetParent()!=parents[0])throw new Exception("Model rig record did not detach.");
   GD.Print("RIG_RECORD_CONTRACTS actual62_hidden_models=6 valid_model=1 invalid_model_refused=1 detached=1 failed=0");result=0;
  }
  catch(Exception error){GD.PrintErr("RIG_RECORD_ERROR "+error);}
  GetTree().Quit(result);
 }
}
