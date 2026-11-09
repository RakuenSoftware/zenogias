using Godot;
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using System.Security.Cryptography;
using System.Linq;
using Wol.Engine;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Uses the original tutorial-room save point and the real slot/Continue I/O.</summary>
public partial class ValidateNativeSaves : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.Paused=true;
        try
        {
            loop.SaveRoot="res://.cache/typed-migration/native-save-slots";
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach(string argument in OS.GetCmdlineUserArgs()) if(argument.StartsWith("--installation=")) {assets.RootPath=argument[15..];assets.ReloadAssets();}
            if (assets.Failure!="") throw new InvalidOperationException(assets.Failure);
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--event=",StringComparison.Ordinal))
                {
                    int split=argument.IndexOf('=',8); if (split<0) throw new ArgumentException("Use --event=asset=local-path.");
                    assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..];
                }
                else if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=Path.GetDirectoryName(file)!;using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=Path.Combine(folder,entry.Value.GetProperty("file").GetString()!);
                }
            }
            int selectedField=5;foreach(string argument in OS.GetCmdlineUserArgs()) if(argument.StartsWith("--field=")) selectedField=int.Parse(argument[8..]);
            if(selectedField is not (5 or 15)) throw new ArgumentException("Only the original Lahan or Mountain Path save point is qualified here.");
            string saveActor=selectedField==5?"15":"60";
            bool gearGraphics=Array.Exists(OS.GetCmdlineUserArgs(),static argument=>argument=="--gear-graphics");
            loop.ChangeField(selectedField|(gearGraphics?0x4000:0));
            FieldView? originalView=null;
            for (int tick=0;tick<3000;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (!loop.Paused && loop.FieldView is { } view)
                {
                    if (view.Field.Dialogues.Count>0 && tick%20==0) view.Field.AdvanceDialogue();
                    loop._PhysicsProcess(1d/30);
                    if (tick>180 && view.ScriptState!.InitializedCount==view.ScriptState.Entities.Length && view.Field.PlayerId=="1" && view.Field.ControlEnabled && view.Field.Dialogues.Count==0) { originalView=view; break; }
                }
                if (tick%8==0 || loop.Paused) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if (originalView==null) throw new InvalidOperationException("The tutorial room did not become playable.");
            var campaign=loop.Campaign!; var fei=campaign.Roster.Get(0); fei.Hp=7; fei.Ep=3; campaign.Gold=12345; campaign.Variables.Write(1022,0xfedc);
            int expectedItem=campaign.Inventory.Quantity(61)+1; if (!campaign.Inventory.Add(0,61,1)) throw new InvalidOperationException("Cannot stage the save inventory check.");
            var field=originalView.Field;
            for (int tick=0;tick<12;tick++) { field.MoveActor(Vector3.Right,1d/30); loop._PhysicsProcess(1d/30); }
            field.SetActorFacing("1",1.234f); field.SetCameraScalar(CameraPart.Orbit,2.75f*Mathf.Pi/4,1);
            loop._PhysicsProcess(1d/30);
            originalView.RequestScriptInteraction(saveActor);
            for (int tick=0;tick<180 && !GetTree().Paused;tick++) { loop._PhysicsProcess(1d/30); if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); }
            if (!loop.Paused || !GetTree().Paused || originalView.ScriptState!.Menu.Receipt==null) throw new InvalidOperationException("The original save cube did not open its native slot menu.");
            GetNode<SceneManager>("/root/SceneManager").RestorePresentationPoses();
            var point=field.Actors["1"].Position; float heading=field.ActorHeadings["1"],camera=field.OrbitHeading;
            AcceptDialog? slots=null; foreach (var child in loop.GetChildren()) if (child is AcceptDialog dialog && dialog.Title=="Save Game") slots=dialog;
            if (slots==null) throw new InvalidOperationException("The source save-point request has no slot UI.");
            slots.GetOkButton().EmitSignal(Button.SignalName.Pressed);
            string path=ProjectSettings.GlobalizePath(loop.SaveRoot.PathJoin("slot-01.json"));
            if (!System.IO.File.Exists(path)) throw new InvalidOperationException("The actual Save button did not write its selected slot.");
            byte[] saved=System.IO.File.ReadAllBytes(path);
            if(System.IO.File.Exists(path+".tmp") || GetTree().Paused || loop.Paused || originalView.ScriptState!.Menu.Receipt!=null) throw new InvalidOperationException("Save did not atomically finish and resume its original invocation.");
            if(loop.SaveGame(-1)=="" || loop.LoadGame(15)=="" || loop.SaveGame(1)=="") throw new InvalidOperationException("Slot bounds or save-point permissions were ignored.");
            bool oldEquipment=Array.IndexOf(OS.GetCmdlineUserArgs(),"--legacy-no-equipment")>=0;
            bool legacyFormat=oldEquipment || Array.IndexOf(OS.GetCmdlineUserArgs(),"--legacy")>=0;
            if (legacyFormat)
            {
                // Deliberate old-format input, transcoded from serialized bytes; no live campaign is duplicated.
                using var current=JsonDocument.Parse(saved); var native=current.RootElement.GetProperty("payload"); var savedWorld=native.GetProperty("world");
                using var fieldProgram=JsonDocument.Parse(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets[$"field.{selectedField}.events.{(selectedField==5?7:9)}"]));
                var templates=fieldProgram.RootElement.GetProperty("world").GetProperty("character_stats");
                var oldWorld=new JsonObject { ["gold"]=savedWorld.GetProperty("gold").GetUInt32(),["random_seed"]=savedWorld.GetProperty("random_seed").GetUInt32(),["party"]=JsonNode.Parse(savedWorld.GetProperty("active").GetRawText()) };
                var active=new JsonObject(); var inactive=new JsonObject(); var actors=new JsonObject(); var characterViews=new JsonObject(); var mounted=new JsonObject(); var gears=new JsonObject(); var available=new JsonArray();
                foreach (var character in savedWorld.GetProperty("characters").EnumerateArray())
                {
                    int id=character.GetProperty("Id").GetInt32(); string name=id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    bool selected=false; foreach (var member in savedWorld.GetProperty("active").EnumerateArray()) if (member.GetInt32()==id) selected=true;
                    string bank=selected?"active":"inactive"; var record=new JsonObject();
                    foreach (var stat in templates.GetProperty(name).EnumerateObject())
                    {
                        JsonElement value;
                        if (stat.Name.StartsWith("accessory_",StringComparison.Ordinal)) value=character.GetProperty("Accessories")[int.Parse(stat.Name[10..])];
                        else if (stat.Name.StartsWith("proficiency_",StringComparison.Ordinal)) value=character.GetProperty("Proficiency")[int.Parse(stat.Name[12..])];
                        else
                        {
                            string property=string.Concat(stat.Name.Split('_').Select(static part=>char.ToUpperInvariant(part[0])+part[1..]));
                            value=character.GetProperty(property);
                        }
                        record[stat.Name]=JsonNode.Parse(value.GetRawText());
                    }
                    if (oldEquipment) foreach (string equipment in new[] {"weapon_id","accessory_0","accessory_1","accessory_2"}) if (id!=0 || equipment!="accessory_0") record.Remove(equipment);
                    record["mounted"]=character.GetProperty("Mounted").GetBoolean(); record["assigned_gear"]=character.GetProperty("Gear").GetProperty("Id").GetInt32();
                    (selected?active:inactive)[name]=record;
                    actors[name]=new JsonObject { ["$ref"]=new JsonArray("roster",bank,name) }; characterViews[name]=new JsonObject { ["$ref"]=new JsonArray("roster",bank,name) };
                    mounted[name]=new JsonObject { ["$ref"]=new JsonArray("character_stats",name,"mounted") }; gears[name]=new JsonObject { ["$ref"]=new JsonArray("character_stats",name,"assigned_gear") };
                    if (character.GetProperty("Available").GetBoolean()) available.Add(id);
                }
                oldWorld["roster"]=new JsonObject { ["active"]=active,["inactive"]=inactive }; oldWorld["actors"]=actors; oldWorld["character_stats"]=characterViews;
                oldWorld["mounted"]=mounted; oldWorld["assigned_gears"]=gears; oldWorld["available_party"]=available;
                var words=new JsonObject(); int address=0; foreach (var word in savedWorld.GetProperty("variables").EnumerateArray()) { words[address.ToString(System.Globalization.CultureInfo.InvariantCulture)]=word.GetUInt16(); address+=2; } oldWorld["vars"]=words;
                var counters=new JsonObject(); var slotsByBank=new JsonObject(); int category=0;
                foreach (var bank in savedWorld.GetProperty("inventory").EnumerateArray())
                {
                    var slotsInBank=new JsonArray(); foreach (var stack in bank.EnumerateArray())
                    {
                        if (stack.ValueKind==JsonValueKind.Null) slotsInBank.Add(-1);
                        else { int item=category*256+stack[0].GetInt32(); slotsInBank.Add(item); counters[item.ToString(System.Globalization.CultureInfo.InvariantCulture)]=stack[1].GetInt32(); }
                    }
                    slotsByBank[category.ToString(System.Globalization.CultureInfo.InvariantCulture)]=slotsInBank; category++;
                }
                oldWorld["inventory"]=counters; oldWorld["inventory_slots"]=slotsByBank;
                var pose=native.GetProperty("checkpoint"); var coordinates=pose.GetProperty("position");
                var oldPose=new JsonObject { ["pending"]=true,["position"]=new JsonObject { ["x"]=coordinates[0].GetSingle(),["y"]=coordinates[1].GetSingle(),["z"]=coordinates[2].GetSingle() },["layer"]=pose.GetProperty("layer").GetInt32(),["heading"]=pose.GetProperty("heading").GetDouble(),["camera_sector"]=pose.GetProperty("camera_sector").GetDouble() };
                var oldPayload=new JsonObject { ["schema"]=1,["game"]="xeno",["field"]=5,["entry"]=loop.FieldEntry,["roster_schema"]=1,["equipment_schema"]=1,["world"]=oldWorld,["checkpoint"]=oldPose };
                using var parsed=Godot.Json.ParseString(oldPayload.ToJsonString());
                using var legacyRoot=parsed.AsGodotDictionary(); legacyRoot["schema"]=1; legacyRoot["field"]=selectedField; legacyRoot["entry"]=loop.FieldEntry; legacyRoot["roster_schema"]=1; legacyRoot["equipment_schema"]=1; if (oldEquipment) legacyRoot.Remove("equipment_schema");
                using var legacyPose=legacyRoot["checkpoint"].AsGodotDictionary(); legacyPose["layer"]=pose.GetProperty("layer").GetInt32();
                string encoded=Marshalls.VariantToBase64(parsed);
                var oldEnvelope=new JsonObject { ["encoding"]="godot-variant-v1",["payload"]=encoded,["sha256"]=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(encoded))) };
                saved=Encoding.UTF8.GetBytes(oldEnvelope.ToJsonString()); System.IO.File.WriteAllBytes(path,saved);
            }
            fei.Hp=1; campaign.Gold=9;
            var damaged=JsonNode.Parse(saved)!; damaged["sha256"]=new string('0',64);
            System.IO.File.WriteAllText(path,damaged.ToJsonString());
            if (loop.LoadGame(0)=="" || !ReferenceEquals(loop.Campaign,campaign) || fei.Hp!=1 || campaign.Gold!=9) throw new InvalidOperationException("A damaged checksum replaced or mutated the live campaign.");
            if(!legacyFormat) foreach(bool missingEquipment in new[]{false,true})
            {
                var invalid=JsonNode.Parse(saved)!;var payload=invalid["payload"]!;
                if(missingEquipment)payload["world"]!["characters"]![0]!.AsObject().Remove("WeaponId");
                else payload["field"]=999999;
                invalid["sha256"]=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload.ToJsonString())));
                System.IO.File.WriteAllText(path,invalid.ToJsonString());
                if(loop.LoadGame(0)=="" || !ReferenceEquals(loop.Campaign,campaign) || loop.FieldView!=originalView || fei.Hp!=1 || campaign.Gold!=9) throw new InvalidOperationException("Malformed location or equipped slots replaced the live campaign.");
            }
            System.IO.File.WriteAllBytes(path,saved);
            loop.ReturnToTitle(); bool continued=false;
            for (int tick=0;tick<2000;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.Title?.Movie!=null && !loop.Paused && !GetNode<SceneManager>("/root/SceneManager").IsTransitioning) loop.TitleMovieFinished(loop.Title.MovieReceipt);
                else if (loop.MenuVisible && GetTree().CurrentScene is TitleScreen title && !loop.Paused)
                {
                    Input.ActionRelease("ui_accept"); title.Menu.GetNode<Button>("Continue").EmitSignal(Button.SignalName.Pressed);
                    AcceptDialog? loadSlots=null; foreach (var child in loop.GetChildren()) if (child is AcceptDialog dialog && dialog.Title=="Continue") loadSlots=dialog;
                    if (loadSlots==null) throw new InvalidOperationException("The real title Continue button did not open its slot UI.");
                    loadSlots.GetOkButton().EmitSignal(Button.SignalName.Pressed);
                    if (loop.FieldId!=selectedField || loop.Campaign==null) throw new InvalidOperationException("Continue rejected the saved slot: "+loadSlots.Title);
                    continued=true; break;
                }
                if (loop.Title!=null && loop.Title.Movie==null && !loop.MenuVisible) Input.ActionPress("ui_accept"); else Input.ActionRelease("ui_accept");
                loop._PhysicsProcess(1d/30); await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if (!continued) throw new InvalidOperationException("The original title loop never presented Continue.");
            for (int tick=0;tick<3000;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (!loop.Paused && loop.FieldView is { } view)
                {
                    loop._PhysicsProcess(1d/30);
                    if (tick>120 && !view.ScriptState!.Checkpoint.Pending && view.Field.PlayerId=="1")
                    {
                        GetNode<SceneManager>("/root/SceneManager").RestorePresentationPoses(); var restored=loop.Campaign!; var restoredFei=restored.Roster.Get(0);
                        if (ReferenceEquals(restored,campaign) || restoredFei.Hp!=7 || restoredFei.Ep!=3 || restored.Gold!=12345 || restored.Inventory.Quantity(61)!=expectedItem || restored.Variables.Read(1022,false)!=0xfedc) throw new InvalidOperationException("A successful save load lost persistent campaign data.");
                        if (!ReferenceEquals(restoredFei,restored.Roster.Active[0]) || view.Field.Actors["1"].Position.DistanceTo(point)>.01f || Math.Abs(view.Field.ActorHeadings["1"]-heading)>.001 || Math.Abs(Mathf.Wrap(view.Field.OrbitHeading-camera,-Mathf.Pi,Mathf.Pi))>.001) throw new InvalidOperationException("The native checkpoint lost its canonical character, position or fractional angles.");
                        if(loop.FieldGearGraphics!=gearGraphics || view.ScriptState.GearGraphics!=gearGraphics)throw new InvalidOperationException("Save/Continue lost the native field drawing mode.");
                        view.RequestScriptInteraction(saveActor);
                        for (int wait=0;wait<180 && !GetTree().Paused;wait++) loop._PhysicsProcess(1d/30);
                        if (view.ScriptState!.Menu.Receipt is not { } pendingMenu) throw new InvalidOperationException("The restored save point could not reopen.");
                        view.ScriptEvents!.Cancel(pendingMenu.Slot);
                        if (GetTree().Paused || loop.Paused || view.ScriptState.MenuOpen || view.ScriptState.Menu.Receipt.HasValue || view.ScriptState.Menu.Finish(view.ScriptEvents,pendingMenu)) throw new InvalidOperationException("Cancelling the actual source save invocation retained the UI, input gate or a stale receipt.");
                        GD.Print("XENO_NATIVE_SAVEPOINT_PASS field=",selectedField," source_cube=",saveActor," legacy_input=",legacyFormat?1:0," legacy_equipment_fallback=",oldEquipment?1:0," actual_slot_button=1 title_continue_button=1 actual_load_button=1 checksum=1 invalid_preserves_live_campaign=1 reload=1 resources=1 inventory=1 full_global_words=1 position=1 fractional_heading=1 camera=1 drawing_mode=1 cancellation_retires_ui=1 no_state_snapshot=1");
                        loop.Paused=true; view.RetireTypedEvents(); GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest); return;
                    }
                }
                if (tick%8==0 || loop.Paused) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException("The native saved field never completed its checkpoint restoration.");
        }
        catch (Exception error) { loop.Paused=true; Input.ActionRelease("ui_accept"); GetTree().Paused=false; GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
