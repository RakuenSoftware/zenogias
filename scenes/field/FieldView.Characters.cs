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
        foreach (var property in args.EnumerateObject()) if (!(property.Name is "actor" or "asset" || type == "actor.sprite" && property.Name == "variant")) throw new ArgumentException("Unbound character asset argument: " + property.Name);
        if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A field character requires an installed bank identity.");
        string actor = args.GetProperty("actor").GetString()!; int asset = args.GetProperty("asset").GetInt32(); string identifier;
        if (!Field.Actors.ContainsKey(actor) || asset < 0) throw new ArgumentException("Invalid installed character actor or bank.");
        if (type == "actor.character")
        {
            if ((uint)asset>=11) throw new ArgumentException("Unbound party character bank: " + asset);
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
            if ((uint)_loop.FieldEntry>=Definition.Entries.Length) throw new ArgumentException("Invalid installed field entry.");
            var entry=Definition.Entries[_loop.FieldEntry];spawn=entry.Position;layerIndex=entry.Layer;
            if ((uint)layerIndex>=Field.WalkmeshLayers.Length) throw new ArgumentException("Invalid installed player spawn layer.");
        }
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
            var imported = CharacterAsset.Load(definition, images, Field.PresentationHz, out compiled, type == "actor.special_animation" ? "special." : "");
            if (imported != Error.Ok) { compiled.Dispose(); throw new ArgumentException("Cannot compile installed character bank: " + imported); }
            Field.CharacterAssets.Add(compiled); _characterAssets.Add(bankKey, compiled);
        }
        var field = Field; var partyActors = PartyActors; bool party = type == "actor.character";
        if (party) partyActors.EnsureCapacity(11);
        return new((XenoWorld world, in PresentationReceipt _) =>
        {
            bool controlled=party && world.Roster.Active.Count>0 && world.Roster.Active[0].Id==asset;
            var assigned = field.SetCharacter(actor, compiled); if (assigned != Error.Ok) return assigned;
            if (party)
            {
                partyActors[asset]=actor;
                if (field.ActorPhysics.TryGetValue(actor,out var body) && body is ScriptEntityState entity)
                {
                    entity.Character=world.Roster.Get(asset);
                    // OP16 preserves authored flags, assigns the on-foot movement
                    // class and enables collision for the party leader.
                    entity.Flags0=(entity.Flags0&~0x300u)|0x20400u;
                    if(controlled)entity.Flags0=(entity.Flags0&~0x80u)|0x4000u;
                    entity.Flags4=(entity.Flags4&~0x800u)|0x400u;
                }
            }
            if (!controlled) return Error.Ok;
            if(spawn.HasValue)assigned=field.SetActorPosition(actor,spawn.Value);
            int selected=spawn.HasValue?layerIndex:field.ActorWalkmeshes.GetValueOrDefault(actor);
            if((uint)selected>=field.WalkmeshLayers.Length)return Error.InvalidData;
            return assigned == Error.Ok ? field.AttachPlayer(actor, field.WalkmeshLayers[selected], selected,requireSurface:false) : assigned;
        });
    }
}
