// SPDX-License-Identifier: AGPL-3.0-only
using Godot;using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text.Json;
namespace Xeno.Tests;
/// <summary>Explicit staged native174ENTRY0 UNIT; no cards or campaign proof.</summary>
public partial class Field174RigViewContracts:Node{
TitleLoop loop=null!;string output="";int tick;readonly List<object> samples=new();readonly Dictionary<string,(double X,double Z)> ways=new();string? held;bool sceneStarted;
public override async void _Ready(){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int result=1;bool reproduced=false;string failure="";bool expect=OS.GetCmdlineUserArgs().Contains("--expect-unfixed");
try{output=OS.GetCmdlineUserArgs().Single(x=>x.StartsWith("--output="))[9..];Directory.CreateDirectory(output);loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");assets.ReloadAssets();if(assets.Failure!="")throw new Exception(assets.Failure);var world=XenoNewGame.Create(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));world.Roster.SetActive([0]);world.Variables.Write(0,87);world.Variables.Write(0xc2,0x09e1);loop.Campaign=world;
GD.Print("FIELD174_RIG_UNIT assumptions=new_native_kernel GP87 party[0,255,255] C2=09e1 initialRawField=c0ae ENTRY0 confirm8of12 all_other_globals_defaults only_normal_frames_buttons_after_admission=true cards=false campaign=false");loop.ChangeField(0xc0ae,0);
for(tick=0;tick<18000;tick++){ProbeParticles("before");if(loop.Failure!=""){failure=loop.Failure;reproduced=failure.Contains("rig slot 1 is empty");await Capture("failure");if(expect&&reproduced){result=0;break;}throw new Exception(failure);}if(loop.DiscBattleRequest is {} battle){samples.Add(new{tick,battleField=battle.Field,formation=battle.Formation});if(expect)throw new Exception("Baseline reached battle without expected failure");if(battle.Formation!=14)throw new Exception("Unexpected native battle admission");await Capture("native-formation14-admission");result=0;break;}
var v=loop.DiscField;if(GodotObject.IsInstanceValid(v)&&v!.State!=null&&tick%60==0){var row=new{tick,field=v.FieldId,entry=loop.FieldEntry,gp=v.Interpreter.Get(0),c2=v.Interpreter.Get(0xc2),pcs=v.Interpreter.Entities.Select(e=>e.Pc).ToArray(),rigSlots=v.Host.RigSlots.Select(r=>r.Slot).ToArray()};samples.Add(row);GD.Print("FIELD174_RIG_SAMPLE "+JsonSerializer.Serialize(row));}
string? want=tick%12<8?"ui_accept":null;
if(GodotObject.IsInstanceValid(v)&&v!.State!=null&&v.FieldId==174){var host=v.Host;var vm=v.Interpreter;
if(tick>30&&(host.WindowsOpen||v.State.Control.PlayerHold!=0))sceneStarted=true;
if(!sceneStarted&&!loop.Paused&&v.State.Control.PlayerHold==0&&host.TryActorPosition(host.ControlledActor,out var me)){
ValidateDiscOpening.CameraWays(v,ways);var aim=ValidateDiscOpening.NavigateAim(host.Walkmesh,host,vm,me,-873,-1582,-1,out _);
if(ValidateDiscOpening.NavWait||aim==null)throw new Exception("Native quad2 approach WAIT: "+ValidateDiscOpening.NavigationNote);
want=ValidateDiscOpening.NavigationDirection(host.Walkmesh,host,vm,me,ways,aim.Value.X-me.X/65536.0,aim.Value.Z-me.Z/65536.0,0);
if(ValidateDiscOpening.NavWait)throw new Exception("Native selected-pad WAIT: "+ValidateDiscOpening.NavigationNote);
}}
SetInput(want);loop._PhysicsProcess(1.0/60);ProbeParticles("after");await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
if(result!=0)throw new Exception("Bounded original174 scene did not reach formation14");GD.Print($"FIELD174_RIG_PASS expect_unfixed={expect} reproduced={reproduced} tick={tick}");}
catch(Exception e){failure=e.ToString();GD.PrintErr("FIELD174_RIG_FAIL "+e);}
finally{SetInput(null);if(output!="")File.WriteAllText(Path.Combine(output,"receipt.json"),JsonSerializer.Serialize(new{scope="EXPLICIT_UNIT_NOT_CAMPAIGN",cards=false,result,tick,reproduced,expectUnfixed=expect,failure,samples},new JsonSerializerOptions{WriteIndented=true}));}GetTree().Quit(result);}
void ProbeParticles(string phase){var v=loop.DiscField;if(!sceneStarted||!GodotObject.IsInstanceValid(v)||v!.State==null)return;var host=v.Host;var groups=host.ParticleGroups;
for(int gi=0;gi<groups.Group.Length;gi++){var g=groups.Group[gi];if(g==null)continue;for(int bi=0;bi<g.Banks.Length;bi++){var b=g.Banks[bi];int space=b.Flags>>4&3;if(space!=1)continue;bool has=host.GearRigs.Has(b.Rig);for(int pi=0;pi<g.Particles[bi].Length;pi++){var p=g.Particles[bi][pi];if(p.Live==0||p.Birth==0||(!(!has||p.Life==1)))continue;var row=new{tick,phase,group=gi,bank=bi,particle=pi,owner=groups.Owner[gi],live=p.Live,birth=p.Birth,life=p.Life,emission=b.EmissionTicks,space,rig=b.Rig,bone=b.Bone,slotPresent=has,actor14pc=v.Interpreter.Entities[14].Pc};samples.Add(row);GD.Print("FIELD174_PARTICLE_PROBE "+JsonSerializer.Serialize(row));}}}}
void SetInput(string? want){if(want==held)return;if(held!=null)foreach(var a in held.Split('+'))RouteBattlePlayer.PressInput(a,false);if(want!=null)foreach(var a in want.Split('+'))RouteBattlePlayer.PressInput(a,true);held=want;}
async System.Threading.Tasks.Task Capture(string name){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output,name+".png"));}
}
