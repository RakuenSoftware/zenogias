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
    private static readonly Variant FieldCommandKey_args = "args", FieldCommandKey_actor = "actor", FieldCommandKey_type = "type";
    public FieldScene Field = null!;
    public GDictionary Document = new(), Textures = new(), RigPlans = new();
    public readonly Dictionary<int, string> PartyActors = new();
    private readonly Dictionary<string, int> _effectModelPackages = new();
    private GDictionary _battleInterface = new(), _battleResultInterface = new();
    private readonly Dictionary<string, Texture2D> _battleInterfaceImages = new();
    private TitleLoop _loop = null!;
    private XenogearsAssets _assets = null!;
    public override void _Ready()
    {
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); Visible = false;
        bool battle = _loop.BattleRequest.Count > 0; Variant identifier = battle ? $"battle.{_loop.FieldId}.{_loop.BattleRequest["asset"].AsInt32()}" : _loop.FieldId;
        var content = _assets.FieldContent(identifier); if (content.Count == 0) { _loop.FieldFailed("Missing installed field " + _loop.FieldId); return; }
        Document = content["document"].AsGodotDictionary(); Textures = content["textures"].AsGodotDictionary(); Field = new FieldScene(); AddChild(Field);
        var result = Field.LoadField(Document, Textures); if (result != Error.Ok) { _loop.FieldFailed("Cannot construct installed field: " + result); return; } Field.ControlEnabled = !battle;
        var lighting = Document.GetValueOrDefault("lighting", new GDictionary()).AsGodotDictionary();
        if (lighting.ContainsKey("ambient")) Field.PresentCommand(new() { ["type"] = "environment.ambient", ["args"] = new GDictionary { ["color"] = lighting["ambient"], ["color_space"] = lighting.GetValueOrDefault("color_space", "") } });
        foreach (var light in lighting.GetValueOrDefault("lights", new GArray()).AsGodotArray()) Field.PresentCommand(new() { ["type"] = "lighting.directional", ["args"] = light });
        if (battle)
        {
            foreach (var value in Document.GetValueOrDefault("target_markers", new GArray()).AsGodotArray())
            {
                using var marker = value.AsGodotDictionary(); string markerActor = marker["actor"].AsString();
                var markerResult = Field.PresentCommand(new() { ["type"] = "actor.visible", ["args"] = new GDictionary { ["actor"] = markerActor, ["visible"] = false } });
                using var sizing = marker["screen_scale"].AsGodotDictionary().Duplicate(true); sizing["actor"] = markerActor;
                if (markerResult == Error.Ok) markerResult = Field.PresentCommand(new() { ["type"] = "actor.model_screen_scale", ["args"] = sizing });
                if (markerResult != Error.Ok) { _loop.FieldFailed("Cannot bind target marker: " + markerResult); return; }
            }
            Field.PresentCommand(new() { ["type"] = "camera.script", ["args"] = new GDictionary { ["enabled"] = true } }); Field.PresentCommand(new() { ["type"] = "environment.ambient", ["args"] = new GDictionary { ["color"] = new GArray { 1, 1, 1 } } });
            // The loaded battle draw context uses GTE origin (160, 164),
            // after the boot context's (160, 180). Godot's offset is relative
            // to the 224-line viewport center, hence 164 - 112 = 52.
            Field.Camera.SetFrustum(224f * .05f / 512f, new Vector2(0, 52f * .05f / 512f), .05f, 2000);
            foreach (string component in new[] { "eye", "target" }) { var point = Document["camera"].AsGodotDictionary()[component].AsGodotArray(); Field.PresentCommand(new() { ["type"] = "camera.snap", ["args"] = new GDictionary { ["component"] = component, ["destination"] = new GDictionary { ["x"] = point[0], ["y"] = point[1], ["z"] = point[2] } } }); }
            foreach (var value in Document["combatants"].AsGodotArray())
            {
                var combatant = value.AsGodotDictionary(); string actor = combatant["id"].AsInt32().ToString(); var rig = _assets.RigContent(combatant["rig"]);
                if (rig.Count == 0 || Field.SetRig(actor, (Node3D)rig["scene"].AsGodotObject()) != Error.Ok) { _loop.FieldFailed("Missing opening battle rig: " + combatant["rig"]); return; }
                Field.PresentCommand(new() { ["type"] = "rig.animation", ["args"] = new GDictionary { ["actor"] = actor, ["clips"] = rig["plans"].AsGodotDictionary()["0"].AsGodotDictionary()["clips"], ["loop"] = true } });
                Field.PresentCommand(new() { ["type"] = "actor.face_actor", ["args"] = new GDictionary { ["actor"] = actor, ["target"] = combatant["target"].AsInt32().ToString() } });
            }
            foreach (var value in Document.GetValueOrDefault("characters", new GArray()).AsGodotArray())
            {
                var character = value.AsGodotDictionary(); string actor = character["id"].AsInt32().ToString(); string asset;
                if (character.ContainsKey("roster_slot"))
                {
                    using var members = _loop.FieldWorld.GetValueOrDefault("party", new GArray()).AsGodotArray(); int slot = character["roster_slot"].AsInt32();
                    if (slot >= members.Count) { Field.PresentCommand(new() { ["type"] = "actor.visible", ["args"] = new GDictionary { ["actor"] = actor, ["visible"] = false } }); continue; }
                    string member = members[slot].AsInt64().ToString(CultureInfo.InvariantCulture);
                    using var library = character["assets"].AsGodotDictionary();
                    if (!library.ContainsKey(member)) { _loop.FieldFailed("Missing installed character definition: " + member); return; }
                    asset = library[member].AsString();
                }
                else asset = character["asset"].AsString();
                var sprite = _assets.CharacterContent(asset);
                if (sprite.Count == 0) { _loop.FieldFailed("Missing installed battle character: " + asset); return; }
                var binding = Field.SetCharacter(actor, sprite["definition"].AsGodotDictionary(), sprite["images"].AsGodotDictionary());
                if (binding != Error.Ok) { _loop.FieldFailed($"Cannot bind battle character {asset} to actor {actor}: {binding}"); return; }
                Field.PresentCommand(new() { ["type"] = "actor.face", ["args"] = new GDictionary { ["actor"] = actor, ["radians"] = 0 } }); Field.PresentCommand(new() { ["type"] = "actor.animation", ["args"] = new GDictionary { ["actor"] = actor, ["animation"] = 1 } });
            }
            var effects = new GDictionary(); foreach (var value in Document.GetValueOrDefault("effect_actors", new GArray()).AsGodotArray())
            {
                var particle = value.AsGodotDictionary(); string key = particle["effect_asset"].AsString(), actor = particle["id"].AsInt32().ToString(); if (!effects.ContainsKey(key)) effects[key] = _assets.CharacterContent(key); var sprite = effects[key].AsGodotDictionary();
                if (sprite.Count == 0) { _loop.FieldFailed("Missing installed battle effect asset: " + key); return; }
                var binding = Field.SetCharacter(actor, sprite["definition"].AsGodotDictionary(), sprite["images"].AsGodotDictionary());
                if (binding != Error.Ok) { _loop.FieldFailed($"Cannot bind battle effect {key} to actor {actor}: {binding}"); return; }
                Field.PresentCommand(new() { ["type"] = "actor.visible", ["args"] = new GDictionary { ["actor"] = actor, ["visible"] = false } });
            }
        }
        Field.DialogueFont = _assets.FontAsset("dialogue")!;
        if (Document.ContainsKey("shadow")) { var shadow = Document["shadow"].AsGodotDictionary(); var size = shadow["size"].AsGodotArray(); Field.ShadowTexture = (Texture2D)Textures[shadow["texture"]].AsGodotObject(); Field.ShadowSize = new Vector2(size[0].AsSingle(), size[1].AsSingle()); }
        foreach (var pair in Document.GetValueOrDefault("particle_shapes", new GDictionary()).AsGodotDictionary()) { var shape = pair.Value.AsGodotDictionary().Duplicate(true); shape["texture"] = Textures[shape["texture"]]; Field.ParticleShapes[pair.Key.AsString()] = shape; }
        foreach (var value in Document.GetValueOrDefault("ambient_particles", new GArray()).AsGodotArray())
        {
            var emitter = value.AsGodotDictionary(); Field.PresentCommand(new() { ["type"] = "particles.reset", ["args"] = new GDictionary { ["actor"] = emitter["actor"], ["attachment"] = emitter["actor"] } });
            Field.PresentCommand(new() { ["type"] = "particles.bank", ["args"] = new GDictionary { ["bank"] = 0, ["count"] = emitter["count"], ["values"] = new GArray { emitter["delay"], emitter["emission_ticks"] } } });
            Field.PresentCommand(new() { ["type"] = "particles.parameters", ["args"] = emitter }); Field.PresentCommand(new() { ["type"] = "particles.start", ["args"] = new GDictionary { ["actor"] = emitter["actor"] } });
        }
        Field.CommandCompleted += _loop.FieldCommandCompleted; Field.PresentationFailed += _loop.FieldFailed;
        foreach (var material in Field.Materials) material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        GetNode<DisplaySettings>("/root/DisplaySettings").ApplyGraphics(); _loop.FieldReady(this);
    }
    public async Task PrepareForPresentation()
    {
        if (Field == null || _loop.Failure != "" || _loop.FieldView != this) return; bool paused = _loop.Paused, processing = Field.IsPhysicsProcessing(); _loop.Paused = true; Field.SetPhysicsProcess(false); Field.AdvancePresentation(); _loop.PresentationPrepared = true; Visible = true;
        var warm = new List<(string Actor, Vector3 Position, bool Visible)>();
        if (DisplayServer.GetName() != "headless") foreach (var value in Document.GetValueOrDefault("effect_actors", new GArray()).AsGodotArray())
        {
            string actor = value.AsGodotDictionary()["id"].AsInt32().ToString(); var node = Field.Actors[actor]; warm.Add((actor, node.Position, node.Visible)); node.Position = Field.CameraTarget; node.Visible = true;
            Field.PresentCommand(new() { ["type"] = "sprite.style", ["args"] = new GDictionary { ["actor"] = actor, ["blend"] = "add", ["color"] = new GArray { 0, 0, 0, 0 } } });
        }
        if (DisplayServer.GetName() != "headless") { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); } else await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!IsInstanceValid(this) || !IsInstanceValid(Field) || _loop.FieldView != this) return;
        foreach (var particle in warm) { Field.Actors[particle.Actor].Position = particle.Position; Field.Actors[particle.Actor].Visible = particle.Visible; Field.PresentCommand(new() { ["type"] = "sprite.style", ["args"] = new GDictionary { ["actor"] = particle.Actor, ["color"] = new GArray { 1, 1, 1, 1 } } }); }
        Field.ResetPhysicsInterpolation(); Field.SetPhysicsProcess(processing); _loop.Paused = paused;
    }
    public Error PresentCommand(GDictionary command)
    {
        using var args = new Godot.Collections.Dictionary<Variant, GDictionary>(command)[FieldCommandKey_args];
        string actor = new Godot.Collections.Dictionary<Variant, string>(args).GetValueOrDefault(FieldCommandKey_actor, ""), type = new Godot.Collections.Dictionary<Variant, string>(command)[FieldCommandKey_type];
        switch (type)
        {
            case "battle.result_notice":
            case "battle.result_progression":
            case "battle.result_rewards":
            case "battle.result_summary":
            case "battle.attack_name":
            case "battle.items_menu":
            case "battle.menu":
            case "battle.damage_display":
            {
                bool resultSummary = type == "battle.result_summary", resultRewards = type == "battle.result_rewards", resultProgress = type == "battle.result_progression", resultNotice = type == "battle.result_notice", resultUi = resultSummary || resultRewards || resultProgress || resultNotice;
                var ui = resultUi ? _battleResultInterface : _battleInterface;
                if (ui.Count == 0)
                {
                    string key = Document.GetValueOrDefault(resultUi ? "result_interface" : "interface", resultUi ? "battle.result_interface" : "battle.interface").AsString(), path = _assets.ResolvedAssets.GetValueOrDefault(key, "").AsString(); if (path == "") return Error.FileMissingDependencies;
                    var parsed = Json.ParseString(FileAccess.GetFileAsString(path)); if (parsed.VariantType != Variant.Type.Dictionary || parsed.AsGodotDictionary().GetValueOrDefault("glyphs").VariantType != Variant.Type.Dictionary) return Error.FileCorrupt; ui = parsed.AsGodotDictionary(); if (resultUi) _battleResultInterface = ui; else _battleInterface = ui;
                }
                if (type == "battle.attack_name")
                {
                    foreach (string name in new[] { "slot", "name" })
                    {
                        var value = args.GetValueOrDefault(name); if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble())) return Error.InvalidData;
                    }
                    if (args["slot"].AsDouble() < 1 || args["slot"].AsDouble() > 8 || args["name"].AsDouble() < 0 || args["name"].AsDouble() > 255) return Error.InvalidData;
                    int slot = args["slot"].AsInt32();
                    string key = "battle.attack_name." + slot;
                    if (args.GetValueOrDefault("visible", true).VariantType != Variant.Type.Bool) return Error.InvalidData;
                    if (!args.GetValueOrDefault("visible", true).AsBool()) return Field.PresentCommand(new() { ["type"] = "screen.quads.close", ["args"] = new GDictionary { ["key"] = key } });
                    using var names = _battleInterface.GetValueOrDefault("names", new GDictionary()).AsGodotDictionary(); string identifier = args["name"].AsInt32().ToString(CultureInfo.InvariantCulture);
                    if (!names.ContainsKey(identifier)) return Error.FileMissingDependencies;
                    using var label = names[identifier].AsGodotDictionary(); string textureKey = label["texture"].AsString();
                    if (!_battleInterfaceImages.TryGetValue(textureKey, out var texture))
                    {
                        string path = _assets.ResolvedAssets.GetValueOrDefault(textureKey, "").AsString(); if (path == "") return Error.FileMissingDependencies;
                        using var image = Image.LoadFromFile(path); if (image == null) return Error.FileCorrupt; texture = ImageTexture.CreateFromImage(image); _battleInterfaceImages[textureKey] = texture;
                    }
                    using var size = label["size"].AsGodotArray();
                    return Field.PresentCommand(new() { ["type"] = "screen.quads.show", ["args"] = new GDictionary { ["key"] = key, ["screen_position"] = new GArray { 154 - size[0].AsInt32() / 2, 202 }, ["quads"] = new GArray { new GDictionary { ["texture"] = texture, ["offset"] = new GArray { 0, 0 }, ["size"] = size } } } });
                }
                var layout = new List<(int Glyph, int X, int Y, Color Tint)>();
                bool menu = type == "battle.menu", itemsMenu = type == "battle.items_menu";
                var rasterLabels = new List<(string Name, int X, int Y)>(); var glyphSizes = new Dictionary<int, Vector2>();
                var windows = itemsMenu ? new[] { (32, 88, 280, 120), (16, 44, 296, 40) } : resultProgress || resultNotice ? new[] { (40, 120, 232, 88) } : resultRewards ? new[] { (24, 24, 144, 160), (176, 56, 112, 56) } : System.Array.Empty<(int, int, int, int)>();
                List<(string Texture, int X, int Y, int Width)>? progressBars = null;
                if (itemsMenu)
                {
                    foreach (string name in new[] { "cursor", "scroll", "pointer" })
                    {
                        var value = args.GetValueOrDefault(name); int maximum = name == "cursor" ? 15 : name == "scroll" ? 16 : 4;
                        if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble()) || value.AsDouble() < 0 || value.AsDouble() > maximum) return Error.InvalidData;
                    }
                    if (args.GetValueOrDefault("order").VariantType != Variant.Type.Array || args.GetValueOrDefault("quantities").VariantType != Variant.Type.Dictionary || ui.GetValueOrDefault("items").VariantType != Variant.Type.Dictionary) return Error.InvalidData;
                    using var order = args["order"].AsGodotArray(); using var quantities = args["quantities"].AsGodotDictionary(); using var names = ui["names"].AsGodotDictionary();
                    if (order.Count != 48) return Error.InvalidData;
                    foreach (var value in order)
                    {
                        if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble()) || value.AsDouble() < 0 || value.AsDouble() > 47) return Error.InvalidData;
                        if (value.AsInt32() == 0) continue;
                        var quantity = quantities.GetValueOrDefault(value.AsInt32().ToString(CultureInfo.InvariantCulture));
                        if (quantity.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(quantity.AsDouble()) || quantity.AsDouble() != Math.Truncate(quantity.AsDouble()) || quantity.AsDouble() < 0 || quantity.AsDouble() > 99) return Error.InvalidData;
                    }
                    int cursor = args["cursor"].AsInt32(), scroll = args["scroll"].AsInt32();
                    // Retail 8009093c displays two 96-pixel name strips and
                    // two 16-pixel quantity strips, with eight 13-pixel rows.
                    for (int cell = 0; cell < 16; cell++)
                    {
                        int item = order[2 * scroll + cell].AsInt32(); if (item == 0) continue;
                        string identifier = "item.name." + item.ToString(CultureInfo.InvariantCulture); if (!names.ContainsKey(identifier)) return Error.FileMissingDependencies;
                        int x = 48 + 132 * (cell & 1), y = 96 + 13 * (cell / 2), quantity = quantities[item.ToString(CultureInfo.InvariantCulture)].AsInt32();
                        rasterLabels.Add((identifier, x, y));
                        if (quantity >= 10) rasterLabels.Add(("item.label." + (quantity / 10).ToString(CultureInfo.InvariantCulture), x + 104, y));
                        rasterLabels.Add(("item.label." + (quantity % 10).ToString(CultureInfo.InvariantCulture), x + 112, y));
                    }
                    int selected = order[2 * scroll + cursor].AsInt32();
                    if (selected != 0)
                    {
                        string item = selected.ToString(CultureInfo.InvariantCulture); int quantity = quantities[item].AsInt32();
                        rasterLabels.Add(("item.name." + item, 24, 51));
                        if (quantity >= 10) rasterLabels.Add(("item.label." + (quantity / 10).ToString(CultureInfo.InvariantCulture), 132, 51));
                        rasterLabels.Add(("item.label." + (quantity % 10).ToString(CultureInfo.InvariantCulture), 140, 51));
                        string description = "item.description." + item; if (names.ContainsKey(description)) rasterLabels.Add((description, 48, 66));
                        using var descriptors = ui["items"].AsGodotDictionary()["descriptors"].AsGodotArray(); int descriptor = descriptors[selected].AsInt32();
                        rasterLabels.Add(("item.label." + ((descriptor & 0x4000) != 0 ? 19 : (descriptor & 0x1000) != 0 ? 17 : 18), 168, 51));
                        int mode = descriptor & 15; if (mode > 2) return Error.InvalidData;
                        rasterLabels.Add(("item.label." + (mode == 0 ? 22 : mode == 1 ? 23 : 31), 208, 51));
                    }
                    layout.Add((0xe0 + args["pointer"].AsInt32(), 42 + 130 * (cursor & 1), 99 + 13 * (cursor / 2), Colors.White));
                    for (int index = 0; index < 9; index++) layout.Add((0x66, 32, 100 + 8 * index + 2 * scroll, Colors.White));
                }
                else if (resultNotice)
                {
                    foreach (string name in new[] { "slot", "character", "kind", "ability" })
                    {
                        var number = args.GetValueOrDefault(name); int maximum = name == "slot" ? 2 : name == "character" ? 10 : name == "kind" ? 1 : 15;
                        if (number.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(number.AsDouble()) || number.AsDouble() != Math.Truncate(number.AsDouble()) || number.AsDouble() < 0 || number.AsDouble() > maximum) return Error.InvalidData;
                    }
                    string identifier = $"ability.{args["kind"].AsInt32()}.{args["character"].AsInt32()}.{args["ability"].AsInt32()}";
                    using var names = ui["names"].AsGodotDictionary(); if (!names.ContainsKey(identifier) || !names.ContainsKey("heading.learned")) return Error.FileMissingDependencies;
                    using var label = names[identifier].AsGodotDictionary(); int width = label["size"].AsGodotArray()[0].AsInt32();
                    rasterLabels.Add((identifier, 82, 156)); rasterLabels.Add(("heading.learned", 90 + width, 156));
                }
                else if (resultProgress)
                {
                    foreach (string name in new[] { "slot", "character" }) { var number = args.GetValueOrDefault(name); if (number.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(number.AsDouble()) || number.AsDouble() != Math.Truncate(number.AsDouble()) || number.AsDouble() < 0 || number.AsDouble() > (name == "slot" ? 2 : 10)) return Error.InvalidData; }
                    if (args.GetValueOrDefault("before").VariantType != Variant.Type.Dictionary || args.GetValueOrDefault("after").VariantType != Variant.Type.Dictionary) return Error.InvalidData;
                    using var before = args["before"].AsGodotDictionary(); using var after = args["after"].AsGodotDictionary();
                    string[] stats = { "attack", "hit", "defence", "evade", "ether", "ether_defence", "agility" }; int maximum = 0;
                    foreach (var values in new[] { before, after }) foreach (string stat in new[] { "attack", "hit", "defence", "evade", "ether", "ether_defence", "agility", "max_hp", "max_ep" })
                    {
                        var number = values.GetValueOrDefault(stat); if (number.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(number.AsDouble()) || number.AsDouble() != Math.Truncate(number.AsDouble()) || number.AsDouble() < 0 || number.AsDouble() > (stat == "max_hp" ? 999 : 255)) return Error.InvalidData;
                        if (stat is not ("max_hp" or "max_ep")) maximum = Math.Max(maximum, number.AsInt32());
                    }
                    foreach (var value in ui["progress_labels"].AsGodotArray())
                    {
                        using var label = value.AsGodotDictionary(); using var position = label["position"].AsGodotArray(); using var color = label["color"].AsGodotArray(); layout.Add((label["glyph"].AsInt32(), position[0].AsInt32(), position[1].AsInt32(), new Color(color[0].AsSingle(), color[1].AsSingle(), color[2].AsSingle(), color[3].AsSingle())));
                    }
                    progressBars = new();
                    for (int row = 0; row < 9; row++)
                    {
                        string stat = row == 0 ? "max_hp" : row == 1 ? "max_ep" : stats[row - 2]; int y = 128 + row * 8, prior = before[stat].AsInt32(), updated = after[stat].AsInt32(), delta = updated - prior;
                        string digits = prior.ToString(CultureInfo.InvariantCulture); int x = 200 - 8 * (digits.Length - 1);
                        foreach (char digit in digits) { layout.Add((digit - '0', x, y, Colors.White)); x += 8; }
                        if (delta != 0)
                        {
                            var color = row >= 2 && delta < 0 ? new Color(.5f, .5f, 1, 1) : new Color(1, .5f, .5f, 1); layout.Add((delta > 0 ? 0xe3 : 0xe5, 216, y, color)); x = 224;
                            foreach (char digit in Math.Abs(delta).ToString(CultureInfo.InvariantCulture)) { layout.Add((digit - '0', x, y, color)); x += 8; }
                        }
                        if (row < 2 || maximum == 0) continue;
                        int priorWidth = (prior * 100 / maximum) * 64 / 100, deltaWidth = (Math.Abs(delta) * 100 / maximum) * 64 / 100;
                        // Delta is in front of the old-value bar after the
                        // retail ordering-table reversal below.
                        if (deltaWidth > 0) progressBars.Add((ui["progress_bars"].AsGodotDictionary()[delta > 0 ? "2" : "3"].AsString(), 120 + priorWidth - (delta < 0 ? deltaWidth : 0), y + 2, deltaWidth));
                        if (priorWidth > 0) progressBars.Add((ui["progress_bars"].AsGodotDictionary()["0"].AsString(), 120, y + 2, priorWidth));
                    }
                }
                else if (resultRewards)
                {
                    foreach (string name in new[] { "gold", "total_gold" })
                    {
                        var number = args.GetValueOrDefault(name); if (number.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(number.AsDouble()) || number.AsDouble() != Math.Truncate(number.AsDouble()) || number.AsDouble() < 0 || number.AsDouble() > uint.MaxValue) return Error.InvalidData;
                    }
                    if (args.GetValueOrDefault("order").VariantType != Variant.Type.Array || args.GetValueOrDefault("rows").VariantType != Variant.Type.Dictionary) return Error.InvalidData;
                    using var order = args["order"].AsGodotArray(); using var rows = args["rows"].AsGodotDictionary(); if (order.Count > 8) return Error.InvalidData;
                    for (int index = 0; index < order.Count; index++)
                    {
                        var item = order[index]; if (item.VariantType is not (Variant.Type.Int or Variant.Type.Float) || item.AsDouble() != Math.Truncate(item.AsDouble()) || item.AsDouble() < 1 || item.AsDouble() > 1279 || (item.AsInt32() & 255) == 0) return Error.InvalidData;
                        string identifier = item.AsInt32().ToString(CultureInfo.InvariantCulture); var quantity = rows.GetValueOrDefault(identifier);
                        if (quantity.VariantType is not (Variant.Type.Int or Variant.Type.Float) || quantity.AsDouble() != Math.Truncate(quantity.AsDouble()) || quantity.AsDouble() < 1 || quantity.AsDouble() > 8) return Error.InvalidData;
                        using var names = ui["names"].AsGodotDictionary(); if (names.ContainsKey(identifier)) rasterLabels.Add((identifier, 44, 48 + 16 * index));
                        rasterLabels.Add(("quantity." + quantity.AsInt32().ToString(CultureInfo.InvariantCulture), 148, 48 + 16 * index));
                    }
                    foreach (var item in ui["reward_headings"].AsGodotArray()) { using var label = item.AsGodotDictionary(); using var position = label["position"].AsGodotArray(); rasterLabels.Add((label["name"].AsString(), position[0].AsInt32(), position[1].AsInt32())); }
                    foreach (var number in new[] { ("gold", 80), ("total_gold", 96) })
                    {
                        string digits = args[number.Item1].AsInt64().ToString(CultureInfo.InvariantCulture); int x = 256 - 8 * (digits.Length - 1);
                        foreach (char digit in digits) { layout.Add((digit - '0', x, number.Item2, Colors.White)); x += 8; }
                        layout.Add((16, 272, number.Item2, Colors.White));
                    }
                    int totalX = 184; foreach (int glyph in new[] { 29, 24, 29, 10, 21 }) { layout.Add((glyph, totalX, 88, Colors.White)); totalX += 8; }
                }
                else if (resultSummary)
                {
                    foreach (string name in new[] { "slot", "character", "hp", "max_hp", "ep", "max_ep", "level", "physical_exp", "gain" })
                    {
                        var number = args.GetValueOrDefault(name); if (number.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(number.AsDouble()) || number.AsDouble() != Math.Truncate(number.AsDouble()) || number.AsDouble() < 0 || number.AsDouble() > uint.MaxValue) return Error.InvalidData;
                    }
                    int slot = args["slot"].AsInt32(); if (slot > 2 || args["character"].AsInt32() > 10) return Error.InvalidData;
                    foreach (var item in ui["summary_labels"].AsGodotArray())
                    {
                        using var label = item.AsGodotDictionary(); using var position = label["position"].AsGodotArray(); layout.Add((label["glyph"].AsInt32(), position[0].AsInt32(), position[1].AsInt32() + 32 * slot, Colors.White));
                    }
                    foreach (var number in new[] { ("hp", 88, 32), ("max_hp", 120, 32), ("ep", 88, 40), ("max_ep", 120, 40), ("level", 160, 32), ("physical_exp", 232, 32), ("gain", 296, 32) })
                    {
                        string digits = args[number.Item1].AsInt64().ToString(CultureInfo.InvariantCulture); int x = number.Item2 - 8 * (digits.Length - 1);
                        foreach (char digit in digits) { layout.Add((digit - '0', x, number.Item3 + 32 * slot, Colors.White)); x += 8; }
                    }
                }
                else if (menu)
                {
                    foreach (string name in new[] { "menu", "disabled" }) { var value = args.GetValueOrDefault(name); if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble())) return Error.InvalidData; }
                    if (args["menu"].AsDouble() < 0 || args["menu"].AsDouble() >= 26 || args["disabled"].AsDouble() < 0 || args["disabled"].AsDouble() > 65535 || args.GetValueOrDefault("mapping").VariantType != Variant.Type.Array) return Error.InvalidData;
                    using var mapping = args["mapping"].AsGodotArray(); if (mapping.Count != 28) return Error.InvalidData;
                    foreach (var value in mapping) if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble()) || value.AsDouble() < 0 || value.AsDouble() > 255) return Error.InvalidData;
                    if (_battleInterface.GetValueOrDefault("menus").VariantType != Variant.Type.Dictionary) return Error.FileCorrupt;
                    using var menus = _battleInterface["menus"].AsGodotDictionary(); using var state = menus["states"].AsGodotArray()[args["menu"].AsInt32()].AsGodotDictionary();
                    for (int batch = 0; batch < 2; batch++)
                    {
                        if (state["batches"].AsGodotArray()[batch].AsInt32() == 255) break;
                        string index = state["layouts"].AsGodotArray()[batch].AsInt32().ToString(CultureInfo.InvariantCulture);
                        foreach (var item in menus["layouts"].AsGodotDictionary()[index].AsGodotArray())
                        {
                            using var row = item.AsGodotDictionary(); int glyph = row["glyph"].AsInt32(), flags = row["flags"].AsInt32();
                            if (glyph >= 0x4000) { glyph = mapping[glyph & 255].AsInt32(); if (glyph == 255) continue; }
                            int shade = (flags & 255) / 2;
                            if (flags > 0x1fff) shade = (args["disabled"].AsInt32() & (0x8000 >> (flags & 15))) != 0 ? 0x10 : (flags & 0xf0) / 2;
                            float brightness = shade == 0 ? 1 : shade / 128f;
                            using var position = row["position"].AsGodotArray(); layout.Add((glyph, position[0].AsInt32(), position[1].AsInt32(), new Color(brightness, brightness, brightness, 1)));
                        }
                    }
                }
                else
                {
                foreach (string name in new[] { "amount", "type" }) { var value = args.GetValueOrDefault(name); if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble())) return Error.InvalidData; }
                if (args["amount"].AsDouble() < 0 || args["amount"].AsDouble() >= 65535 || args["type"].AsDouble() < 0 || args["type"].AsDouble() > 11) return Error.InvalidData; int amount = args["amount"].AsInt32(), kind = args["type"].AsInt32();
                if (kind == 4) layout.Add((0x7c, -20, -16, Colors.White));
                else
                {
                    string digits = amount.ToString(CultureInfo.InvariantCulture); int x = -4 * digits.Length;
                    if (kind is 1 or 3) { layout.Add((0x80, x, -16, Colors.White)); x += 32; }
                    else if (kind is 10 or 11) layout.Add((kind == 10 ? 0x7f : 0x91, x, 0, Colors.White));
                    foreach (char digit in digits) { layout.Add((0x72 + digit - '0', x, -16, Colors.White)); x += 10; }
                }
                }
                    foreach (var window in windows)
                    {
                        int border = itemsMenu ? 0x4a : 0xf0;
                        int x = window.Item1, y = window.Item2, width = window.Item3, height = window.Item4, halfWidth = (width - 16) / 2, halfHeight = (height - 16) / 2;
                        layout.Add((border, x, y, Colors.White)); layout.Add((border + 2, x + width - 8, y, Colors.White)); layout.Add((border + 5, x, y + height - 8, Colors.White)); layout.Add((border + 7, x + width - 8, y + height - 8, Colors.White));
                        for (int half = 0; half < 2; half++)
                        {
                            glyphSizes[layout.Count] = new Vector2(halfWidth, 16); layout.Add((border + 1, x + 8 + half * halfWidth, y, Colors.White));
                            glyphSizes[layout.Count] = new Vector2(halfWidth, 16); layout.Add((border + 6, x + 8 + half * halfWidth, y + height - 8, Colors.White));
                            glyphSizes[layout.Count] = new Vector2(16, halfHeight); layout.Add((border + 3, x, y + 8 + half * halfHeight, Colors.White));
                            glyphSizes[layout.Count] = new Vector2(16, halfHeight); layout.Add((border + 4, x + width - 8, y + 8 + half * halfHeight, Colors.White));
                        }
                    }
                var quads = new GArray(); var glyphs = ui["glyphs"].AsGodotDictionary();
                int glyphIndex = -1;
                foreach (var glyph in layout)
                {
                    glyphIndex++;
                    if (!glyphs.ContainsKey(glyph.Glyph.ToString(CultureInfo.InvariantCulture))) return Error.FileCorrupt;
                    foreach (var item in glyphs[glyph.Glyph.ToString(CultureInfo.InvariantCulture)].AsGodotDictionary()["quads"].AsGodotArray())
                    {
                        var quad = item.AsGodotDictionary(); if (!quad.ContainsKey("texture")) continue; string key = quad["texture"].AsString();
                        var offset = quad["offset"].AsGodotArray(); quads.Add(new GDictionary { ["texture"] = key, ["offset"] = new GArray { glyph.X + offset[0].AsInt32(), glyph.Y + offset[1].AsInt32() }, ["size"] = glyphSizes.TryGetValue(glyphIndex, out var resized) ? new GArray { resized.X, resized.Y } : quad["size"], ["flip_x"] = quad["flip_x"], ["flip_y"] = quad["flip_y"], ["color"] = new GArray { glyph.Tint.R, glyph.Tint.G, glyph.Tint.B, glyph.Tint.A } });
                    }
                }
                foreach (var label in rasterLabels)
                {
                    using var data = ui["names"].AsGodotDictionary()[label.Name].AsGodotDictionary(); string key = data["texture"].AsString();
                    Color tint = resultNotice && label.Name != "heading.learned" ? args["kind"].AsInt32() == 0 ? new Color(0, 1, 0, 1) : new Color(1, 1, 0, 1) : Colors.White;
                    quads.Add(new GDictionary { ["texture"] = key, ["offset"] = new GArray { label.X, label.Y }, ["size"] = data["size"], ["color"] = new GArray { tint.R, tint.G, tint.B, tint.A } });
                }
                if (resultSummary || resultProgress || resultNotice)
                {
                    using var portrait = ui["portraits"].AsGodotDictionary()[args["character"].AsInt32().ToString(CultureInfo.InvariantCulture)].AsGodotDictionary(); string key = portrait["texture"].AsString();
                    quads.Add(new GDictionary { ["texture"] = key, ["offset"] = new GArray { resultNotice ? 52 : resultProgress ? 50 : 20, resultProgress || resultNotice ? 152 : 24 + 32 * args["slot"].AsInt32() }, ["size"] = portrait["size"] });
                }
                if (progressBars != null) foreach (var bar in progressBars) quads.Add(new GDictionary { ["texture"] = bar.Texture, ["offset"] = new GArray { bar.X, bar.Y }, ["size"] = new GArray { bar.Width, 6 } });
                if (windows.Length > 0)
                {
                    using var style = ui["window_style"].AsGodotDictionary();
                    foreach (var window in windows) quads.Add(new GDictionary { ["color"] = style["color"], ["blend"] = style["blend"], ["offset"] = new GArray { window.Item1, window.Item2 }, ["size"] = new GArray { window.Item3, window.Item4 } });
                }
                foreach (var value in quads)
                {
                    using var quad = value.AsGodotDictionary(); if (!quad.ContainsKey("texture")) continue; string key = quad["texture"].AsString();
                    if (!_battleInterfaceImages.TryGetValue(key, out var texture))
                    {
                        string path = _assets.ResolvedAssets.GetValueOrDefault(key, "").AsString(); if (path == "") return Error.FileMissingDependencies; using var image = Image.LoadFromFile(path); if (image == null) return Error.FileCorrupt; texture = ImageTexture.CreateFromImage(image); _battleInterfaceImages[key] = texture;
                    }
                    quad["texture"] = texture;
                }
                // Retail inserts each emitted packet at the ordering-table head.
                var ordered = new GArray(); for (int index = quads.Count - 1; index >= 0; index--) ordered.Add(quads[index]);
                var presentation = new GDictionary { ["key"] = args["key"], ["quads"] = ordered };
                if (menu || resultUi || itemsMenu) presentation["screen_position"] = new GArray { 0, 0 };
                else { presentation["actor"] = actor; presentation["color"] = new GArray { args["red"], args["green"], args["blue"], args["opacity"] }; }
                return Field.PresentCommand(new() { ["id"] = command.GetValueOrDefault("id", ""), ["await"] = command.GetValueOrDefault("await", false), ["type"] = "screen.quads.show", ["args"] = presentation });
            }
            case "actor.mecha_suppression":
                if (!Field.Actors.ContainsKey(actor)) return Error.DoesNotExist;
                var visibility = new GDictionary { ["actor"] = actor, ["visible"] = !args["suppressed"].AsBool() };
                var rigVisibility = Field.Rigs.ContainsKey(actor) ? Field.PresentCommand(new() { ["type"] = "actor.rig_visible", ["args"] = visibility }) : Error.Ok;
                if (rigVisibility == Error.Ok && Field.Actors[actor].GetNodeOrNull<MeshInstance3D>("Shadow") != null) return Field.PresentCommand(new() { ["type"] = "actor.shadow", ["args"] = visibility });
                return rigVisibility;
            case "party.formation":
            case "party.gather":
            {
                var world = _loop.State["world"].AsGodotDictionary(); var party = world["party"].AsGodotArray(); var members = new GArray();
                if (party.Count == 0 || !PartyActors.TryGetValue(party[0].AsInt32(), out string? leader) || !Field.Actors.ContainsKey(leader)) return Error.DoesNotExist;
                Vector3 origin = Field.Actors[leader].Position;
                for (int slot = type == "party.gather" ? 1 : 0; slot < party.Count; slot++)
                {
                    if (!PartyActors.TryGetValue(party[slot].AsInt32(), out string? member) || !Field.Actors.ContainsKey(member)) return Error.DoesNotExist;
                    var destination = type == "party.gather" ? new GDictionary { ["x"] = origin.X, ["z"] = origin.Z } : args["formation"].AsGodotDictionary()[slot.ToString()].AsGodotDictionary();
                    var movement = new GDictionary { ["actor"] = member, ["destination"] = destination, ["follow_surface"] = true };
                    if (destination.ContainsKey("angle")) movement["angle"] = destination["angle"];
                    members.Add(movement);
                }
                return Field.PresentCommand(new() { ["id"] = command["id"], ["type"] = "actors.move", ["args"] = new GDictionary { ["members"] = members } });
            }
            case "dialogue.portrait":
            {
                if (args.GetValueOrDefault("clear", false).AsBool()) return Field.PresentCommand(command); var native = command.Duplicate(true);
                foreach (string side in new[] { "left", "right" }) { string path = _assets.ResolvedAssets.GetValueOrDefault($"graphics/dialogue.portrait.{args["character"].AsInt32()}.{side}", "").AsString(); if (path == "") return Error.FileMissingDependencies; using var image = Image.LoadFromFile(path); if (image == null) return Error.FileCorrupt; native["args"].AsGodotDictionary()[side] = ImageTexture.CreateFromImage(image); }
                native["args"].AsGodotDictionary()["mirror_right"] = true; return Field.PresentCommand(native);
            }
            case "dialogue.open":
            {
                var native = command.Duplicate(true); var parameters = native["args"].AsGodotDictionary(); var style = args.GetValueOrDefault("style", new GDictionary()).AsGodotDictionary().Duplicate(true); int flags = args.GetValueOrDefault("flags", 0).AsInt32();
                if (_loop.BattleRequest.Count > 0)
                {
                    if (flags == 0) flags = style.GetValueOrDefault("flags", 496).AsInt32(); bool portrait = Field.DialoguePortraits.ContainsKey(actor) && (flags & 2) == 0; int width = Math.Clamp(style.GetValueOrDefault("width", 16).AsInt32() * 12 + (portrait ? 88 : 24), 24, 296);
                    style["width"] = width; style["height_pixels"] = Math.Clamp(style.GetValueOrDefault("height", 8).AsInt32(), 1, 4) * 13 + 20;
                    if (style.GetValueOrDefault("x", 32767).AsInt32() == 32767) style["x"] = 160 - width / 2;
                    if (style.GetValueOrDefault("y", 32767).AsInt32() == 32767) style["y"] = (flags & 4) != 0 ? 140 : 16;
                    parameters["portrait_side"] = (flags & 1) != 0 ? "right" : "left"; parameters["show_portrait"] = portrait;
                }
                else
                {
                    flags = flags != 0 ? (style.GetValueOrDefault("flags", 0).AsInt32() & 0xff00) | flags : style.GetValueOrDefault("flags", 0).AsInt32(); parameters["frameless"] = (flags & 0x40) != 0;
                    string anchor = args.GetValueOrDefault("anchor", actor).AsString(), portraitActor = args.GetValueOrDefault("copy_portrait", false).AsBool() ? anchor : actor; bool portrait = Field.DialoguePortraits.ContainsKey(portraitActor) && (flags & 2) == 0;
                    var dimensions = args["message"].AsGodotDictionary().GetValueOrDefault("dimensions", new GDictionary()).AsGodotDictionary(); int columns = style.GetValueOrDefault("width", 0).AsInt32(), lines = style.GetValueOrDefault("height", 0).AsInt32(); if (columns == 0) columns = dimensions.GetValueOrDefault("width", 68).AsInt32(); if (lines == 0) lines = dimensions.GetValueOrDefault("height", 4).AsInt32();
                    var point = new Vector2(160, 112); if (Field.Actors.TryGetValue(anchor, out var node)) point = Field.Camera.UnprojectPosition(node.GlobalPosition + Vector3.Up) * new Vector2(320, 224) / GetViewport().GetVisibleRect().Size;
                    int mode = (flags >> 4) & 3; bool top = mode == 1 || mode == 0 && point.Y > 112; if (portrait) { columns = Math.Max(24, columns) + 17; lines = 4; }
                    lines = Math.Clamp(lines, 1, 13); int width = Math.Clamp(columns * 4 + 16, 24, 296); float x = Mathf.Clamp(point.X - width / 2f, 12, 308 - width), y = top ? point.Y - lines * 14 - 36 : point.Y + 48; if (portrait) y = top ? 16 : 148; if (args.GetValueOrDefault("mode", 0).AsInt32() == 3) y = top ? 20 : 148; y = Mathf.Clamp(y, 16, 204 - lines * 14);
                    if (style.GetValueOrDefault("x", 0).AsInt32() != 0) x = style["x"].AsSingle(); if (style.GetValueOrDefault("y", 0).AsInt32() != 0) y = style["y"].AsSingle(); style["x"] = x; style["y"] = y - 8; style["width"] = width; style["height_pixels"] = lines * 14 + 16; parameters["show_portrait"] = portrait; parameters["portrait_side"] = (flags & 4) != 0 ? "right" : "left";
                }
                parameters["style"] = style; return Field.PresentCommand(native);
            }
            case "actor.rig":
            {
                var content = _assets.RigContent(args["asset"]); if (content.Count == 0) return Error.FileMissingDependencies; RigPlans[actor] = content["plans"]; var result = Field.SetRig(actor, (Node3D)content["scene"].AsGodotObject()); if (result != Error.Ok) return result; var plan = content["plans"].AsGodotDictionary()["0"].AsGodotDictionary(); return Field.PresentCommand(new() { ["type"] = "rig.animation", ["args"] = new GDictionary { ["actor"] = actor, ["clips"] = plan["clips"], ["loop"] = plan["loop"] } });
            }
            case "rig.animation":
            {
                if (args.ContainsKey("clips")) return Field.PresentCommand(command); var plan = RigPlans.GetValueOrDefault(actor, new GDictionary()).AsGodotDictionary().GetValueOrDefault(args["animation"].AsInt32().ToString(), new GDictionary()).AsGodotDictionary(); if (plan.Count == 0) return Error.FileMissingDependencies;
                var native = command.Duplicate(true); native["args"] = new GDictionary { ["actor"] = actor, ["clips"] = plan["clips"], ["loop"] = plan["loop"] }; return Field.PresentCommand(native);
            }
            case "textures.patch":
            {
                var patches = Document.GetValueOrDefault("texture_patches", new GDictionary()).AsGodotDictionary(); if (!patches.ContainsKey(args["patch"])) return Error.FileMissingDependencies; var replacements = new GDictionary(); foreach (var pair in patches[args["patch"]].AsGodotDictionary()) replacements[pair.Key] = Textures[pair.Value]; return Field.PresentCommand(new() { ["type"] = "textures.patch", ["args"] = new GDictionary { ["textures"] = replacements } });
            }
            case "actor.character": case "actor.sprite": case "actor.special_animation":
            {
                int asset = args["asset"].AsInt32(); string identifier;
                if (type == "actor.character") { if (asset is not (0 or 2)) return Error.Unavailable; identifier = Document.GetValueOrDefault("character_assets", new GDictionary()).AsGodotDictionary().GetValueOrDefault(asset.ToString(), asset == 0 ? "fei" : "citan").AsString(); }
                else if (type == "actor.sprite") { identifier = $"field-{_loop.FieldId}-{asset}"; int variant = args.GetValueOrDefault("variant", 0).AsInt32(); if (variant != 0) identifier += "-variant-" + variant; } else identifier = "special-" + asset;
                var content = _assets.CharacterContent(identifier); if (content.Count == 0) return Error.FileMissingDependencies; var definition = content["definition"].AsGodotDictionary().Duplicate(true); definition["anchor_depth_bias"] = .125; definition["ground_origin"] = true; definition["camera_facing"] = true;
                if (definition.ContainsKey("model_effects"))
                {
                    var effects = definition["model_effects"].AsGodotDictionary(); var children = effects["children"].AsGodotDictionary();
                    if (!_effectModelPackages.TryGetValue(identifier, out int modelBase))
                    {
                        modelBase = Field.ModelMeshes.Count;
                        var loaded = Field.LoadModels(effects["models"].AsGodotArray(), content["textures"].AsGodotDictionary()); if (loaded != Error.Ok) return loaded;
                        foreach (var child in children)
                        {
                            var registered = Field.SetTransformTrack(identifier + "." + child.Key.AsString(), child.Value.AsGodotDictionary()["track"].AsGodotDictionary()); if (registered != Error.Ok) return registered;
                        }
                        _effectModelPackages[identifier] = modelBase;
                    }
                    foreach (var child in children)
                    {
                        string id = actor + ".fx." + child.Key.AsString();
                        if (Field.Actors.ContainsKey(id)) continue;
                        var node = new Node3D { Name = id, Visible = false }; Field.Actors[actor].AddChild(node); Field.Actors[id] = node;
                        var bound = Field.SetModel(id, modelBase + child.Value.AsGodotDictionary()["model"].AsInt32()); if (bound != Error.Ok) return bound;
                        bound = Field.PresentCommand(new() { ["type"] = "actor.owner", ["args"] = new GDictionary { ["actor"] = id, ["owner"] = actor } }); if (bound != Error.Ok) return bound;
                    }
                    foreach (var clip in definition["events"].AsGodotDictionary()) foreach (var value in clip.Value.AsGodotArray())
                    {
                        var cue = value.AsGodotDictionary(); if (cue.GetValueOrDefault("type", "").AsString() != "command") continue;
                        var parameters = cue["command"].AsGodotDictionary()["args"].AsGodotDictionary();
                        if (!parameters.ContainsKey("child")) continue;
                        string child = parameters["child"].AsString(); var effect = children[child].AsGodotDictionary(); parameters.Remove("child"); parameters["actor"] = actor + ".fx." + child;
                        if (parameters.ContainsKey("track_ref"))
                        {
                            parameters.Remove("track_ref"); parameters["track"] = identifier + "." + child; parameters["rate_actor"] = actor;
                            if (effect["inherit_heading"].AsBool()) parameters["heading_actor"] = actor;
                        }
                        if (parameters.ContainsKey("protection_ref")) { parameters.Remove("protection_ref"); parameters["ticks"] = effect["protection_frames"].AsDouble() * Field.PresentationHz / 60; }
                    }
                }
                var result = Field.SetCharacter(actor, definition, content["images"].AsGodotDictionary(), type == "actor.special_animation" ? "special." : ""); if (result != Error.Ok) return result;
                if (type == "actor.character") PartyActors[asset] = actor;
                var entries = Document["entries"].AsGodotArray(); if (type == "actor.character" && actor == "1" && entries.Count > 0)
                {
                    if (_loop.FieldEntry >= entries.Count) return Error.InvalidData; var entry = entries[_loop.FieldEntry].AsGodotDictionary(); var point = entry["position"].AsGodotArray(); Field.Actors[actor].Position = new Vector3(point[0].AsSingle(), point[1].AsSingle(), point[2].AsSingle()); return Field.AttachPlayer(actor, Field.WalkmeshLayers[entry["layer"].AsInt32()].AsGodotDictionary(), entry["layer"].AsInt32());
                }
                return Error.Ok;
            }
            default: return Field.PresentCommand(command);
        }
    }
    public override void _UnhandledInput(InputEvent @event)
    {
        if (_loop.Paused) return;
        if (@event.IsActionPressed("ui_accept")) { if (Field.Dialogues.Count == 0) Field.RequestInteraction(); else Field.AdvanceDialogue(); GetViewport().SetInputAsHandled(); }
        else if (Field.Dialogues.Count > 0 && (@event.IsActionPressed("ui_up") || @event.IsActionPressed("ui_down"))) { Field.SelectDialogue(@event.IsActionPressed("ui_up") ? -1 : 1); GetViewport().SetInputAsHandled(); }
    }
}
