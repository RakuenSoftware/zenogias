// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Reflection;
using Xeno.Battle;
using Xeno.Combat;
namespace Xeno.Tests.Domain;
internal static class PlaybackRecordOwnerContracts
{
 public static void Run()
 {
  var world=new XenoWorld();world.Roster.AddInactive(new CharacterState(0){Available=true});world.Roster.SetActive([0]);var s=world.BeginBattle();s[3].SetEnemy(new CharacterState(1));s[0].CurrentTarget=3;
  DamagePackets impact=default;for(int i=0;i<11;i++)impact[i].Type=-1;impact[3]=new DamagePacket{Type=0,Amount=101,Total=101,TotalKind=0};
  s.Queue.Actor=s[0];var turnOwner=s.Queue.Actor;var r=s.Records;BattleAction[] enemy=[new(BattleActionKind.Attack){Impact=impact},new(BattleActionKind.Animation),new(BattleActionKind.DefaultAnimation),new(BattleActionKind.Return)];
  r.Build(s,s[3],BattleProgram.Turn,TurnKind.Command,enemy);
  for(int i=0;i<3;i++){if(!r.TryPlaybackRecord(i,out int row)||row!=i)throw new Exception("Enemy consumed row mapping");var packets=r.ResultPackets(row,"owner contract");if(packets[3].Type!=(i==0?0:-1))throw new Exception("Animation/FC did not replace prior Attack with canonical cleared row");}
  if(r.TryPlaybackRecord(3,out _))throw new Exception("FE incorrectly consumed a row");
  BattleAction[] ether=[new(BattleActionKind.CastPrepare),new(BattleActionKind.Attack){TargetMask=8,Impact=impact},new(BattleActionKind.Return)];r.SetIndex(0);r.Build(s,s[0],BattleProgram.PlayerTechnique,TurnKind.Command,ether);
  if(r.TryPlaybackRecord(0,out _)||!r.TryPlaybackRecord(1,out int real)||real!=0||r.TryPlaybackRecord(2,out _)||r.ResultPackets(real,"ether owner")[3].Amount!=101)throw new Exception("Synthetic prepare/FE displaced ability result");
  BattleAction[] press=[new(BattleActionKind.Approach),new(BattleActionKind.Attack){TargetMask=8,Impact=impact},new(BattleActionKind.Animation){Owner=4},new(BattleActionKind.Return)];r.BeginCommandPhase();r.SetIndex(0);r.Build(s,s[0],BattleProgram.PlayerAttack,TurnKind.Command,press);
  for(int i=0;i<3;i++)if(!r.TryPlaybackRecord(i,out int row)||row!=i)throw new Exception("FD/attack/reaction row mapping");
  if(r.ActorOf(1,"main actor")!=0||r.ActorOf(2,"reaction actor")!=3||!ReferenceEquals(s.Queue.Actor,turnOwner))throw new Exception("Canonical reaction actor mapping changed turnowner");
  if(r.ResultPackets(2,"reaction owner")[3].Type!=-1)throw new Exception("Reaction Animation retained attack damage");
  r.Build(s,s[0],BattleProgram.PlayerApproach,TurnKind.Command,[new(BattleActionKind.Approach)]);if(r.TryPlaybackRecord(0,out _))throw new Exception("Approach command fragment fabricated FD");
  BattleAction[] named=[new(BattleActionKind.PrepareAbility){Name=1,Label=0}];r.Forget("test strict unknown initial records");r.SetIndex(0);r.Build(s,s[3],BattleProgram.Turn,TurnKind.Command,named);
  if(!r.TryPlaybackRecord(0,out int namedRow)||namedRow!=3)throw new Exception("Named F4 prefix rows were not counted");
  bool unknown=false;try{r.ResultPackets(namedRow,"named F4 unknown");}catch(InvalidOperationException){unknown=true;}if(!unknown)throw new Exception("Unwritten named record results fabricated");
  var actorMethod=typeof(BattlePlayback).GetMethod("DrawingActor",BindingFlags.Static|BindingFlags.NonPublic)!;
  if(!ReferenceEquals(actorMethod.Invoke(null,[s,new BattleAction(BattleActionKind.Animation){Owner=4}]),s[3])||!ReferenceEquals(s.Queue.Actor,turnOwner))throw new Exception("Reaction drawing replaced canonical turn owner");
  bool rejected=false;try{actorMethod.Invoke(null,[s,new BattleAction(BattleActionKind.Animation){Owner=12}]);}catch(TargetInvocationException e) when(e.InnerException is BattleEffectException){rejected=true;}
  if(!rejected||!ReferenceEquals(s.Queue.Actor,turnOwner))throw new Exception("Invalid reaction actor accepted or mutated queue");
  world.EndBattle();Console.WriteLine("XENO_PLAYBACK_RECORD_OWNER_PASS attack_animation_fc=1 fe_preserved=1 synthetic_prepare=1 fd_and_reaction=1 named_f4_knownness=1");
 }
}
