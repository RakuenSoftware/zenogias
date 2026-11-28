// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using Xeno.Battle;
using Xeno.Combat;
namespace Xeno.Tests;
/// <summary>Analysis-only pre-load Fei/status context; ordinary original encounter and player buttons, no outcome claim.</summary>
public partial class FragmentPlaybackViewContracts:Node
{
 public override async void _Ready()
 {
  await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int result=1;
  try{
   var args=OS.GetCmdlineUserArgs();string card=args.Single(a=>a.StartsWith("--world-card="))[13..];byte[] before=File.ReadAllBytes(card);
   int cadence=args.Contains("--every-frame")?1:8;
   var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Campaign=TitleLoop.ReadCard(before,DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
   // Explicit isolated initial context, not an earned roster/status or campaign continuation.
   loop.Campaign.Roster.SetActive([0]);loop.Campaign.Roster.Get(0).Status7c|=0x800;
   loop.StartDiscBattle(new BattleHandoff(135,2,false,null,BattleEntryMode.Scripted));
   for(int f=0;f<2400&&(loop.DiscBattle==null||loop.Paused)&&loop.Failure=="";f++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
   var view=loop.DiscBattle??throw new Exception(loop.Failure);var p=view.Playback;var state=view.Encounter.State;
   var player=new RouteBattlePlayer(s=>GD.Print("FRAGMENT_PLAYER "+s));long approach=-1;int held=0;bool sawCount=false,approachDone=false,deathblow=false,ambientUncounted=false;long returned=-1;string last="";
   for(int f=0;f<12000;f++){
    var q=state.Queue;var seq=q.Playback;
    deathblow|=state.DeathblowsTriggered>0&&state.Chain==9;
    var ambient=p.Vm.Tasks.Where(t=>t.Parent is { } owner && (owner.U32(0xb0)&0x100)!=0).ToArray();
    ambientUncounted|=ambient.Length>0&&ambient.All(t=>!t.Counted);
    if(!approachDone&&p.StatusDrawingsStarted>0&&q.Program==BattleProgram.PlayerApproach&&seq.AwaitingPlayback){approach=seq.Requested;sawCount|=p.Vm.CountedTasks>0;held++;}
    if(!approachDone&&approach>=0&&seq.Completed>=approach){GD.Print($"FRAGMENT_APPROACH_PASS frame={f} receipt={approach} native_status=1 counted_children={sawCount}");approachDone=true;held=0;}
    if(approachDone&&q.Program==BattleProgram.PlayerAttack&&seq.AwaitingPlayback&&seq.Current.Kind==BattleActionKind.Return)returned=seq.Requested;
    if(returned>=0&&seq.Completed>=returned&&view.Encounter.PlayerCanAct){if(!deathblow||!ambientUncounted)throw new Exception("Missing genuine learned deathblow or native uncounted status descendant");GD.Print($"FRAGMENT_RETURN_PASS frame={f} return={returned} next_control=1 senretsu_row1=1 uncounted_status_children=1 status={p.StatusDrawingsStarted}");result=0;break;}
    if(held>360)throw new Exception($"Approach held by ambient tasks receipt={approach} {p.Describe()}");
    string now=$"{q.Program}/{seq.Requested}/{seq.Completed}/{seq.Index}/{seq.Count} {p.Describe()}";
    if(now!=last&&(f%30==0||held==1)){GD.Print($"FRAGMENT_FRAME f={f} status={p.StatusDrawingsStarted} {now}");last=now;}
    string? action=player.Step(view.Encounter);view.Tick(action==null?0:RouteBattlePlayer.Mask(action));
    if(f%cadence==0)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
   }
   if(!before.AsSpan().SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Immutable card changed");
   view.GetParent().RemoveChild(view);view.QueueFree();for(int k=0;k<8;k++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
  }catch(Exception e){GD.PrintErr("FRAGMENT_ERROR "+e);}
  GetTree().Quit(result);
 }
}
