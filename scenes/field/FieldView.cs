using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Wol.Engine;
using Wol.Engine.World;
using Wol.Engine.Display;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

/// <summary>Binds installed Xenogears assets to the shared renderer and event presentation.</summary>
public partial class FieldView : Node3D, IScenePresentation
{
    public FieldScene Field = null!;
    public FieldCompass? Compass { get; private set; }
    public WorldMapMinimap? Minimap { get; private set; }
    private readonly Dictionary<string, CharacterAsset> _characterAssets = new();
    public FieldDefinition Definition { get; protected set; } = null!;
    public readonly Dictionary<int, string> PartyActors = new();
    public readonly Dictionary<int, string> GearActors = new();
    public readonly string?[] GearSlotActors = new string?[3];
    private readonly Dictionary<string, int> _effectModelPackages = new();
    private TitleLoop _loop = null!;
    private XenogearsAssets _assets = null!;
    /// <summary>Installed palette rows the field's scripts fade (fe dd), when it has any.</summary>
    public XenoPaletteFades? PaletteFades { get; private set; }
    public XenoWalkLayers? WalkLayers { get; private set; }
    public XenoScreenPicture? ScreenPicture { get; private set; }
    public XenoTextureRegions? TextureRegions { get; private set; }
    /// <summary>Pictures composed from VRAM words at run time (texture copies that read each other, texture movies, mode-5 field change).</summary>
    public XenoVramPictures? Vram { get; private set; }
    public override void _Notification(int what)
    {
        if (what != NotificationPredelete) return;
        RetireTypedEvents();

    }
    public override void _Ready()
    {
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); Visible = false;
        bool battle = _loop.NativeBattle.HasValue; Variant identifier = battle ? _loop.NativeBattleKey : _loop.FieldId;
        if(!battle && _loop.FieldId==1024 && _loop.WorldMapConfiguration!=0)identifier=$"field.1024.{_loop.WorldMapConfiguration}";
        var content = _assets.FieldContent(identifier); if (content.Count == 0) { _loop.FieldFailed("Missing installed field " + _loop.FieldId); return; }
        // The world map draws from the installed disc files (terrain, walk surface, landmarks, pictures, entries, exits,
        // minimap); the converted document still supplies the party's sprites. The converted maps are all Disc 1.
        if (!battle && _loop.FieldId == 1024)
        {
            using var converted = content["document"].AsGodotDictionary(); content.Dispose();
            try { content = _assets.WorldMapContent(1, _loop.WorldMapConfiguration, converted); }
            catch (Exception error) when (error is InvalidOperationException or System.IO.IOException or System.IO.InvalidDataException or NotSupportedException) { _loop.FieldFailed("Cannot decode the world map from the installed discs: " + error.Message); return; }
        }
        using var _content = content;
        using var Document = content["document"].AsGodotDictionary(); using var Textures = content["textures"].AsGodotDictionary(); Definition=new(Document); Field = new FieldScene { AdditiveHighlightLimit = 4 }; AddChild(Field);
        var result = Field.LoadField(Document, Textures); if (result != Error.Ok) { _loop.FieldFailed("Cannot construct installed field: " + result); return; } Field.ControlEnabled = !battle;
        if (!battle) { if (Field.ScreenLayer==null) Field.CreateScreenLayer(); Compass=FieldCompass.Install(Field,Document,Textures); Minimap=WorldMapMinimap.Install(Field,Document,Textures,()=>ScriptEvents?.World); }
        PaletteFades = XenoPaletteFades.Load(Field, Document, Textures); WalkLayers = XenoWalkLayers.Load(Document);
        ScreenPicture = XenoScreenPicture.Load(Field, Document, Textures);
        TextureRegions = XenoTextureRegions.Load(Field, Document, Textures);
        Vram = XenoVramPictures.Load(Field, Document, Textures, _assets.FieldData(Document));
        if (!battle && (_loop.FieldId == 1 || _loop.FieldId is >= 5 and <= 14) && SetRoundedArchitecture(true) != Error.Ok) { _loop.FieldFailed("Cannot prepare rounded Lahan architecture."); return; }
        var lighting = Document.GetValueOrDefault("lighting", new GDictionary()).AsGodotDictionary();
        bool linearLighting = lighting.GetValueOrDefault("color_space", "").AsString() == "linear";
        if (lighting.TryGetValue("ambient", out var ambientValue))
        {
            Field.PrepareEnvironment(); using var ambient = ambientValue.AsGodotArray();
            if (Field.SetAmbientLight(new(ambient[0].AsSingle(), ambient[1].AsSingle(), ambient[2].AsSingle()), linearLighting) != Error.Ok) throw new InvalidOperationException("Invalid installed ambient light.");
        }
        foreach (var lightValue in lighting.GetValueOrDefault("lights", new GArray()).AsGodotArray())
        {
            using var light = lightValue.AsGodotDictionary(); string lightId = light["id"].ToString(); Field.PrepareDirectionalLight(lightId); Color? color = null; Vector3? direction = null;
            if (light.TryGetValue("color", out var colorValue)) { using var channels = colorValue.AsGodotArray(); color = new(channels[0].AsSingle(), channels[1].AsSingle(), channels[2].AsSingle()); }
            if (light.TryGetValue("direction", out var directionValue)) { using var axes = directionValue.AsGodotArray(); direction = new(axes[0].AsSingle(), axes[1].AsSingle(), axes[2].AsSingle()); }
            if (Field.SetDirectionalLight(lightId, color, direction, light.GetValueOrDefault("color_space", "").AsString() == "linear") != Error.Ok) throw new InvalidOperationException("Invalid installed directional light.");
        }
        if (battle)
        {
            if(Field.PrepareGeometryTint(Definition.EnvironmentModelCount)!=Error.Ok)throw new InvalidOperationException("Cannot prepare the original arena palette.");
            foreach (var value in Document.GetValueOrDefault("target_markers", new GArray()).AsGodotArray())
            {
                using var marker = value.AsGodotDictionary(); string markerActor = marker["actor"].AsString();
                var markerResult = Field.ApplyCharacterCue(new CharacterCue { Kind = CharacterCueKind.Visible, Actor = markerActor, Flag = false });
                using var sizingSource=System.Text.Json.JsonDocument.Parse(Json.Stringify(marker["screen_scale"]));
                var sizing=ModelScreenScale.Load(sizingSource.RootElement);
                if (markerResult == Error.Ok) markerResult = Field.SetModelScreenScale(markerActor,sizing);
                if (markerResult != Error.Ok) { _loop.FieldFailed("Cannot bind target marker: " + markerResult); return; }
            }
            Field.SetCameraScriptMode(true); Field.PrepareEnvironment();
            if (Field.SetAmbientLight(Colors.White,false)!=Error.Ok) throw new InvalidOperationException("Cannot configure battle ambient light.");
            // The loaded battle draw context uses GTE origin (160, 164),
            // after the boot context's (160, 180). Godot's offset is relative
            // to the 224-line viewport center, hence 164 - 112 = 52.
            Field.Camera.SetFrustum(224f * .05f / 512f, new Vector2(0, 52f * .05f / 512f), .05f, 2000);
            foreach (string component in new[] { "eye", "target" }) { var point = Document["camera"].AsGodotDictionary()[component].AsGodotArray(); Field.SnapCamera(component == "eye" ? CameraPart.Eye : CameraPart.Target, new(point[0].AsSingle(), point[1].AsSingle(), point[2].AsSingle())); }
            var pilotBodies=new HashSet<int>();
            foreach (var value in Document["combatants"].AsGodotArray())
            {
                var combatant = value.AsGodotDictionary(); string actor = combatant["id"].AsInt32().ToString(), rigId = combatant["rig"].ToString(); var rig = _assets.RigContent(rigId);
                if (rig == null || Field.PrepareRigBank(actor,rigId,rig.Scene,rig.Plans) != Error.Ok) { _loop.FieldFailed("Missing opening battle rig: " + rigId); return; }
                foreach (var plan in rig.Plans) if (Field.PrepareRigAnimation(actor,plan.Value,rigId) != Error.Ok) { _loop.FieldFailed("Invalid opening battle rig plan: " + rigId); return; }
                // A party slot the player fills carries one body per Gear it can hold (combatant "gear"); every one is a
                // bank of the slot actor and the live pilot's Gear is the one shown (the loader seats the packed party's
                // own Gear records, 801e54e0..801e55f8).
                if (combatant.TryGetValue("gear", out var bodyGear))
                {
                    var campaign=_loop.Campaign??throw new InvalidOperationException("A party slot with several Gear bodies needs the live campaign party.");
                    if (campaign.BattlePartyMember(combatant["id"].AsInt32()) is not { } pilot || pilot.Gear.Id!=bodyGear.AsInt32()) continue;
                    if (!pilotBodies.Add(combatant["id"].AsInt32())) throw new InvalidOperationException("Two installed bodies match one live party Gear.");
                }
                if (Field.ActivateRig(Field.RigBanks[(actor,rigId)])!=Error.Ok) throw new InvalidOperationException("Cannot activate installed combatant rig.");
                var idle = new RigAnimation { Clips = rig.Plans["0"].Clips, Loop = true };
                if (Field.PrepareRigAnimation(actor,idle) != Error.Ok || Field.PlayRigAnimation(actor,idle) != Error.Ok) { _loop.FieldFailed("Invalid opening battle stance: " + rigId); return; }
                Field.AimActor(actor, new(ActorAimKind.Actor, Target: combatant["target"].AsInt32().ToString()));
                // A detached Gear part stays hidden until its source copies its pose into it.
                if (combatant.TryGetValue("hidden", out var hidden) && hidden.AsBool() && Field.SetRigVisibility(actor,false) != Error.Ok) throw new InvalidOperationException("Cannot hide detached Gear part.");
            }
            foreach (var value in Document["combatants"].AsGodotArray())
            {
                using var combatant = value.AsGodotDictionary();
                if (combatant.ContainsKey("gear") && !pilotBodies.Contains(combatant["id"].AsInt32())) { _loop.FieldFailed("No installed Gear body for the live pilot of party slot " + combatant["id"].AsInt32()); return; }
            }
            foreach (var value in Document.GetValueOrDefault("characters", new GArray()).AsGodotArray())
            {
                var character = value.AsGodotDictionary(); string actor = character["id"].AsInt32().ToString(); string asset;
                if (character.ContainsKey("roster_slot"))
                {
                    var campaign=_loop.Campaign??throw new InvalidOperationException("Battle characters require the live campaign roster.");
                    if(campaign.BattlePartyMember(character["roster_slot"].AsInt32()) is not { } participant) {Field.ApplyCharacterCue(new CharacterCue {Kind=CharacterCueKind.Visible,Actor=actor,Flag=false});continue;}
                    string member=participant.Id.ToString(CultureInfo.InvariantCulture);
                    using var library = character["assets"].AsGodotDictionary();
                    if (!library.ContainsKey(member)) { _loop.FieldFailed("Missing installed character definition: " + member); return; }
                    asset = library[member].AsString();
                }
                else asset = character["asset"].AsString();
                if (!_characterAssets.TryGetValue(asset, out var compiled))
                {
                    using var sprite = _assets.CharacterContent(asset);
                    if (sprite.Count == 0) { _loop.FieldFailed("Missing installed battle character: " + asset); return; }
                    using var definition = sprite["definition"].AsGodotDictionary();
                    using var images = sprite["images"].AsGodotDictionary();
                    var loaded = CharacterAsset.Load(definition, images, Field.PresentationHz, out compiled);
                    if (loaded != Error.Ok) { compiled.Dispose(); _loop.FieldFailed($"Cannot compile character asset {asset}: {loaded}"); return; }
                    _characterAssets.Add(asset, compiled);
                }
                var binding = Field.SetCharacter(actor, compiled);
                if (binding != Error.Ok) { _loop.FieldFailed($"Cannot bind battle character {asset} to actor {actor}: {binding}"); return; }
                Field.SetActorFacing(actor, 0);
                if(Field.SetActorAnimation(actor,"animation.1",defaultForIdle:true)!=Error.Ok || Field.SetActorAnimation(actor,"animation.1")!=Error.Ok)throw new InvalidOperationException("Missing original battle idle animation.");
            }
            foreach (var value in Document.GetValueOrDefault("effect_actors", new GArray()).AsGodotArray())
            {
                using var particle = value.AsGodotDictionary();
                Field.Actors[particle["id"].AsInt32().ToString()].Hide();
                if (!particle.ContainsKey("effect_asset")) continue;
                string key = particle["effect_asset"].AsString(), actor = particle["id"].AsInt32().ToString();
                if (!_characterAssets.TryGetValue(key, out var compiled))
                {
                    using var sprite = _assets.CharacterContent(key);
                    if (sprite.Count == 0) { _loop.FieldFailed("Missing installed battle effect asset: " + key); return; }
                    using var definition = sprite["definition"].AsGodotDictionary();
                    using var images = sprite["images"].AsGodotDictionary();
                    var loaded = CharacterAsset.Load(definition, images, Field.PresentationHz, out compiled);
                    if (loaded != Error.Ok) { compiled.Dispose(); _loop.FieldFailed($"Cannot compile character asset {key}: {loaded}"); return; }
                    _characterAssets.Add(key, compiled);
                }
                var binding = Field.SetCharacter(actor, compiled);
                if (binding != Error.Ok) { _loop.FieldFailed($"Cannot bind battle effect {key} to actor {actor}: {binding}"); return; }
                Field.ApplyCharacterCue(new CharacterCue { Kind = CharacterCueKind.Retire, Actor = actor });
            }
        }
        Field.DialogueFont = _assets.FontAsset("dialogue")!;
        // Field talk test 8008237c: the player's X/Z (+22h/+2ah) inside the person's collision box widened by 10h (0.25)
        // on each side, the margin the action-button caller passes (80083c58; the other caller, 80084398, passes 0).
        Field.InteractionBoxMargin = 16/64f;
        Field.PresentationFailed += _loop.FieldFailed;
        foreach (var material in Field.Materials) material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        GetNode<DisplaySettings>("/root/DisplaySettings").ApplyGraphics(); _loop.FieldReady(this);
    }
    /// <summary>Xeno's architecture policy; the shared field owns display-mesh subdivision.</summary>
    public Error SetRoundedArchitecture(bool enabled)
    {
        if (_loop.NativeBattle != null) return Error.Unavailable;
        int[] architecture = _loop.FieldId switch
        {
            1 => [46,47,48,49,51,52,54,56,57,58,60],
            5 => [0,3,20], 6 => [0,4,12,14,15], 7 => [12,13,16], 8 => [6,8],
            9 => [12,13,14,19], 10 => [0,4,11], 11 => [8,9,15,17,18],
            12 => [0,10,15], 13 => [10,11,12,15], 14 => [16,17,18,19],
            _ => []
        };
        if (architecture.Length == 0) return Error.Unavailable;
        foreach (int model in architecture)
        {
            var result = Field.RoundModel(model, subdivisions: enabled ? 2 : 0, maxDisplacement: _loop.FieldId == 1 ? .35f : .12f, creaseAngleDegrees: 75);
            if (result != Error.Ok) return result;
        }
        for (int model=0;model<Field.ModelMeshes.Count;model++)
        {
            if (Array.IndexOf(architecture,model)>=0 || Field.ModelMeshes[model].GetBlendShapeCount()!=0) continue;
            if (_loop.FieldId==1 && model is 71 or 72 or 74) continue; // Terrain, distant backdrop and hidden transition plane.
            var size=Field.ModelMeshes[model].GetAabb().Size;
            if(size.Y<.001f && Math.Max(size.X,size.Z)>2)continue; // Authored floor footprints stay exact.
            var result=Field.RoundModel(model,subdivisions:enabled?3:0,strength:0,roundCircles:true);
            if(result!=Error.Ok){GD.PushError($"Circular model {model} in field {_loop.FieldId}: {result}");return result;}
        }
        return Error.Ok;
    }
    public async Task PrepareForPresentation()
    {
        if (Field == null || _loop.Failure != "" || _loop.FieldView != this) return; bool paused = _loop.Paused, processing = Field.IsPhysicsProcessing(); _loop.Paused = true; Field.SetPhysicsProcess(false); Field.CommitPresentationFrame(); _loop.PresentationPrepared = true; Visible = true;
        var prepared = await Field.PrepareSpriteMaterials(Definition.EffectSpriteActors);
        if (!IsInstanceValid(this) || !IsInstanceValid(Field) || _loop.FieldView != this) return;
        if (prepared != Error.Ok) { _loop.FieldFailed("Sprite material preparation: " + prepared); return; }
        if (DisplayServer.GetName() == "headless") await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Field.ResetPhysicsInterpolation(); Field.SetPhysicsProcess(processing); _loop.Paused = paused;
    }
    public override void _UnhandledInput(InputEvent @event)
    {
        if (_loop.Paused || Encounter!=null) return;
        // Retail 80074754 masks the field's pad words (opcode d5), so talking, dialogue advance (0x20) and choice
        // movement (0x1000 / 0x4000) stop with their buttons. Battles read the pad outside that mask.
        int enabled=ScriptState?.Input.EnabledMask??0xffff;
        if (@event.IsActionPressed("ui_accept") && (enabled&0x20)==0 || @event.IsActionPressed("ui_up") && (enabled&0x1000)==0 || @event.IsActionPressed("ui_down") && (enabled&0x4000)==0) return;
        if (@event.IsActionPressed("ui_accept")) { if (Field.Dialogues.Count == 0) Field.RequestInteraction(); else Field.AdvanceDialogue(); GetViewport().SetInputAsHandled(); }
        else if (Field.Dialogues.Count > 0 && (@event.IsActionPressed("ui_up") || @event.IsActionPressed("ui_down"))) { Field.SelectDialogue(@event.IsActionPressed("ui_up") ? -1 : 1); GetViewport().SetInputAsHandled(); }
    }
}
