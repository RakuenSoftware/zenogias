using Godot;
using System;
using System.Text.Json;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>A deliberate boarding fixture against installed field drawings and canonical pilots.</summary>
public partial class ValidateFieldGears:FieldView
{
    public override void _Ready()
    {
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;loop.FieldId=278;loop.FieldEntry=0;
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? fixture=null;bool initiallyMounted=false;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();}
                else if(argument.StartsWith("--fixture="))fixture=argument[10..];
                else if(argument=="--initially-mounted")initiallyMounted=true;
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
            }
            if(fixture==null || assets.Failure!="")throw new InvalidOperationException("Supply the installed field-Gear fixture.");
            using var content=assets.FieldContent(278);using var document=content["document"].AsGodotDictionary();using var textures=content["textures"].AsGodotDictionary();
            Definition=new(document);Field=new();AddChild(Field);Field.SetPhysicsProcess(false);
            if(Field.LoadField(document,textures)!=Error.Ok)throw new InvalidOperationException("Cannot load the original field drawing.");
            using var program=JsonDocument.Parse(System.IO.File.ReadAllText(fixture));LoadTypedEvents(program.RootElement);ScriptEvents!.Drain();
            var world=ScriptEvents.World;var fei=world.Roster.Get(0);var citan=world.Roster.Get(2);var pilot=Field.Actors["4"];var parked=Field.Actors["1"];
            if(!ScriptState!.GearGraphics || fei.Mounted!=initiallyMounted || citan.Mounted || parked.Visible==initiallyMounted || PartyActors[0]!="4" || GearActors[0]!="1" || Field.PlayerId!="4")throw new InvalidOperationException("Loading Gear graphics changed a pilot's form or lost the parked address.");
            if(!ReferenceEquals(((ScriptEntityState)Field.ActorPhysics["4"]).Character,fei) || !ReferenceEquals(((ScriptEntityState)Field.ActorPhysics["1"]).Character,fei))throw new InvalidOperationException("The parked Gear created a second pilot record.");
            if(GearSlotActors[0]!="1" || GearSlotActors[2]!=null)throw new InvalidOperationException("The field lost the native Gear slot addresses.");
            if(!Field.CharacterDefinitions["4"].Animations["idle.4"][0].Drawing.Asset.StartsWith(initiallyMounted?"graphics/character.field-gear-0.":"graphics/character.fei.",StringComparison.Ordinal))throw new InvalidOperationException("Room entry selected the wrong pilot drawing.");
            if(initiallyMounted){ScriptEvents.Start(4);ScriptEvents.Drain();}
            if(fei.Mounted || !Field.CharacterDefinitions["4"].Animations["idle.4"][0].Drawing.Asset.StartsWith("graphics/character.fei.",StringComparison.Ordinal) || !Field.CharacterDefinitions["1"].Animations["idle.4"][0].Drawing.Asset.StartsWith("graphics/character.field-gear-0.",StringComparison.Ordinal))throw new InvalidOperationException("Dismount did not restore the distinct pilot and parked Gear drawings.");
            foreach(int signal in new[]{1,2,255})
            {
                Field.SpriteStates["4"].LastMarker=signal.ToString();ScriptEvents.Start(2);ScriptEvents.Drain();
                if(ScriptState.Variables.Read(1024,false)!=signal || ScriptState.Variables.Read(1026,false)!=4 || Field.SpriteStates["4"].LastMarker!=(signal==1?"1":""))throw new InvalidOperationException("The active pilot signal lost its latch, consume behavior or original actor address.");
            }
            ScriptEvents.Start(3);ScriptEvents.Drain();
            if(ScriptState.Variables.Read(1024,false)!=0 || ScriptState.Variables.Read(1026,false)!=0)throw new InvalidOperationException("An absent Gear slot retained another actor's signal.");
            Field.ControlEnabled=true;Field.AimActor("4",new(ActorAimKind.Actor,Target:"1"));Field.RequestInteraction();ScriptEvents.Drain();
            if(!fei.Mounted || citan.Mounted || parked.Visible || !pilot.Visible || Field.PlayerId!="4" || !ReferenceEquals(world.Roster.Active[0],fei) || !ReferenceEquals(world.Roster.Active[1],citan))throw new InvalidOperationException($"Boarding state: fei={fei.Mounted}, citan={citan.Mounted}, parked={parked.Visible}, pilot={pilot.Visible}, player={Field.PlayerId}.");
            if(!Field.CharacterDefinitions["4"].Animations["idle.4"][0].Drawing.Asset.StartsWith("graphics/character.field-gear-0.",StringComparison.Ordinal))throw new InvalidOperationException("Boarding did not restore the Gear drawing.");
            long hp=fei.Hp;fei.Hp-=7;if(((ScriptEntityState)Field.ActorPhysics["4"]).Character!.Hp!=hp-7)throw new InvalidOperationException("The mounted presentation retained copied character resources.");
            Field.RequestInteraction();ScriptEvents.Drain();if(!fei.Mounted || citan.Mounted || parked.Visible)throw new InvalidOperationException("Repeated boarding exchanged the body twice.");
            var position=new Vector3(-3.5f,.5f,2.75f);Field.SetActorPosition("4",position);Field.ActorWalkmeshes["4"]=0;
            long gearHp=fei.Gear.Hp,fuel=fei.Gear.Fuel;hp=fei.Hp;
            ScriptEvents.Start(4);ScriptEvents.Drain();
            if(fei.Mounted || citan.Mounted || !parked.Visible || pilot.Position!=position || parked.Position!=position || Field.PlayerId!="4" || world.Roster.Get(0)!=fei || fei.Hp!=hp || fei.Gear.Hp!=gearHp || fei.Gear.Fuel!=fuel)throw new InvalidOperationException("Scripted dismount lost a pilot, actor placement or canonical resources.");
            if(!Field.CharacterDefinitions["4"].Animations["idle.4"][0].Drawing.Asset.StartsWith("graphics/character.fei.",StringComparison.Ordinal))throw new InvalidOperationException("A later dismount retained the Gear drawing.");
            if(world.Variables.Read(0x2a,false)!=278 || world.Variables.Read(0x2c,true)!=-224 || world.Variables.Read(0x2e,true)!=176)throw new InvalidOperationException("Dismount did not retain the parked Gear's original field coordinates.");
            if((ScriptState.Entities[4].Flags0&0x700)!=0x400 || ScriptState.Entities[1].Jump.Active)throw new InvalidOperationException("Dismount retained the mounted movement class or Gear jump.");
            ScriptEvents.Start(4);ScriptEvents.Start(5);ScriptEvents.Drain();
            if(fei.Mounted || !parked.Visible || parked.Position!=position || fei.Hp!=hp || fei.Gear.Hp!=gearHp || fei.Gear.Fuel!=fuel)throw new InvalidOperationException("Repeated or absent-slot dismount exchanged another body.");
            RetireTypedEvents();GD.Print("XENO_FIELD_GEARS_PASS load_graphics_preserves_form=1 normal_interaction=1 parked_gear=1 same_pilot=1 same_player_address=1 mixed_party=1 repeated_boarding=1 pilot_signal_latch=1 absent_pilot_signal=1 scripted_dismount=1 parked_coordinates=1 repeated_dismount=1 absent_dismount=1");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
