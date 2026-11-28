// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xeno.Combat;
namespace Xeno.Tests;
/// <summary>Actual-disc field initialization and retained-scene mode-word ownership. Handoffs/results below are isolated lifecycle fixtures, not played battles.</summary>
public partial class FieldModeWordContracts : Node
{
 TitleLoop loop=null!;
 async Task Wait(Func<bool> ready,string what)
 {
  for(int frame=0;frame<1800&&!ready();frame++)
  {await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
  if(!ready())throw new Exception("Timed out: "+what);
 }
 void Check(bool value,string message){if(!value)throw new Exception(message);}
 async Task<DiscFieldView> Field(int word,int entry)
 {
  var old=loop.DiscField;loop.ChangeField(word,entry);
  Check(loop.FieldId==(word&0x3fff)&&loop.FieldWord==word,"Staged field word lost or inherited flags.");
  await Wait(()=>GodotObject.IsInstanceValid(loop.DiscField)&&loop.DiscField!=old&&loop.DiscField!.Host.SceneData!=null,"field "+word.ToString("x4"));
  return loop.DiscField!;
 }
 public override async void _Ready()
 {
  await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int code=1;
  try
  {
   loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);
   var args=OS.GetCmdlineUserArgs();string card=args.FirstOrDefault(a=>a.StartsWith("--world-card="))?[13..]??throw new Exception("Provide earned --world-card=PATH.");
   var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);loop.Campaign=TitleLoop.ReadCard(File.ReadAllBytes(card),disc);
   int raw=loop.Campaign.Resume.Field;Check(raw==0xc042,"Contract requires earned cave save14.");
   var view=await Field(raw,5);Check(view.State.Control.Field==raw&&loop.FieldWord==raw,"Raw load word changed.");
   string output=args.FirstOrDefault(a=>a.StartsWith("--materials="))?[12..]??"";
   if(output!="")File.WriteAllLines(output,view.Host.Walkmesh.Materials.Select((word,index)=>$"{index} {word}"));
   // Explicit human request must reset the staged flags instead of inheriting the previous Gear scene.
   var human=await Field(71,0);Check(loop.FieldWord==71&&human.State.Control.Field==71,"Gear flags leaked into human field.");
   // Original field66 FE1E02 sets graphics flags during init, after this deliberately unflagged request.
   view=await Field(66,3);Check(loop.FieldWord==0xc042&&view.State.Control.Field==0xc042,"FE1E change was hidden by the requested word.");
   var battle=new BattleHandoff(66,0,true,null);Check(view.State.BattleHandoff.Request(battle),"Battle request rejected.");loop.StartDiscBattle(battle);
   Check(loop.DiscField==null&&loop.FieldWord==0xc042,"Suspended battle lost current field word.");
   await Wait(()=>GodotObject.IsInstanceValid(loop.DiscBattle)&&!loop.Paused,"battle entry");
   // Only exercise the public scene-return boundary; no combat/reward assertion is made.
   loop.DiscBattleReturned(BattleExit.Escape);
   await Wait(()=>loop.DiscField==view&&!loop.Paused,"battle return");
   Check(loop.FieldWord==0xc042&&loop.FieldId==66&&view.State.Control.Field==0xc042,"Battle return restored stale field flags.");
   Check(view.State.Battling.Request(new(BattlingLaunch.Bout,BattlingRule.Bout,0,1,1,0)),"Battling request rejected.");loop.LeaveForBattling(view);
   Check(loop.DiscField==null&&loop.FieldWord==0xc042,"Suspended Battling lost field word.");
   await Wait(()=>GetTree().CurrentScene is BattlingMode,"Battling entry");
   loop.FinishBattling((BattlingMode)GetTree().CurrentScene,0x7f);
   await Wait(()=>loop.DiscField==view&&!loop.Paused,"Battling return");
   Check(loop.FieldWord==0xc042&&loop.FieldId==66&&view.State.Control.Field==0xc042,"Battling return restored stale field flags.");
   GD.Print("FIELD_MODE_WORD_CONTRACT_PASS raw_load=c042 masked=66 human_reset=0047 fe1e=c042 battle_resume=c042 battling_resume=c042");code=0;
  }
  catch(Exception error){GD.PrintErr("FIELD_MODE_WORD_ERROR "+error);}
  GetTree().Quit(code);
 }
}
