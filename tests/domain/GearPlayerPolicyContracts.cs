// SPDX-License-Identifier: AGPL-3.0-only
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
 /// <summary>--gear-tactics-policy: GearPlayer.Tactics' tier aim, level building and fuel budget on the attack page.</summary>
 public static void RunTactics(string image)
 {
  using var disc=XenoDisc.OpenImage(image);var world=XenoNewGame.Create(disc);world.Roster.SetActive([0]);var pilot=world.Roster.Get(0);world.AssignGear(pilot,0);pilot.Mounted=true;
  pilot.Abilities2=0x1a00;var fight=BattleEncounter.FromDisc(world,disc,55,1);var state=fight.State;var actor=state[0];var feedback=new GearPlayer.Feedback();int checks=0;
  state.Cycle.Slot=0;state.SelectedTarget=3;state.Selection.Stage=BattleSelectionStage.Idle;state.GearStep=0;state.GearTier=-1;
  if(actor.MaxAttackLevel!=2 || !state[3].Mounted)throw new Exception("Tactics context changed (Fei 1a00 against a Gear).");
  var table=fight.GearAttacks;pilot.Gear.MaxFuel=3000;pilot.Gear.Status80=0;
  bool saved=GearPlayer.Tactics;GearPlayer.Tactics=true;
  try
  {
   void Check(int level,long fuel,int menu,int wanted,string name){state.GearTurnLevel=level;pilot.Gear.Fuel=fuel;state.Controls.Menu=menu;int actual=GearPlayer.Command(fight,true,feedback);if(actual!=wanted)throw new Exception($"Gear tactics {name}: {actual:x} != {wanted:x}");checks++;}
   if(GearPlayer.AimTier(fight,actor,feedback)!=1)throw new Exception("An untried tier 1 is not tried first.");checks++;
   Check(0,3000,0x19,0x20,"level 0 builds with the strongest basic");
   Check(1,3000,0x19,0x80,"latched level 1 opens the aimed tier 1");
   Check(2,3000,0x19,0x80,"a higher latched level still opens the aimed tier");
   long need=table[0].Fuel+table[4].Fuel+table[0].Fuel;
   Check(0,need-1,0x19,0x40,"a tank that cannot pay the build and the Deathblow leaves the attack page");
   Check(0,need-1,0x12,0x20,"... and Charges");
   bool bank=GearPlayer.Bank;GearPlayer.Bank=true;
   try
   {
    Check(1,3000,0x19,0x20,"--gear-bank: latched level 1 under a ceiling of 2 builds the bank");
    Check(2,3000,0x19,0x80,"--gear-bank: latched level 2 opens tier 1 and keeps one level");
    Check(1,table[0].Fuel+table[4].Fuel,0x19,0x80,"--gear-bank: a tank that cannot pay the bank spends the level");
   }
   finally{GearPlayer.Bank=bank;}
  }
  finally{GearPlayer.Tactics=saved;}
  world.EndBattle();
  Console.WriteLine($"XENO_GEAR_TACTICS_POLICY checks={checks} aim_untried_lowest=1 bank=1 open=1 fuel_budget=1 charge=1 failed=0");
 }
 public static void RunCharge(string image,bool expectCycle)
 {
  using var disc=XenoDisc.OpenImage(image);var world=XenoNewGame.Create(disc);world.Roster.SetActive([0]);var pilot=world.Roster.Get(0);world.AssignGear(pilot,0);pilot.Mounted=true;
  var fight=BattleEncounter.FromDisc(world,disc,55,1);var state=fight.State;var actor=state[0];
  // Explicit UNIT initial active command, not a campaign admission or a resource entitlement.
  pilot.Gear.MaxHp=pilot.Gear.Hp=3000;pilot.Gear.MaxFuel=1500;pilot.Gear.Fuel=40;pilot.Gear.Attribute57=0;pilot.Gear.Status80|=0x8000;pilot.Status84|=0x8000;
  pilot.Abilities2=0x1a00;actor.AttackLevel=0;state.GearTurnLevel=0;state.GearStep=0;state.GearTier=-1;state.RemainingAp=pilot.ApPerTurn;
  state.Cycle.Slot=0;state.Cycle.Requested=state.Cycle.Completed+1;state.Cycle.Stage=TurnStage.Active;state.Phase=BattlePhase.Player;
  state.Controls.Menu=0x10;state.Controls.Ready=true;state.Controls.TurnSeen=state.Cycle.Requested;state.Selection.Stage=BattleSelectionStage.Idle;state.SelectedTarget=3;
  if(!expectCycle)
  {
   int originalCommands=actor.CommandTable,checks=0;
   foreach((int Menu,int Fuel,bool Active,bool Disabled,int Want) test in new[]{(0x10,40,true,false,0x2000),(0x15,40,true,false,0x20),(0x12,40,true,false,0x2000),(0x10,40,true,true,0x8000),(0x10,40,false,false,0x8000),(0x10,100,true,false,0x20),(0x10,1500,false,false,0x2000),(0x19,40,true,false,0x20)})
   {
    state.Controls.Menu=test.Menu;pilot.Gear.Fuel=test.Fuel;pilot.Gear.Status80=test.Active?0x8000:0;actor.CommandTable=test.Disabled?originalCommands|4:originalCommands;
    int actual=GearPlayer.Command(fight,true);if(actual!=test.Want)throw new Exception($"Charge policy menu/grey/attack control {test}: {actual:x}");checks++;
   }
   state.Selection.Stage=BattleSelectionStage.Targeting;if(GearPlayer.Command(fight,true)!=0x20)throw new Exception("Low-fuel policy intercepted target confirmation");checks++;
   state.Selection.Stage=BattleSelectionStage.List;if(GearPlayer.Command(fight,true)!=0x20)throw new Exception("Low-fuel policy intercepted list confirmation");checks++;
   actor.CommandTable=originalCommands;state.Selection.Stage=BattleSelectionStage.Idle;state.Controls.Menu=0x10;pilot.Gear.Fuel=40;pilot.Gear.Status80=0x8000;
   Console.WriteLine($"GEAR_CHARGE_POLICY_CONTROLS_PASS checks={checks} grey_retained=1 full_booster_on_retained=1 normal_attack_retained=1 target_list_priority=1");
  }
  int charges=0,off=0;bool release=false,attack=false;long lastTurn=-1;
  Console.WriteLine("EXPLICIT_CHARGE_UNIT assumptions=disc55.1 soloFei mountedGear0 activeTurn lowFuel40 MaxFuel1500 level0 boosterOn attr57zero noCampaignCards=1 noPostSetupWrites=1");
  for(int tick=0;tick<30000;tick++)
  {
   if(fight.PlayerCanAct)
   {
    if(state.Cycle.Requested!=lastTurn){lastTurn=state.Cycle.Requested;Console.WriteLine($"CHARGE_UNIT_TURN tick={tick} turn={lastTurn} menu={state.Controls.Menu:x} fuel={pilot.Gear.Fuel} booster={(pilot.Gear.Status80&0x8000)!=0} level={actor.AttackLevel}");
     if(charges>=4){if(expectCycle && pilot.Gear.Fuel==40 && (pilot.Gear.Status80&0x8000)!=0){Console.WriteLine("GEAR_CHARGE_FIXED_POINT_REPRO charges=4 native_order_charge30_then_booster30=1");world.EndBattle();return;}throw new Exception("Repeated low-fuel Charge cycle did not recover");}}
    if(release){fight.SetButtons(0);release=false;}
    else{int menu=state.Controls.Menu;int input=GearPlayer.Command(fight,booster:true);bool accepted=fight.SetButtons(input);release=true;if(accepted&&input==0x20 && menu==0x12){charges++;Console.WriteLine($"CHARGE_UNIT_CHARGED tick={tick} fuel={pilot.Gear.Fuel} count={charges}");}if(accepted&&input==0x20&&menu==0x15){off++;Console.WriteLine($"CHARGE_UNIT_BOOSTER tick={tick} active={(pilot.Gear.Status80&0x8000)!=0}");}}
   }
   var advanced=fight.AdvanceTick();if(!advanced.Succeeded)throw new Exception(advanced.Error);
   var playback=state.Queue.Playback;if(playback.AwaitingPlayback){attack|=state.Queue.Actor?.Slot==0 && playback.Current.Kind==BattleActionKind.Attack;if(!fight.CompletePlayback(playback.Requested))throw new Exception("Charge UNIT playback receipt rejected");}
   if(attack){if(expectCycle)throw new Exception("Old policy did not reproduce permanent Charge cycle");if(off!=1 || charges<1)throw new Exception("Policy attacked without ordinary Booster OFF/Charge");Console.WriteLine($"GEAR_CHARGE_RECOVERY_PASS tick={tick} off={off} charges={charges} fuel={pilot.Gear.Fuel} active={(pilot.Gear.Status80&0x8000)!=0}");world.EndBattle();return;}
   if(state.Phase is BattlePhase.Defeat or BattlePhase.Victory)throw new Exception("Charge UNIT ended actual encounter before qualification");
  }
  throw new Exception("Charge UNIT reached bound without recovery or repeated-cycle proof");
 }

}
