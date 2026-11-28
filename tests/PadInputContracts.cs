// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
namespace Xeno.Tests;
/// <summary>Regression for synchronous pad polling after buffered simulated GUI events.</summary>
public partial class PadInputContracts:Node
{
 private int _events;
 public override void _Input(InputEvent input){if(input is InputEventAction)_events++;}
 public override async void _Ready()
 {
  await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetNode<TitleLoop>("/root/TitleLoop").SetPhysicsProcess(false);
  int result=1;bool accumulated=Input.UseAccumulatedInput;
  try{
   Input.UseAccumulatedInput=true;
   foreach(var (action,mask) in new[]{("ui_accept",0x20),("field_jump",0x80),("battle_medium",0x10),("ui_up+ui_right",0x3000)}){
    int before=_events;RouteBattlePlayer.PressInput(action,true);
    if(TitleLoop.SourceButtons()!=mask || _events-before!=action.Split('+').Length)throw new Exception("Press batch was not polled and dispatched immediately: "+action);
    RouteBattlePlayer.PressInput(action,false);
    if(TitleLoop.SourceButtons()!=0 || _events-before!=2*action.Split('+').Length)throw new Exception("Release batch left a stale pad or lost GUI delivery: "+action);
   }
   RouteBattlePlayer.PressInput("ui_accept",true);RouteBattlePlayer.PressInput("ui_accept",false);RouteBattlePlayer.PressInput("field_jump",true);
   if(TitleLoop.SourceButtons()!=0x80)throw new Exception("Confirm spilled into the attack page's weak input.");
   RouteBattlePlayer.PressInput("field_jump",false);GD.Print($"PAD_INPUT_CONTRACTS immediate_masks=5 gui_events={_events} stale_confirm=0 failed=0");result=0;
  }catch(Exception error){GD.PrintErr("PAD_INPUT_CONTRACTS "+error);}
  finally{Input.UseAccumulatedInput=accumulated;}
  GetTree().Quit(result);
 }
}
