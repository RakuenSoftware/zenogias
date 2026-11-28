// SPDX-License-Identifier: AGPL-3.0-only
using Godot;using System;using System.IO;using System.Linq;using System.Collections.Generic;
namespace Xeno.Tests;
/// <summary>Isolated actual-disc NPC/corner fixture: constructs the observed body pose, never writes a campaign save.</summary>
public partial class FieldActorAvoidanceViewContracts:Node
{
 public override async void _Ready(){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int code=1;try{
 var args=OS.GetCmdlineUserArgs();bool baseline=args.Contains("--baseline");var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);
 var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);loop.Campaign=TitleLoop.ReadCard(File.ReadAllBytes(args.First(a=>a.StartsWith("--world-card="))[13..]),disc);loop.ChangeField(65,2);
 for(int i=0;i<1200&&(!GodotObject.IsInstanceValid(loop.DiscField)||loop.DiscField!.Host.SceneData==null);i++){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
 var v=loop.DiscField??throw new Exception("No field65");var host=v.Host;int actor=v.State.ControlledEntity;host.PlaceActor(actor,7,-1140);var ways=new Dictionary<string,(double X,double Z)>();string? held=null;int detours=0;double min=double.MaxValue;
 host.TryActorPosition(8,out var npc);GD.Print($"ACTOR_AVOID_SOURCE baseline={baseline} npc8={npc.X>>16},{npc.Y>>16},{npc.Z>>16} f0={v.Interpreter.Entities[8].Flags0:x} r={host.Actor(8).Radius} controlled={actor}");
 for(int tick=0;tick<120;tick++){
 host.TryActorPosition(actor,out var me);var aim=ValidateDiscOpening.NavigateAim(host.Walkmesh,host,v.Interpreter,me,-1072,363,-1,out _);double ax=(aim?.X??-1072)-me.X/65536.0,az=(aim?.Z??363)-me.Z/65536.0;
 if(tick==0)GD.Print($"ACTOR_AVOID_AIM at={me.X>>16},{me.Z>>16} aim={aim}");
 ValidateDiscOpening.CameraWays(v,ways);string want=ways.OrderByDescending(p=>(p.Value.X*ax+p.Value.Z*az)/Math.Sqrt(p.Value.X*p.Value.X+p.Value.Z*p.Value.Z)).First().Key;
 if(!baseline){string? alt=RouteFieldAvoidance.Alternative(host,v.Interpreter,host.Walkmesh,me,ways,want,ax,az,-1,out int obstacle);if(alt!=null){want=alt;detours++;if(detours<=4)GD.Print($"ACTOR_AVOID_DETOUR tick={tick} obstacle={obstacle} action={alt}");}}
 want+="+ui_cancel";if(want!=held){if(held!=null)RouteBattlePlayer.PressInput(held,false);RouteBattlePlayer.PressInput(want,true);held=want;}
 loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);
 host.TryActorPosition(actor,out var now);double d=Math.Sqrt(Math.Pow(now.X/65536.0-npc.X/65536.0,2)+Math.Pow(now.Z/65536.0-npc.Z/65536.0,2));min=Math.Min(min,d);
 }
 if(held!=null)RouteBattlePlayer.PressInput(held,false);host.TryActorPosition(actor,out var end);double moved=Math.Sqrt(Math.Pow(end.X/65536.0-7,2)+Math.Pow(end.Z/65536.0+1140,2));
 if(baseline?moved>1:moved<100||detours==0||min<31)throw new Exception($"Unexpected result moved={moved} detours={detours} min={min}");
 GD.Print($"ACTOR_AVOID_VIEW_PASS baseline={baseline} moved={moved:F1} end={end.X>>16},{end.Y>>16},{end.Z>>16} detours={detours} min_npc_distance={min:F2}");code=0;
 }catch(Exception e){GD.PrintErr("ACTOR_AVOID_VIEW_ERROR "+e);}GetTree().Quit(code);}
}
