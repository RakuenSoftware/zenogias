using Godot;
using System;
using System.Globalization;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

public partial class FieldView
{
    /// <summary>Import each authored character bank once, then bind its assignment to the actual actor.</summary>
    private XenoPresentation BindCharacter(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args");
        if(type is "actor.gear" or "actor.board" or "actor.gear_signal" or "actor.disembark")return BindFieldGear(command);
        if(type=="actor.map_gear")return BindMapGear(command);
        foreach (var property in args.EnumerateObject()) if (!(property.Name is "actor" or "asset" || type == "actor.sprite" && property.Name == "variant")) throw new ArgumentException("Unbound character asset argument: " + property.Name);
        if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A field character requires an installed bank identity.");
        string actor = args.GetProperty("actor").GetString()!; int asset = args.GetProperty("asset").GetInt32(); string identifier;
        if (!Field.Actors.ContainsKey(actor) || asset < 0) throw new ArgumentException("Invalid installed character actor or bank.");
        if (type == "actor.character")
        {
            if ((uint)asset>=(uint)Definition.CharacterAssets.Length) throw new ArgumentException("Unbound party character bank: " + asset);
            identifier=Definition.CharacterAssets[asset];
        }
        else if (type == "actor.sprite")
        {
            identifier = $"field-{_loop.FieldId}-{asset}"; int variant = args.TryGetProperty("variant", out var authored) ? authored.GetInt32() : 0;
            if (variant < 0) throw new ArgumentException("Invalid installed sprite variant.");
            if (variant != 0) identifier += "-variant-" + variant;
        }
        else if (type == "actor.special_animation") identifier = "special-" + asset;
        else throw new ArgumentException("Unbound character resource instruction: " + type);
        Vector3? spawn = null; int layerIndex = -1;
        if (type=="actor.character" && Definition.Entries.Length>0)
        {
            var entry=(uint)_loop.FieldEntry<Definition.Entries.Length?Definition.Entries[_loop.FieldEntry]:Definition.MissingEntry??throw new ArgumentException("Invalid installed field entry.");spawn=entry.Position;layerIndex=entry.Layer;
            if ((uint)layerIndex>=Field.WalkmeshLayers.Length) throw new ArgumentException("Invalid installed player spawn layer.");
        }
        var compiled=LoadCharacterBank(actor,identifier,type=="actor.special_animation"?"special.":"");
        var gears=new System.Collections.Generic.Dictionary<int,CharacterAsset>();
        if(type=="actor.character")foreach(var gear in Definition.GearAssets)gears.Add(gear.Key,LoadCharacterBank(actor,gear.Value,""));
        var field = Field; var partyActors = PartyActors; bool party = type == "actor.character";
        if (party) partyActors.EnsureCapacity(12);
        return new((XenoWorld world, in PresentationReceipt _) =>
        {
            // The field guest (identity 11) holds a party slot without a roster record or a Gear.
            bool controlled=party && world.PartyIdentity(0)==asset;
            var record=party && asset!=XenoWorld.FieldGuest?world.Roster.Get(asset):null;
            var bank=record!=null && ScriptState!.GearGraphics && record.Mounted?gears[record.Gear.Id]:compiled;
            var assigned = field.SetCharacter(actor, bank); if (assigned != Error.Ok) return assigned;
            if (party)
            {
                partyActors[asset]=actor;
                if (field.ActorPhysics.TryGetValue(actor,out var body) && body is ScriptEntityState entity)
                {
                    entity.Character=record;entity.PartyIdentity=asset;
                    // OP16 preserves authored flags, assigns the on-foot movement
                    // class and enables collision for the party leader.
                    entity.Flags0=(entity.Flags0&~0x300u)|0x20400u;
                    if(ScriptState!.GearGraphics && record is { Mounted: true })entity.Flags0=(entity.Flags0&~0x500u)|0x200u;
                    if(controlled)entity.Flags0=(entity.Flags0&~0x80u)|0x4000u;
                    entity.Flags4=(entity.Flags4&~0x800u)|0x400u;
                }
            }
            if(spawn.HasValue)
            {
                assigned=field.SetActorPosition(actor,spawn.Value);field.ActorWalkmeshes[actor]=layerIndex;
            }
            if (!controlled) return assigned;
            int selected=spawn.HasValue?layerIndex:field.ActorWalkmeshes.GetValueOrDefault(actor);
            if((uint)selected>=field.WalkmeshLayers.Length)return Error.InvalidData;
            return assigned == Error.Ok ? field.AttachPlayer(actor, field.WalkmeshLayers[selected], selected,requireSurface:false) : assigned;
        });
    }
    /// <summary>Own the installed sprite bank's compilation and per-actor effect resources.</summary>
    private CharacterAsset LoadCharacterBank(string actor,string identifier,string prefix)
    {
        string bankKey = actor + ":" + identifier;
        if (!_characterAssets.TryGetValue(bankKey, out var compiled))
        {
            using var content = _assets.CharacterContent(identifier);
            if (content.Count == 0) throw new ArgumentException("Missing installed character asset: " + identifier);
            // This is the import boundary. Its parsed document is discarded after native bank compilation.
            using var definition = content["definition"].AsGodotDictionary();
            definition["anchor_depth_bias"] = .125; definition["ground_origin"] = true; definition["camera_facing"] = true;
            if (definition.TryGetValue("model_effects", out var modelEffects))
            {
                using var effects = modelEffects.AsGodotDictionary(); using var children = effects["children"].AsGodotDictionary();
                if (!_effectModelPackages.TryGetValue(identifier, out int modelBase))
                {
                    modelBase = Field.ModelMeshes.Count;
                    using var models = effects["models"].AsGodotArray(); using var textures = content["textures"].AsGodotDictionary();
                    var loaded = Field.LoadModels(models, textures); if (loaded != Error.Ok) throw new ArgumentException("Cannot import character effect models: " + loaded);
                    foreach (var child in children)
                    {
                        using var item = child.Value.AsGodotDictionary(); using var track = item["track"].AsGodotDictionary();
                        var registered = Field.SetTransformTrack(identifier + "." + child.Key.AsString(), track);
                        if (registered != Error.Ok) throw new ArgumentException("Cannot import character effect track: " + registered);
                    }
                    _effectModelPackages.Add(identifier, modelBase);
                }
                foreach (var child in children)
                {
                    string id = actor + ".fx." + child.Key.AsString();
                    if (Field.Actors.ContainsKey(id)) continue;
                    var node = new Node3D { Name = id, Visible = false }; Field.Actors[actor].AddChild(node); Field.Actors.Add(id, node);
                    using var item = child.Value.AsGodotDictionary();
                    var linked = Field.SetModel(id, modelBase + item["model"].AsInt32());
                    if (linked == Error.Ok) linked = Field.ApplyCharacterCue(new CharacterCue { Kind = CharacterCueKind.Owner, Actor = id, Target = actor });
                    if (linked != Error.Ok) throw new ArgumentException("Cannot bind character effect actor: " + linked);
                }
                using var events = definition["events"].AsGodotDictionary();
                foreach (var clip in events)
                {
                    using var cues = clip.Value.AsGodotArray();
                    foreach (var value in cues)
                    {
                        using var cue = value.AsGodotDictionary(); if (cue.GetValueOrDefault("type", "").AsString() != "command") continue;
                        using var authored = cue["command"].AsGodotDictionary(); using var parameters = authored["args"].AsGodotDictionary();
                        if (!parameters.TryGetValue("child", out var childKey)) continue;
                        string child = childKey.AsString(); using var effect = children[child].AsGodotDictionary();
                        parameters.Remove("child"); parameters["actor"] = actor + ".fx." + child;
                        if (parameters.Remove("track_ref"))
                        {
                            parameters["track"] = identifier + "." + child; parameters["rate_actor"] = actor;
                            if (effect["inherit_heading"].AsBool()) parameters["heading_actor"] = actor;
                        }
                        if (parameters.Remove("protection_ref")) parameters["ticks"] = effect["protection_frames"].AsDouble() * Field.PresentationHz / 60;
                    }
                }
            }
            using var images = content["images"].AsGodotDictionary();
            var imported = CharacterAsset.Load(definition, images, Field.PresentationHz, out compiled, prefix);
            if (imported != Error.Ok) { compiled.Dispose(); throw new ArgumentException("Cannot compile installed character bank: " + imported); }
            CharacterLaunches.Import(compiled, definition);
            Field.CharacterAssets.Add(compiled); _characterAssets.Add(bankKey, compiled);
        }
        return compiled;
    }

    /// <summary>The world map's Gear task of a party slot (tasks 4..6, 8008c364 -> 8008c28c): its actor draws the sprite bank of
    /// the slot character's Gear (the document's gear_assets, directory 0x24 file Gear + 0x11); a slot without a character
    /// or a Gear leaves the actor without a sprite. Its place, pose and visibility are the task's (WorldMapStep).</summary>
    private XenoPresentation BindMapGear(JsonElement command)
    {
        var args=command.GetProperty("args");
        foreach(var property in args.EnumerateObject())if(property.Name is not ("actor" or "slot"))throw new ArgumentException("Unbound map Gear argument: "+property.Name);
        if(command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext())throw new ArgumentException("A map Gear needs a prepared party slot.");
        string actor=args.GetProperty("actor").GetString()!;int slot=args.GetProperty("slot").GetInt32();
        if(!Field.Actors.ContainsKey(actor) || (uint)slot>=3)throw new ArgumentException("A map Gear needs an installed actor and a party slot.");
        var banks=new System.Collections.Generic.Dictionary<int,CharacterAsset>();foreach(var gear in Definition.GearAssets)banks.Add(gear.Key,LoadCharacterBank(actor,gear.Value,""));
        var field=Field;
        return new((XenoWorld world,in PresentationReceipt _) =>
        {
            field.Actors[actor].Visible=false;
            if(world.PartyRecord(slot) is not { } character || !banks.TryGetValue(character.Gear.Id,out var bank))return Error.Ok;
            return field.SetCharacter(actor,bank);
        });
    }

    /// <summary>Bind parked Gears and boarding to the pilot's canonical roster record.</summary>
    private XenoPresentation BindFieldGear(JsonElement command)
    {
        string type=command.GetProperty("type").GetString()!;var args=command.GetProperty("args");string actor=args.GetProperty("actor").GetString()!;
        foreach(var property in args.EnumerateObject())if(property.Name!="actor" && !(type is "actor.gear" or "actor.gear_signal" or "actor.disembark" && property.Name=="slot"))throw new ArgumentException("Unbound field Gear argument: "+property.Name);
        if(command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext())throw new ArgumentException("A field Gear needs a prepared party slot.");
        if(!Field.Actors.ContainsKey(actor))throw new ArgumentException("A field Gear needs an installed actor.");
        var field=Field;var gears=GearActors;var pilots=PartyActors;
        if(type=="actor.board")
        {
            return new((XenoWorld world,in PresentationReceipt _) =>
            {
                int identity=-1;foreach(var gear in gears)if(gear.Value==actor){identity=gear.Key;break;}
                if(identity<0)return Error.Ok;
                var character=world.Roster.Get(identity);if(character.Mounted)return Error.Ok;
                if(!pilots.TryGetValue(identity,out var pilot))return Error.DoesNotExist;
                var result=field.ExchangeCharacterBanks(pilot,actor);if(result!=Error.Ok)return result;
                var body=(ScriptEntityState)field.ActorPhysics[pilot];var parked=(ScriptEntityState)field.ActorPhysics[actor];
                body.Flags0=(body.Flags0&~0x1d00u)|0x200u;parked.Flags0&=~0x1800u;
                field.Actors[actor].Visible=false;character.Mounted=true;
                return Error.Ok;
            });
        }
        int slot=args.GetProperty("slot").GetInt32();if((uint)slot>=3)throw new ArgumentException("Invalid prepared Gear party slot.");
        if(type=="actor.disembark")return new((XenoWorld world,in PresentationReceipt _) =>
        {
            if(world.PartyRecord(slot) is not { Mounted: true } character)return Error.Ok;
            if(!pilots.TryGetValue(character.Id,out var pilot) || !gears.TryGetValue(character.Id,out var parked))return Error.DoesNotExist;
            var result=field.ExchangeCharacterBanks(pilot,parked);if(result!=Error.Ok)return result;
            var body=(ScriptEntityState)field.ActorPhysics[pilot];var gearBody=(ScriptEntityState)field.ActorPhysics[parked];
            body.Flags0=(body.Flags0&~0x1b00u)|0x400u;gearBody.Flags0&=~0x1801u;
            var position=field.Actors[pilot].Position;int layer=field.ActorWalkmeshes.GetValueOrDefault(pilot);
            result=field.SetActorPosition(parked,position);if(result!=Error.Ok)return result;field.ActorWalkmeshes[parked]=layer;
            field.ActorHeadings[parked]=field.ActorHeadings.GetValueOrDefault(pilot);field.Actors[parked].Visible=true;character.Mounted=false;
            world.Variables.Write(0x2a+slot*6,(_loop.FieldId&0xfff)|(layer<<14));
            world.Variables.Write(0x2c+slot*6,(int)MathF.Floor(position.X*64));world.Variables.Write(0x2e+slot*6,(int)MathF.Floor(position.Z*64));
            result=field.SetActorAnimation(parked,"animation.6");if(result!=Error.Ok)return result;
            return field.ReleaseActorAnimation(pilot);
        });
        if(type=="actor.gear_signal")return new((XenoWorld world,in PresentationReceipt _) =>
        {
            var entity=(ScriptEntityState)field.ActorPhysics[actor];string? target=pilots.TryGetValue(world.PartyIdentity(slot),out var partyActor)?partyActor:null;
            entity.QueryValue=0;entity.QueryTargetCoordinate=0;
            if(target==null)return Error.Ok;
            entity.QueryTargetCoordinate=int.Parse(target,CultureInfo.InvariantCulture);
            if(!field.SpriteStates.TryGetValue(target,out var sprite))return Error.Ok;
            if(byte.TryParse(sprite.LastMarker,NumberStyles.None,CultureInfo.InvariantCulture,out byte signal))entity.QueryValue=signal;
            if(entity.QueryValue!=1)sprite.LastMarker="";
            return Error.Ok;
        });
        var banks=new System.Collections.Generic.Dictionary<int,CharacterAsset>();foreach(var gear in Definition.GearAssets)banks.Add(gear.Key,LoadCharacterBank(actor,gear.Value,""));
        var footBanks=new CharacterAsset[11];for(int character=0;character<footBanks.Length;character++)footBanks[character]=LoadCharacterBank(actor,Definition.CharacterAssets[character],"");
        gears.EnsureCapacity(11);
        return new((XenoWorld world,in PresentationReceipt _) =>
        {
            GearSlotActors[slot]=actor;int selected=slot;
            var entity=(ScriptEntityState)field.ActorPhysics[actor];
            // A Gear actor for the guest's slot would index a twelfth character record the kernel does not hold.
            if(world.PartyIdentity(selected)==XenoWorld.FieldGuest)return Error.Unavailable;
            if(world.PartyRecord(selected) is not { } character || character.Gear.Id is <0 or 255){entity.Enabled=false;field.Actors[actor].Visible=false;return Error.Ok;}
            if(!banks.TryGetValue(character.Gear.Id,out var bank))return Error.DoesNotExist;
            // Native OP16 exchanges the loaded Gear with this standby body
            // when the pilot enters mounted. Keep the complementary drawing
            // here so later FE20/boarding exchanges preserve both forms.
            var result=field.SetCharacter(actor,character.Mounted?footBanks[character.Id]:bank);if(result!=Error.Ok)return result;
            gears[character.Id]=actor;entity.Character=character;entity.PartyIdentity=character.Id;entity.Flags0=(entity.Flags0&~0x300u)|0x20400u;entity.Flags4|=0xc00u;
            int packed=world.Variables.Read(0x2a+selected*6,false),layer=(packed>>14)&3;bool same=(packed&0x3fff)==(_loop.FieldId&0xfff);
            if(!same || layer>=field.WalkmeshLayers.Length)layer=0;
            var point=same?new Vector3(world.Variables.Read(0x2c+selected*6,true)/64f,0,world.Variables.Read(0x2e+selected*6,true)/64f):Vector3.Zero;
            result=field.SetActorPosition(actor,point);field.ActorWalkmeshes[actor]=layer;
            field.Actors[actor].Visible=same && !character.Mounted && character.Id!=7;return result;
        });
    }

}
