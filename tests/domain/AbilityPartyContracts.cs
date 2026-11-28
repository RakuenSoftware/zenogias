// SPDX-License-Identifier: AGPL-3.0-only
using System;using System.Linq;using System.Collections.Generic;
using System.Reflection;using Xeno;using Xeno.Disc;using Xeno.Battle;using Xeno.Combat;using Wol.Engine.Combat;
namespace Xeno.Tests.Domain;
/// <summary>Isolated original resource/party lifecycle contracts, not a played campaign or future-save fixture.</summary>
internal static class AbilityPartyContracts
{
 public static void Run(string image)
 {
using var disc=XenoDisc.OpenImage(image);
foreach(int resource in new[]{13,36,41,138,6}){
 var world=XenoNewGame.Create(disc);world.Roster.Get(3).Available=true;world.JoinParty(3);world.Roster.Get(0).Mounted=true;world.Roster.Get(3).Mounted=true;
 var row=BattleArenaSource.Formation(FieldArchive.Load(disc,55).Encounters,1);var source=BattleSource.Load(disc,row);var encounter=BattleEncounter.FromDisc(world,disc,55,1);var p=new BattlePlayback(encounter,disc,source.Formation.EnemySet,source.ArenaConfiguration,world.NextRandom,BattleEntryMode.Scripted);var g=p.Gears!;
 var human=p.Sprites[1];var enemy=g.Controllers[3];var before=new[]{0,2}.Select(s=>g.Controllers[s]).ToArray();var records=new[]{0,2}.Select(s=>encounter.State[s].Character).ToArray();var stats=records.Select(c=>(c.Hp,c.Ep,c.Gear.Hp,c.Gear.Fuel)).ToArray();p.Vm.Actor=p.Bodies[3];int ready=0,pictures=0;p.LoadAbilityPictures=_=>pictures++;
 typeof(BattlePlayback).GetMethod("LoadAbility",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(p,new object[]{resource,(Action)(()=>ready++)});
 int frame=0;for(;ready==0&&frame<500;frame++)p.Frame();if(ready!=1||pictures!=1)throw new Exception($"resource{resource} clear not finished at{frame}");
 if(resource==6){if(p.AbilityPartyKind!=0||!before.SequenceEqual(new[]{g.Controllers[0],g.Controllers[2]}))throw new Exception("kind0 changed party");Console.WriteLine($"KIND0 resource={resource} immediate=1 unchanged=1");world.EndBattle();continue;}
 if(p.AbilityPartyKind!=1||g.Controllers[0]!=null||g.Controllers[2]!=null||p.Bodies[0]!=null||p.Bodies[2]!=null)throw new Exception($"resource{resource} did not releaseparty");
 for(int i=0;i<4;i++)p.Frame();if(g.Controllers[0]!=null)throw new Exception("Restored without native effectsignal");p.Vm.SignalRaised=true;p.Vm.CountedTasks=1;for(int wait=0;wait<4;wait++)p.Frame();if(g.Controllers[0]!=null)throw new Exception("Restored with counted effect outstanding");p.Vm.CountedTasks=0;p.Frame();if(g.Controllers[0]!=null)throw new Exception("Restored before twoframes");p.Frame();if(g.Controllers[0]!=null)throw new Exception("Restored after onlyoneframe");p.Frame();
 if(p.AbilityPartyKind!=0||g.Controllers[0]==null||g.Controllers[2]==null||p.Bodies[0]==null||p.Bodies[2]==null||ReferenceEquals(before[0],g.Controllers[0])||ReferenceEquals(before[1],g.Controllers[2]))throw new Exception("Missing fresh partyreload");
 if(!ReferenceEquals(human,p.Sprites[1])||!ReferenceEquals(enemy,g.Controllers[3]))throw new Exception("Changed human/enemy outside release scope");
 for(int i=0;i<2;i++)if(!ReferenceEquals(records[i],encounter.State[i==0?0:2].Character)||stats[i]!=(records[i].Hp,records[i].Ep,records[i].Gear.Hp,records[i].Gear.Fuel))throw new Exception("Changed canonicalresources");
 Console.WriteLine($"KIND1 resource={resource} exitframes={frame} ready={ready} pictures={pictures} signalwait=1 countwait=1 reload2frames=1 resourcesunchanged=1");world.EndBattle();
}
 PreparationRecords(disc); KindTwo(disc); EscortEligibility(disc); HumanEffects(disc); NativeEnemyEffect(disc);
 }

 private static void HumanEffects(Xeno.Disc.XenoDisc disc)
 {
foreach(var (caster,animation,resource) in new[]{(0,29,13),(1,30,36),(1,35,41)}){
 var w=XenoNewGame.Create(disc);if(caster!=0){w.LeaveParty(0);w.LeaveParty(2);w.Roster.Get(caster).Available=true;w.JoinParty(caster);}w.Roster.Get(3).Available=true;w.JoinParty(3);w.Roster.Get(3).Mounted=true;var row=BattleArenaSource.Formation(FieldArchive.Load(disc,55).Encounters,1);var src=BattleSource.Load(disc,row);var e=BattleEncounter.FromDisc(w,disc,55,1);var p=new BattlePlayback(e,disc,src.Formation.EnemySet,src.ArenaConfiguration,w.NextRandom,BattleEntryMode.Scripted);var g=p.Gears!;int actor=Enumerable.Range(0,3).Single(s=>e.State[s].Filled&&e.State[s].Character.Id==caster);int mounted=Enumerable.Range(0,3).Single(s=>e.State[s].Filled&&e.State[s].Mounted);var previous=g.Controllers[mounted];
 var plan=new List<BattleAction>{new(BattleActionKind.Attack,Animation:animation,TargetMask:8)};e.State.Queue.Actor=e.State[actor];
 // This presentation-only method supplies explicit zero result packets; use the production record-builder seam,
 // so its native 8b owns a real canonical row rather than borrowing a default managed action.
 e.State.Records.BeginTurn();e.State.Records.Build(e.State,e.State[actor],BattleProgram.PlayerTechnique,TurnKind.Command,plan.ToArray());
 e.State.Queue.Playback.Begin(ref plan);e.State.Queue.Playback.Advance();int f=0;bool cleared=false;
 for(;f<3000;f++){p.Frame();p.UpdateCamera();if(g.Controllers[mounted]==null)cleared=true;if(f>30&&p.AbilityPartyKind==0&&cleared&&g.Controllers[mounted]!=null&&p.LoadedAbility==resource)break;}if(f>=3000||p.AbilityPartyKind!=0||!cleared||ReferenceEquals(previous,g.Controllers[mounted]))throw new Exception("Native human effect did not release/reload party");Console.WriteLine($"HUMANCAST caster{caster} anim{animation} expected{resource} loaded{p.LoadedAbility} frames{f} kind{p.AbilityPartyKind} clear{cleared} signal{p.Vm.SignalRaised} count{p.Vm.CountedTasks} reload{!ReferenceEquals(previous,g.Controllers[mounted])}");
 w.EndBattle();
}

 }

 private static void NativeEnemyEffect(Xeno.Disc.XenoDisc disc)
 {
var w=XenoNewGame.Create(disc);w.Roster.Get(3).Available=true;w.JoinParty(3);w.Roster.Get(0).Mounted=true;w.Roster.Get(3).Mounted=true;var row=BattleArenaSource.Formation(FieldArchive.Load(disc,505).Encounters,2);var src=BattleSource.Load(disc,row);var e=BattleEncounter.FromDisc(w,disc,505,2);var p=new BattlePlayback(e,disc,src.Formation.EnemySet,src.ArenaConfiguration,w.NextRandom,BattleEntryMode.Scripted);var g=p.Gears!;
void Check(CommandResult r){if(!r.Succeeded)throw new Exception(r.Error);}
// Isolated native-method boundary inputs, not an earned future party or a played505 encounter.
e.State[3].Character.Gear.Hp=8000;Check(e.Decide(3,BattleProgram.EndTurn));e.State.Decisions.Enemies[0].Bytes[1]=2;w.RandomSeed=3;Check(e.Decide(3,BattleProgram.Turn));Console.WriteLine("ACTUAL_AI memory="+Convert.ToHexString(e.State.Decisions.Enemies[0].Bytes)+" plan="+string.Join(';',e.State.Decisions.Plan.Select(a=>$"{a.Kind}/{a.Argument}/{a.Animation}/{a.TargetMask:x}")));
var q=e.State.Queue;q.ExpectedActor=e.State[3];q.ExpectedProgram=BattleProgram.Turn;q.Requested++;Check(e.Commands.ExecuteImmediate(w,new CombatCommand(CombatOperation.BeginSequence,e.State[3])));Check(e.Calculate(3));e.State.Records.Build(e.State,e.State[3],BattleProgram.Turn,TurnKind.Command,q.Playback.Preparation);int f=0;bool cleared=false;var enemy=g.Controllers[3];
for(;f<4000;f++){if(!q.Playback.AwaitingPlayback){Check(e.Commands.ExecuteImmediate(w,new CombatCommand(CombatOperation.AdvanceSequence)));if(q.Playback.Phase==SequencePhase.Complete)break;}p.Frame();p.UpdateCamera();if(g.Controllers[0]==null)cleared=true;}
if(f>=4000||q.Playback.Phase!=SequencePhase.Complete||p.LoadedAbility!=138||p.AbilityPartyKind!=0||!cleared||!ReferenceEquals(enemy,g.Controllers[3])||g.Controllers[0]==null)throw new Exception("Actual native AI resource138 did not complete clear/reload");
Console.WriteLine($"ACTUAL_AI_EFFECT frames={f} complete={q.Playback.Phase} loaded={p.LoadedAbility} kind={p.AbilityPartyKind} clear={cleared} enemy_same={ReferenceEquals(enemy,g.Controllers[3])} party_reload={g.Controllers[0]!=null} state={p.Describe()}");w.EndBattle();

 }

 // No kind2 resource occurs in the original bank scan. Exercise its original keep-slot branch as a method contract.
 private static void KindTwo(XenoDisc disc)
 {
  var world=XenoNewGame.Create(disc);world.Roster.Get(3).Available=true;world.JoinParty(3);world.Roster.Get(3).Mounted=true;
  var row=BattleArenaSource.Formation(FieldArchive.Load(disc,55).Encounters,1);var source=BattleSource.Load(disc,row);var e=BattleEncounter.FromDisc(world,disc,55,1);
  var p=new BattlePlayback(e,disc,source.Formation.EnemySet,source.ArenaConfiguration,world.NextRandom,BattleEntryMode.Scripted);var g=p.Gears!;var actor=p.Sprites[0];var enemy=g.Controllers[3];var old=g.Controllers[2];p.Vm.Actor=actor;int ready=0;
  typeof(BattlePlayback).GetMethod("ClearParty",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(p,new object[]{6,2,(Action)(()=>ready++)});
  for(int f=0;f<500&&ready==0;f++)p.Frame();
  if(ready!=1||g.Controllers[2]!=null||!ReferenceEquals(actor,p.Sprites[0]))throw new Exception("Kind2 did not preserve original keep actor");
  p.Vm.SignalRaised=true;for(int f=0;f<3;f++)p.Frame();
  if(p.AbilityPartyKind!=0||g.Controllers[2]==null||ReferenceEquals(old,g.Controllers[2])||!ReferenceEquals(actor,p.Sprites[0])||!ReferenceEquals(enemy,g.Controllers[3]))throw new Exception("Kind2 reload scope differs from original branch");
  world.EndBattle();Console.WriteLine("KIND2_METHOD native_keep_actor=1 reload_other_mounted=1 enemy_unchanged=1");
 }
 private static void EscortEligibility(XenoDisc disc)
 {
  var world=XenoNewGame.Create(disc);var row=BattleArenaSource.Formation(FieldArchive.Load(disc,79).Encounters,0);var source=BattleSource.Load(disc,row);var e=BattleEncounter.FromDisc(world,disc,79,0);
  var p=new BattlePlayback(e,disc,source.Formation.EnemySet,source.ArenaConfiguration,world.NextRandom,BattleEntryMode.Scripted);var g=p.Gears!;var enemy=g.Controllers[3];
  if(!e.State[1].Guest||!e.State[2].Guest||e.State[1].Character.Gear.Id!=17||e.State[2].Character.Gear.Id!=17)throw new Exception("Original escort fixture changed");
  p.Vm.Actor=p.Bodies[3];int ready=0;typeof(BattlePlayback).GetMethod("LoadAbility",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(p,new object[]{13,(Action)(()=>ready++)});
  for(int f=0;f<500&&ready==0;f++)p.Frame();
  if(ready!=1||g.Controllers.Take(3).Any(c=>c!=null))throw new Exception("Original party exits did not include guest controllers");
  // Method-boundary negative: the typed no-Gear sentinel represents the native byte ff, never a reloadable id.
  e.State[1].Character.Gear.Id=-1;
  p.Vm.SignalRaised=true;for(int f=0;f<3;f++)p.Frame();
  if(p.AbilityPartyKind!=0||g.Controllers[0]==null||g.Controllers[1]!=null||g.Controllers[2]!=null||!ReferenceEquals(enemy,g.Controllers[3]))throw new Exception("Native GearID17 exclusion or enemy scope lost");
  world.EndBattle();Console.WriteLine("KIND1_ESCORT native_slots012_exit=1 gear_id17_and_none_not_reloaded=1 enemy_unchanged=1");
 }

 // A preparation loads the resource; only the later cast enters the effect's driver-state-8 wait.
 private static void PreparationRecords(XenoDisc disc)
 {
  var world=XenoNewGame.Create(disc);world.Roster.Get(3).Available=true;world.JoinParty(3);world.Roster.Get(3).Mounted=true;
  var row=BattleArenaSource.Formation(FieldArchive.Load(disc,55).Encounters,1);var source=BattleSource.Load(disc,row);var e=BattleEncounter.FromDisc(world,disc,55,1);
  var p=new BattlePlayback(e,disc,source.Formation.EnemySet,source.ArenaConfiguration,world.NextRandom,BattleEntryMode.Scripted);
  var plan=new List<BattleAction>{new(BattleActionKind.PrepareAbility,Argument:13),new(BattleActionKind.ShowName)};e.State.Queue.Actor=e.State[0];var playback=e.State.Queue.Playback;playback.Begin(ref plan);playback.Advance();
  int frames=0;for(;frames<500&&playback.AwaitingPlayback;frames++)p.Frame();
  if(playback.AwaitingPlayback||p.AbilityPartyKind!=1||p.Vm.SignalRaised)throw new Exception("Preparation incorrectly entered cast wait");
  playback.Advance();for(int f=0;f<10&&playback.AwaitingPlayback;f++)p.Frame();
  if(playback.AwaitingPlayback||p.AbilityPartyKind!=1)throw new Exception("Non-casting record blocked behind a prepared resource");
  world.EndBattle();Console.WriteLine($"KIND1_PREPARATION frames={frames} no_cast_wait=1 following_name_record_completed=1");
 }
}
