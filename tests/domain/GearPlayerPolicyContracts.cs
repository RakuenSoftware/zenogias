using System;
using System.Collections.Generic;
using Xeno.Combat;
using Xeno.Disc;
namespace Xeno.Tests.Domain;
internal static class GearPlayerPolicyContracts
{
 public static void Run(string image)
 {
  using var disc=XenoDisc.OpenImage(image);var world=XenoNewGame.Create(disc);var pilot=world.PartyRecord(0)!;world.AssignGear(pilot,0);pilot.Mounted=true;world.PartyFrameMask&=~4u;
  var fight=BattleEncounter.FromDisc(world,disc,55,1);var state=fight.State;state.Cycle.Slot=0;state.SelectedTarget=3;var actor=state[0];int checks=0;var feedback=new GearPlayer.Feedback();
  if(pilot.Abilities2!=0 || !fight.TechniqueAvailable(0) || fight.Techniques[0] is not {Record:21,Cost:2,Descriptor:0x1000})throw new Exception("Native Fei Guided Shot context changed.");
  void Check(int menu,int wanted,string name){state.Controls.Menu=menu;int actual=GearPlayer.Command(fight,true,feedback);if(actual!=wanted)throw new Exception($"Gear policy {name}: {actual:x} != {wanted:x}");checks++;}
  state.Selection.Stage=BattleSelectionStage.Idle;
  Check(0x19,0x20,"unknown target conserves EP with basic attack");
  var plan=new List<BattleAction>{new(BattleActionKind.Attack,DamageRecord:2,TargetMask:8)};
  state.Queue.Playback.Begin(ref plan);state.Queue.Playback.Advance();state.Queue.Actor=state[3];state.Queue.Program=BattleProgram.Turn;
  state.Displays.Begin(3,0,0,default);feedback.Observe(fight);
  if(feedback.ZeroTargets!=0)throw new Exception("Enemy action was attributed to Fei.");checks++;
  state.Queue.Actor=actor;state.Queue.Program=BattleProgram.PlayerAttack;
  state.Displays.Begin(3,4,0,default);feedback.Observe(fight);
  if(feedback.ZeroTargets!=0)throw new Exception("Miss was treated as a visible zero.");checks++;
  state.Displays.Begin(3,0,45,default);feedback.Observe(fight);
  if(feedback.ZeroTargets!=0)throw new Exception("Positive basic damage switched away from attacks.");checks++;
  state.Displays.Begin(3,0,0,default);feedback.Observe(fight);
  if(!feedback.Resisted(3))throw new Exception("Visible basic zero was not remembered.");checks++;
  Check(0x10,0x1000,"observed zero opens Ether before Booster");Check(0x13,0x20,"confirm Ether command");
  state.Queue.Program=BattleProgram.PlayerTechnique;state.Displays.Begin(3,0,48,default);feedback.Observe(fight);
  if(!feedback.Resisted(3))throw new Exception("Positive Guided Shot forgot the resisted physical target.");checks++;
  state.Selection.Stage=BattleSelectionStage.List;Check(0x13,0x20,"choose first Guided Shot");
  state.Selection.Stage=BattleSelectionStage.Targeting;Check(0x13,0x20,"confirm spell target");
  state.Selection.Stage=BattleSelectionStage.Idle;Check(0x19,0x40,"leave attack page for Ether");
  long ep=pilot.Ep;pilot.Ep=1;Check(0x19,0x20,"insufficient EP retains basic attack");pilot.Ep=ep;
  int learned=pilot.Abilities3;pilot.Abilities3=0;Check(0x19,0x20,"unlearned Ether retains basic attack");pilot.Abilities3=learned;
  actor.CommandTable|=0x20;Check(0x19,0x20,"grey Ether retains basic attack");actor.CommandTable&=~0x20;
  world.EndBattle();
  // Original RESULT801e3e14 maps actual Fei FootC000 to Gear1800; this isolated input contract checks that branch.
  pilot.Abilities2=0x1800;fight=BattleEncounter.FromDisc(world,disc,55,1);state=fight.State;state.Cycle.Slot=0;state.SelectedTarget=3;actor=state[0];state.Selection.Stage=BattleSelectionStage.Idle;
  if(actor.MaxAttackLevel!=1 || !fight.GearAttacks[3].Installed || !fight.GearAttacks[4].Installed)throw new Exception("Native learned Gear tier changed.");
  feedback.Observe(fight);if(feedback.ZeroTargets!=0)throw new Exception("Feedback leaked between encounters.");checks++;
  state.GearTurnLevel=1;state.GearStep=0;Check(0x19,0x80,"learned tier keeps weak opening");
  state.GearStep=1;state.GearTier=0;Check(0x19,0x10,"learned tier keeps medium Deathblow");world.EndBattle();
  Console.WriteLine($"XENO_GEAR_PLAYER_POLICY checks={checks} guided_shot_record=21 observed_zero=1 miss_ignored=1 learned_tier_unchanged=1 failed=0");
 }
}
