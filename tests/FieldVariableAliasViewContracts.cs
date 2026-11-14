using Godot;
using System;
using System.IO;
using System.Linq;
namespace Xeno.Tests;
/// <summary>Isolated field73 initial-state analysis using an immutable earned card; no chronological arrival or save claim.</summary>
public partial class FieldVariableAliasViewContracts : Node
{
 public override async void _Ready()
 {
  await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int status=1;
  try {
   var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);
   var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
   string card=OS.GetCmdlineUserArgs().FirstOrDefault(a=>a.StartsWith("--world-card="))?[13..]??throw new Exception("Provide immutable --world-card");
   byte[] original=File.ReadAllBytes(card);loop.Campaign=TitleLoop.ReadCard(original,disc);loop.ChangeField(73,0);
   bool bankContract=OS.GetCmdlineUserArgs().Contains("--bank-contract");
   for(int frame=0;frame<12000;frame++) {
    if(frame%12<4)Input.ActionPress("ui_accept");else Input.ActionRelease("ui_accept");
    loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
    if(loop.Failure!="")throw new Exception(loop.Failure);
    if(bankContract && loop.DiscField is { FieldId:73 } source && source.Host.PartySprites.Count>0) {
     var host=source.Host;var drawing=host.PartySprites.FirstOrDefault(x=>x.Slot==0);var task=host.SpriteTask(drawing.Actor);
     if(task?.Primary is { } bank && bank.Data.Length==81576) {
      byte[] record=task.Record.ToArray();var code=task.Code;long revision=task.PartsRevision;
      var definition=source.Field.CharacterDefinitions[drawing.Actor.ToString()];
      var asset=source.Field.CharacterAssets.Single(a=>ReferenceEquals(a.Definition.Frames,definition.Frames));
      var clip=asset.Frames.GetAnimationNames().First(n=>n.ToString().StartsWith("frame.25.",StringComparison.Ordinal));
      var texture=asset.Frames.GetFrameTexture(clip,0);byte[] pixels=texture.GetImage().GetData();
      if(!host.WriteOutsideVariables(0x8004,4)||bank.Data[0x85c]!=4||bank.Data[0x85d]!=0)throw new Exception("Native party0 byte ownership failed");
      if(!record.SequenceEqual(task.Record)||!ReferenceEquals(code,task.Code)||task.PartsRevision!=revision||!ReferenceEquals(definition,source.Field.CharacterDefinitions[drawing.Actor.ToString()]))throw new Exception("Raw bank write changed cached parts or sprite task before rebuild");
      // Force every original live-VRAM callback with identical texels. Geometry must remain as cached before Compose.
      long redraws=source.Vram.Redecoded;var words=source.Vram.Words;
      words.Write(0,0,1024,512,(ushort[])words.Words.Clone());
      if(source.Vram.Flush()!=Error.Ok||source.Vram.Redecoded==redraws||!pixels.SequenceEqual(texture.GetImage().GetData()))throw new Exception("Live VRAM recompose advanced geometry before native parts rebuild");
      host.ReadPartyDrawing(0,0);host.BindPartyDrawing(0);
      if(!ReferenceEquals(task.Primary,bank)||!ReferenceEquals(task.Code,bank.Data)||ReferenceEquals(code,task.Code)||bank.Data[0x85c]!=0xf8||bank.Data[0x85d]!=0xdd||!record.SequenceEqual(task.Record))throw new Exception("Slot reload did not retain owner/cursors/clocks or restore native bytes");
      GD.Print("FIELD_VARIABLE_ALIAS_BANK_PASS slot=0 offset=85c value=0004 task_preserved=1 cached_parts_preserved=1 reload_owner_preserved=1 vram_geometry_frozen=1 unit_analysis=1");status=0;break;
     }
    }
    if(loop.DiscField is { } view && view.FieldId!=73) {
     if(view.FieldId!=293 && view.FieldId!=291)throw new Exception("Unexpected native destination "+view.FieldId);
     if(!File.ReadAllBytes(card).SequenceEqual(original))throw new Exception("Card changed");
     GD.Print($"FIELD_VARIABLE_ALIAS_VIEW_PASS source=73 destination={view.FieldId} ticks={frame} progress={loop.Campaign.Variables.Read(0,true)} card_unchanged=1 isolated_analysis=1");status=0;break;
    }
   }
   if(status!=0)throw new Exception("Field73 did not complete its native scene");
  }catch(Exception error){GD.PrintErr("FIELD_VARIABLE_ALIAS_VIEW_ERROR "+error);}
  Input.ActionRelease("ui_accept");GetTree().Quit(status);
 }
}
