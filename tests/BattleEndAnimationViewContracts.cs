// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using Xeno.Battle;
using Xeno.Combat;
namespace Xeno.Tests;
/// <summary>Isolated rendered result-screen party animation from an earned card; the terminal phase is a fixture, not a played victory.</summary>
public partial class BattleEndAnimationViewContracts : Node
{
 public override async void _Ready()
 {
  await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int code=1;
  try
  {
   var args=OS.GetCmdlineUserArgs();bool skip=args.Contains("--skip-end");
   string card=args.FirstOrDefault(a=>a.StartsWith("--world-card="))?[13..]??throw new Exception("Provide --world-card=PATH.");
   var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);
   var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);loop.Campaign=TitleLoop.ReadCard(File.ReadAllBytes(card),disc);
   string battle=args.FirstOrDefault(a=>a.StartsWith("--battle="))?[9..]??"57.0";
   loop.StartDiscBattle(new BattleHandoff(int.Parse(battle.Split('.')[0]),int.Parse(battle.Split('.')[1]),false,null,BattleEntryMode.Scripted));
   for(int frame=0;frame<120&&!GodotObject.IsInstanceValid(loop.DiscBattle)&&loop.Failure=="";frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
   var view=loop.DiscBattle??throw new Exception("No battle view: "+loop.Failure);
   for(int frame=0;frame<600&&loop.Paused&&loop.Failure=="";frame++)await ToSignal(GetTree(),SceneTree.SignalName.PhysicsFrame);
   if(loop.Paused||loop.Failure!="")throw new Exception("Battle entry did not finish: "+loop.Failure);
   var state=view.Encounter.State;
   state.Script=new();
   if(skip)
   {
    var bytes=new byte[0x55];BitConverter.TryWriteBytes(bytes.AsSpan(0x40),1);bytes[0x54]=0x21;
    new BattleEventInterpreter(new BattleEventProgram(bytes),state.Script,null!).Step(0);
   }
   state.Phase=BattlePhase.Victory;state.Cycle.Stage=TurnStage.Finished;state.Rewards.ResultCode=1;
   bool mounted=state[0].Mounted;var body=view.Playback.Bodies[0]??throw new Exception("Missing party drawing.");
   int before=body.Animation;int gearBefore=view.Playback.Gears?.Controllers[0]?.Animation??-1;
   for(int tick=0;tick<120;tick++){view.Tick(0);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
   int pose=body.Animation;int gearAfter=view.Playback.Gears?.Controllers[0]?.Animation??-1;
   if(mounted && (view.Playback.Sprites[0]!=null || gearAfter!=gearBefore))throw new Exception("Closing mapped a sprite pose onto a Gear program.");
   if(pose!=((skip||mounted)?before:0x18)||view.ResultStage<0||view.Encounter.Exit!=BattleExit.Victory)throw new Exception($"Closing presentation pose={pose:x}, stage={view.ResultStage}, exit={view.Encounter.Exit}.");
   string capture=args.FirstOrDefault(a=>a.StartsWith("--capture="))?[10..]??"";if(capture!="")GetViewport().GetTexture().GetImage().SavePng(capture);
   GD.Print($"BATTLE_END_VIEW_CONTRACT_PASS op21={skip} mounted={mounted} pose={pose:x} gear_animation={gearBefore}/{gearAfter} stage={view.ResultStage} exit={view.Encounter.Exit} playback_frames={view.Playback.Frames}");code=0;
  }
  catch(Exception error){GD.PrintErr("BATTLE_END_VIEW_ERROR "+error);}
  GetTree().Quit(code);
 }
}
