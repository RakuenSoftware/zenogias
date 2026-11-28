// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
namespace Xeno.Tests;
/// <summary>Isolated native field73 scene analysis, or explicitly selected bank/menu unit probes using immutable earned cards.
/// Default scene input is Circle only; menu mode mutates asset bytes solely to test native reload. No chronological arrival/save claim.</summary>
public partial class FieldVariableAliasViewContracts : Node
{
 public override async void _Ready()
 {
  await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int status=1;
  try {
   var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);
   var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
   string card=OS.GetCmdlineUserArgs().FirstOrDefault(a=>a.StartsWith("--world-card="))?[13..]??throw new Exception("Provide immutable --world-card");
   bool bankContract=OS.GetCmdlineUserArgs().Contains("--bank-contract");
   bool menuContract=OS.GetCmdlineUserArgs().Contains("--menu-contract");int menuPhase=0,menuTicks=0,stableControl=0,menuOriginal=0;Xeno.Disc.SpriteBank? retained=null;
   byte[] original=File.ReadAllBytes(card);loop.Campaign=TitleLoop.ReadCard(original,disc);loop.ChangeField(menuContract?288:73,menuContract?3:0);
   for(int frame=0;frame<12000;frame++) {
    Input.ActionRelease("ui_accept");Input.ActionRelease("battle_medium");Input.ActionRelease("ui_cancel");
    if(menuPhase==0) {if(!menuContract&&frame%12<4)Input.ActionPress("ui_accept");}
    else {menuTicks++;if(menuPhase==1&&menuTicks<=8)Input.ActionPress("battle_medium");if(menuPhase==2&&menuTicks%12==0&&!loop.MainMenu.Opening&&!loop.MainMenu.Entering&&!loop.MainMenu.Closing){Input.ParseInputEvent(new InputEventAction{Action="ui_cancel",Pressed=true});Input.FlushBufferedEvents();}}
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
    if(menuContract && loop.DiscField is { FieldId:288 } room) {
     if(!room.Host.PlayerControlHeld&&!room.Host.MenuDisabled&&!loop.Paused)stableControl++;else stableControl=0;
     if(menuPhase==0&&stableControl>=30&&loop.FieldPartySpriteBanks.TryGet(0,out var loaded)) {
      retained=loaded.Bank;menuOriginal=retained.U16(0x85c);
      GD.Print($"FIELD_PARTY_MENU_PROBE field={room.FieldId} word={loop.FieldWord:x4} drawing={loaded.Drawing} original={menuOriginal:x4}");
      if(!room.Host.WriteOutsideVariables(0x8004,menuOriginal^1)||retained.U16(0x85c)!=(menuOriginal^1))throw new Exception("Menu asset-lifetime probe failed");
      menuPhase=1;menuTicks=0;
     }
     if(menuPhase==1&&(loop.DiscMenuOpen||loop.MainMenu.IsOpen)){menuPhase=2;menuTicks=0;}
     if(menuPhase==2&&!loop.DiscMenuOpen&&!loop.MainMenu.IsOpen&&menuTicks>=38) {
      if(retained==null||retained.U16(0x85c)!=menuOriginal||!loop.FieldPartySpriteBanks.TryGet(0,out var restored)||!ReferenceEquals(restored.Bank,retained)||!File.ReadAllBytes(card).SequenceEqual(original))throw new Exception("Normal menu return did not restore the retained buffer or changed card");
      GD.Print($"FIELD_PARTY_LIFETIME_MENU_PASS field=288 ticks={frame} normal_triangle_cancel=1 raw_asset_probe=1 original_asset_bytes_restored=1 owner_preserved=1 card_unchanged=1 unit_analysis=1");status=0;break;
     }
     if(menuPhase!=0&&menuTicks>300)throw new Exception($"Normal Triangle/Cancel menu sequence stalled phase={menuPhase} native={loop.DiscMenuOpen} main={loop.MainMenu.IsOpen} opening={loop.MainMenu.Opening} entering={loop.MainMenu.Entering} closing={loop.MainMenu.Closing}");
     continue;
    }
    if(!menuContract && loop.DiscField is { } view && view.FieldId!=73) {
     if(view.FieldId!=293||!loop.FieldPartySpriteBanks.TryGet(0,out var current)||current.Bank.U16(0x85c)!=4)throw new Exception("Same-mode native handoff erased the raw party-buffer write");
     if(!File.ReadAllBytes(card).SequenceEqual(original))throw new Exception("Card changed");
     GD.Print($"FIELD_VARIABLE_ALIAS_VIEW_PASS source=73 destination={view.FieldId} ticks={frame} progress={loop.Campaign.Variables.Read(0,true)} card_unchanged=1 same_mode_alias_retained=1 isolated_analysis=1");status=0;break;
    }
   }
   if(status!=0)throw new Exception("Field73 did not complete its native scene");
  }catch(Exception error){GD.PrintErr("FIELD_VARIABLE_ALIAS_VIEW_ERROR "+error);}
  Input.ActionRelease("ui_accept");Input.ActionRelease("battle_medium");Input.ActionRelease("ui_cancel");GetTree().Quit(status);
 }
}
