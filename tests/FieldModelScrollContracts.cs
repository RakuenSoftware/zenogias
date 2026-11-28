// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using Xeno.Disc;
namespace Xeno.Tests;
/// <summary>Actual disc model texture-scroll path; direct opcode host invocation is an isolated render contract.</summary>
public partial class FieldModelScrollContracts:Node
{
 public override async void _Ready(){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int result=1;try{
 var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
 string card=OS.GetCmdlineUserArgs().FirstOrDefault(a=>a.StartsWith("--world-card="))?[13..] ?? throw new Exception("Provide --world-card=PATH to an earned campaign card.");
 loop.Campaign=TitleLoop.ReadCard(File.ReadAllBytes(card),disc);loop.ChangeField(287);
 for(int i=0;i<600&&(!GodotObject.IsInstanceValid(loop.DiscField)||loop.DiscField!.Host.SceneData==null);i++){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
 var view=loop.DiscField??throw new Exception("No field287");for(int i=0;i<3;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
 var row=view.Host.SceneData!.Objects.Single(o=>o.Id==16);GD.Print($"MODEL_SCROLL source field=287 actor=16 model={row.Model} flags={row.Flags:x4}");
 try{for(int cycle=0;cycle<4;cycle++){for(int shift=0;shift<26;shift++){view.Host.ShiftModelTexture(16,-1,0);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}for(int shift=0;shift<26;shift++){view.Host.ShiftModelTexture(16,1,0);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}}}catch(Exception error){
  var style=view.Field.PrepareModelStyle("16",out var model);GD.Print($"MODEL_SCROLL_FAILURE style={style} model={(model!=null)} surfaces={model?.Mesh?.GetSurfaceCount()}");
  if(model?.Mesh is { } mesh)for(int n=0;n<mesh.GetSurfaceCount();n++){using var arrays=mesh.SurfaceGetArrays(n);var uv=arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();GD.Print($"MODEL_SCROLL_SURFACE {n} material={model.GetActiveMaterial(n)?.GetClass()} uv_count={uv.Length} min={(uv.Length>0?new Vector2(uv.Min(x=>x.X),uv.Min(x=>x.Y)):Vector2.Zero)} max={(uv.Length>0?new Vector2(uv.Max(x=>x.X),uv.Max(x=>x.Y)):Vector2.Zero)}");}
  throw new Exception("Original -1,0 scroll failed",error);
 }
 if(view.Field.PrepareModelStyle("16",out var final)!=Error.Ok || final==null || final.TextureOffset!=Vector2.Zero)throw new Exception("Model appearance or net texture offset was lost.");
 if(row.Model!=0 || row.Flags!=0x0290)throw new Exception("Source model or flags changed.");
 GD.Print($"MODEL_SCROLL_CONTRACTS field=287 actor=16 cycles=4 shifts=208 offset={final.TextureOffset} source_flags={row.Flags:x4} failed=0");result=0;
 }catch(Exception error){GD.PrintErr("MODEL_SCROLL_ERROR "+error);}GetTree().Quit(result);}
}
