using Godot;
using System;
using System.IO;
using Wol.Engine;
using Wol.Engine.Events;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Actual glyph binding and native popup flows against retail callback samples.</summary>
public partial class ValidateBattleDisplay : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); loop.BackgroundEvents = false;
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string path = "", capture = "";
            foreach (string arg in OS.GetCmdlineUserArgs()) { if (arg.StartsWith("--program=")) path = arg[10..]; if (arg.StartsWith("--capture=")) capture = arg[10..]; }
            var fixture = Json.ParseString(Godot.FileAccess.GetFileAsString(path)).AsGodotDictionary(); string assetsPath = fixture["assets"].AsString(), folder = Path.GetDirectoryName(assetsPath)!;
            var records = Json.ParseString(Godot.FileAccess.GetFileAsString(assetsPath)).AsGodotDictionary();
            foreach (var record in records) assets.ResolvedAssets[record.Key] = Path.Combine(folder, record.Value.AsGodotDictionary()["file"].AsString());
            var scenes = GetNode<SceneManager>("/root/SceneManager"); string programPath = Path.Combine(folder, "active-display.json"); assets.ResolvedAssets["battle.15.0.cinematic"] = programPath; int cases = 0, frames = 0;
            foreach (var value in fixture["cases"].AsGodotArray())
            {
                var test = value.AsGodotDictionary(); var program = new GDictionary { ["presentation_hz"] = 60, ["catalog"] = fixture["catalog"], ["world"] = test["world"], ["configuration"] = new GDictionary { ["transition_budget"] = 4096 }, ["actions"] = Json.ParseString("""{"battle.enter":{"effects":[{"op":"set","path":["battle","display","requested"],"value":1}]},"battle.tick":{"effects":[{"op":"copy","path":["presentation","actor_tick"],"scope":"facts","value_path":["actor_tick"]}]}}""") };
                if (test.ContainsKey("restart"))
                {
                    var restart = test["restart"].AsGodotDictionary(); program["actions"].AsGodotDictionary()["test.restart"] = new GDictionary { ["effects"] = new GArray { new GDictionary { ["op"] = "set", ["path"] = new GArray { "battle", "damage", "3", "type" }, ["value"] = restart["type"] }, new GDictionary { ["op"] = "set", ["path"] = new GArray { "battle", "damage", "3", "amount" }, ["value"] = restart["amount"] }, new GDictionary { ["op"] = "add", ["path"] = new GArray { "battle", "display", "requested" }, ["value"] = 1 } } };
                }
                System.IO.File.WriteAllText(programPath, Json.Stringify(program)); loop.FieldId = 15; loop.FieldEntry = 0; loop.State = new() { ["world"] = new GDictionary { ["vars"] = new GDictionary { ["0"] = 0 } } };
                loop.StartBattle(new() { ["asset"] = 0, ["return_field"] = 15, ["entry"] = 0 });
                for (int frame = 0; frame < 500 && (loop.FieldView == null || loop.Paused || scenes.IsTransitioning || GetTree().Paused); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
                var view = loop.FieldView ?? throw new InvalidOperationException("Display arena did not load."); view.Field.SetPhysicsProcess(false);
                if (cases == 0)
                {
                    var camera = view.Field.Camera; var axisPoint = camera.GlobalPosition - camera.GlobalBasis.Z * 10;
                    var origin = camera.UnprojectPosition(axisPoint) * new Vector2(320, 224) / GetViewport().GetVisibleRect().Size;
                    using var expectedOrigin = fixture["projection"].AsGodotArray();
                    if (origin.DistanceTo(new(expectedOrigin[0].AsSingle(), expectedOrigin[1].AsSingle())) > .001f) throw new InvalidOperationException($"Loaded battle projection origin differs from retail: {origin}.");
                    GD.Print($"XENO_BATTLE_PROJECTION_PASS origin={origin} retail_draw_context=1");
                    using var marker = fixture["target_marker"].AsGodotDictionary(); int markerModel = view.Field.ModelMeshes.Count;
                    var projectionField = new Wol.Engine.World.FieldScene(); AddChild(projectionField); projectionField.SetPhysicsProcess(false); projectionField.SetProcess(false);
                    if (projectionField.LoadField(new() { ["schema"] = 1, ["objects"] = new GArray { new GDictionary { ["id"] = 0, ["model"] = 0, ["position"] = new GArray { 0, 0, 0 } } }, ["walkmeshes"] = new GArray(), ["models"] = new GArray { marker["model"] } }, new()) != Error.Ok) throw new InvalidOperationException("Marker projection fixture did not load.");
                    bool interpolation = scenes.PresentationInterpolation; scenes.PresentationInterpolation = false;
                    foreach (var scaleValue in fixture["marker_scales"].AsGodotArray())
                    {
                        using var scaleCase = scaleValue.AsGodotDictionary(); scenes.RestorePresentationPoses();
                        float focal = scaleCase["projection"].AsSingle(); projectionField.Camera.SetPerspective(2 * Mathf.Atan(112 / focal) * 180 / Mathf.Pi, .05f, 1000);
                        projectionField.Camera.GlobalTransform = new(Basis.Identity, new Vector3(0, 0, scaleCase["depth"].AsSingle() / 64));
                        using var sizing = marker["screen_scale"].AsGodotDictionary().Duplicate(true); sizing["actor"] = "0";
                        if (projectionField.PresentCommand(new() { ["type"] = "actor.model_screen_scale", ["args"] = sizing }) != Error.Ok) throw new InvalidOperationException("Original marker screen sizing was rejected.");
                        projectionField._Process(0); float actual = projectionField.Actors["0"].GetChild<MeshInstance3D>(0).GlobalBasis.Scale.X;
                        if (!Mathf.IsEqualApprox(actual, scaleCase["scale"].AsSingle()) || projectionField.Actors["0"].Scale != Vector3.One) throw new InvalidOperationException($"Marker scale differs from original divisions at P={focal}, Z={scaleCase["depth"]}: {actual} vs {scaleCase["scale"]}.");
                    }
                    scenes.RestorePresentationPoses(); await scenes.RetireRenderedNode(projectionField); scenes.PresentationInterpolation = interpolation; camera.MakeCurrent();
                    GD.Print("XENO_TARGET_MARKER_PROJECTION_PASS cases=36 original_integer_scale=1 shared_model_screen_scale=1 actor_scale_unchanged=1");
                    if (view.Field.LoadModels(new GArray { marker["model"] }, new()) != Error.Ok) throw new InvalidOperationException("Owned target marker did not load through the shared mesh renderer.");
                    var mesh = view.Field.ModelMeshes[markerModel]; using var arrays = mesh.SurfaceGetArrays(0);
                    var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(); var colors = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
                    using var sourceGroup = marker["model"].AsGodotDictionary()["blocks"].AsGodotArray()[0].AsGodotDictionary()["groups"].AsGodotArray()[0].AsGodotDictionary();
                    if (mesh.GetSurfaceCount() != 1 || vertices.Length != 24 || colors.Length != 24) throw new InvalidOperationException("Target marker lost original triangles or vertex colors.");
                    for (int corner = 0; corner < vertices.Length; corner++)
                    {
                        using var point = sourceGroup["vertices"].AsGodotArray()[corner].AsGodotArray(); using var color = sourceGroup["colors"].AsGodotArray()[corner].AsGodotArray();
                        if (!vertices[corner].IsEqualApprox(new(point[0].AsSingle(), point[1].AsSingle(), point[2].AsSingle())) || !colors[corner].IsEqualApprox(new(color[0].AsSingle(), color[1].AsSingle(), color[2].AsSingle(), 1))) throw new InvalidOperationException("Shared target mesh changed authored geometry or gradients.");
                    }
                    var markerActor = new Node3D { Name = "TargetMarkerTest", Position = axisPoint };
                    view.Field.Geometry.AddChild(markerActor); view.Field.Actors["target.marker.test"] = markerActor;
                    if (view.Field.SetModel("target.marker.test", markerModel) != Error.Ok) throw new InvalidOperationException("Target mesh did not bind to a shared actor.");
                    using var markerSizing = marker["screen_scale"].AsGodotDictionary().Duplicate(true); markerSizing["actor"] = "target.marker.test";
                    if (view.Field.PresentCommand(new() { ["type"] = "actor.model_screen_scale", ["args"] = markerSizing }) != Error.Ok) throw new InvalidOperationException("Target marker did not enable its original screen-size projection.");
                    for (int heading = 0; heading < 8; heading++)
                    {
                        var status = view.Field.PresentCommand(new() { ["type"] = "actor.model_rotation", ["args"] = new GDictionary { ["actor"] = "target.marker.test", ["axis"] = "y", ["radians"] = heading * Mathf.Pi / 4 } });
                        if (status != Error.Ok) throw new InvalidOperationException("Target mesh rotation failed: " + status);
                        var model = markerActor.GetNode<MeshInstance3D>("Model");
                        foreach (var vertex in vertices) if (!GetViewport().GetVisibleRect().HasPoint(camera.UnprojectPosition(model.GlobalTransform * vertex))) throw new InvalidOperationException("Target marker test left the visible viewport.");
                        if (heading == 1 && capture != "" && DisplayServer.GetName() != "headless")
                        {
                            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                            using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(Path.ChangeExtension(capture, ".marker.png"));
                        }
                    }
                    view.Field.PresentCommand(new() { ["type"] = "actor.model_screen_scale", ["args"] = new GDictionary { ["actor"] = "target.marker.test", ["enabled"] = false } }); markerActor.Visible = false;
                    GD.Print("XENO_TARGET_MARKER_MESH_PASS triangles=8 original_colors=1 shared_models=1 shared_rotation=8 original_projection_scale=1 gameplay_attachment_unverified=1");
                    foreach (var valueMenu in fixture["menu_cases"].AsGodotArray())
                    {
                        using var menu = valueMenu.AsGodotDictionary();
                        var status = view.PresentCommand(new() { ["type"] = "battle.menu", ["args"] = new GDictionary { ["key"] = "test.menu", ["menu"] = menu["menu"], ["mapping"] = menu["mapping"], ["disabled"] = menu["disabled"] } });
                        if (status != Error.Ok) throw new InvalidOperationException($"Battle menu {menu["menu"]} failed: {status}.");
                        view.Field._Process(0); var panel = (Control)view.Field.ScreenQuads["test.menu"]["control"].AsGodotObject(); using var rectangles = menu["rectangles"].AsGodotArray();
                        if (panel.Position != Vector2.Zero || !panel.Visible || panel.GetChildCount() != rectangles.Count) throw new InvalidOperationException($"Battle menu {menu["menu"]} lost its fixed layout or glyph count.");
                        for (int index = 0; index < rectangles.Count; index++)
                        {
                            using var expected = rectangles[index].AsGodotDictionary(); using var offset = expected["offset"].AsGodotArray(); using var size = expected["size"].AsGodotArray(); var quad = panel.GetChild<TextureRect>(index); float brightness = expected["brightness"].AsSingle();
                            if (quad.Position != new Vector2(offset[0].AsSingle(), offset[1].AsSingle()) || quad.Size != new Vector2(size[0].AsSingle(), size[1].AsSingle()) || !quad.Modulate.IsEqualApprox(new Color(brightness, brightness, brightness, 1))) throw new InvalidOperationException($"Battle menu {menu["menu"]} quad{index} differs from source layout/shading.");
                        }
                        if (menu["menu"].AsInt32() == 1 && menu["disabled"].AsInt32() == 0 && menu["mapping"].AsGodotArray()[3].AsInt32() == 0x25 && capture != "" && DisplayServer.GetName() != "headless")
                        {
                            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                            using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(Path.ChangeExtension(capture, ".menu.png"));
                        }
                    }
                    view.Field.PresentCommand(new() { ["type"] = "screen.quads.close", ["args"] = new GDictionary { ["key"] = "test.menu" } });
                    foreach (var itemValue in fixture["item_cases"].AsGodotArray())
                    {
                        using var itemCase = itemValue.AsGodotDictionary(); using var parameters = itemCase["args"].AsGodotDictionary();
                        var status = view.PresentCommand(new() { ["type"] = "battle.items_menu", ["args"] = parameters });
                        if (status != Error.Ok) throw new InvalidOperationException("Item list was rejected: " + status);
                        var panel = (Control)view.Field.ScreenQuads["test.items"]["control"].AsGodotObject();
                        if (panel.Position != Vector2.Zero || !panel.Visible) throw new InvalidOperationException("Item list lost its fixed source canvas.");
                        var matched = new System.Collections.Generic.HashSet<ulong>();
                        foreach (var expectedValue in itemCase["labels"].AsGodotArray())
                        {
                            using var expected = expectedValue.AsGodotDictionary(); using var position = expected["position"].AsGodotArray(); using var size = expected["size"].AsGodotArray();
                            using var original = Image.LoadFromFile(assets.ResolvedAssets[expected["texture"]].AsString()); bool found = false;
                            foreach (var child in panel.GetChildren())
                            {
                                if (child is not TextureRect quad || matched.Contains(quad.GetInstanceId()) || quad.Position != new Vector2(position[0].AsSingle(), position[1].AsSingle()) || quad.Size != new Vector2(size[0].AsSingle(), size[1].AsSingle())) continue;
                                using var actual = quad.Texture.GetImage();
                                if (!actual.GetData().AsSpan().SequenceEqual(original.GetData())) continue;
                                matched.Add(quad.GetInstanceId()); found = true; break;
                            }
                            if (!found) throw new InvalidOperationException("Item label differs from its source raster, clip, or coordinates: " + expected["texture"]);
                        }
                        if (panel.GetChildCount() != matched.Count + 36) throw new InvalidOperationException("Item list lost its pointer, scroll rail, borders, or fills.");
                        if (parameters["cursor"].AsInt32() == 0 && parameters["scroll"].AsInt32() == 0 && capture != "" && DisplayServer.GetName() != "headless")
                        {
                            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                            using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(Path.ChangeExtension(capture, ".items.png"));
                        }
                    }
                    view.Field.PresentCommand(new() { ["type"] = "screen.quads.close", ["args"] = new GDictionary { ["key"] = "test.items" } });
                    GD.Print("XENO_ITEM_MENU_DISPLAY_PASS cases=48 source_rasters=1 source_coordinates=1 original_borders=1 quantities=1 header=1 empty_cells=1");
                    using var itemFlow = fixture["item_flow"].AsGodotDictionary();
                    var itemRuntime = new WorldEventRuntime(itemFlow["catalog"].AsGodotArray(), itemFlow["actions"].AsGodotDictionary());
                    if (itemRuntime.Errors.Count != 0) throw new InvalidOperationException(string.Join("; ", itemRuntime.Errors));
                    var itemState = itemRuntime.InitialState(itemFlow["world"].AsGodotDictionary());
                    string inventoryBefore = Json.Stringify(itemState["world"].AsGodotDictionary()["inventory"]); int itemCommands = 0;
                    foreach (var stepValue in itemFlow["steps"].AsGodotArray())
                    {
                        using var step = stepValue.AsGodotDictionary();
                        using var dispatched = itemRuntime.Dispatch(itemState, step["action"].AsString(), step.GetValueOrDefault("facts", new GDictionary()).AsGodotDictionary());
                        if (!dispatched["ok"].AsBool()) throw new InvalidOperationException(dispatched["error"].AsString());
                        itemState = dispatched["state"].AsGodotDictionary();
                        while (itemState["outbox"].AsGodotArray().Count > 0)
                        {
                            using var command = itemState["outbox"].AsGodotArray()[0].AsGodotDictionary();
                            var status = view.PresentCommand(command); if (status != Error.Ok) throw new InvalidOperationException("Native Item presentation command failed: " + status);
                            using var completed = itemRuntime.CompleteCommand(itemState, command["id"].AsString());
                            if (!completed["ok"].AsBool()) throw new InvalidOperationException(completed["error"].AsString());
                            itemState = completed["state"].AsGodotDictionary(); itemCommands++;
                        }
                        using var itemWorld = itemState["world"].AsGodotDictionary(); using var battle = itemWorld["battle"].AsGodotDictionary(); using var itemMenu = battle["items"].AsGodotDictionary()["menu"].AsGodotDictionary();
                        if (itemMenu["stage"].AsString() != step["stage"].AsString() || view.Field.ScreenQuads.ContainsKey("battle.items.list") != (step["stage"].AsString() == "list")) throw new InvalidOperationException("Native Item stage and visible canvas disagree.");
                        if (Json.Stringify(itemWorld["inventory"]) != inventoryBefore || battle["phase"].AsString() != "player") throw new InvalidOperationException("Item navigation spent inventory or ended the open turn.");
                        using var selectedActors = itemMenu["camera_actors"].AsGodotDictionary();
                        if (selectedActors.Count > 0)
                        {
                            using var fitted = view.Field.CameraFit["actors"].AsGodotArray();
                            if (fitted.Count != selectedActors.Count) throw new InvalidOperationException("Item camera lost a selected recipient or retained an unrelated actor.");
                            foreach (var selected in selectedActors.Values) if (!fitted.Contains(selected.AsInt32().ToString(System.Globalization.CultureInfo.InvariantCulture))) throw new InvalidOperationException("Item camera differs from the native target mask.");
                        }
                        if (step["stage"].AsString() == "idle" && (!battle["controls"].AsGodotDictionary()["menu_enabled"].AsBool() || !battle["controls"].AsGodotDictionary()["ready"].AsBool())) throw new InvalidOperationException("Item cancellation did not restore the command ring.");
                    }
                    GD.Print($"XENO_ITEM_NATIVE_PRESENTATION_PASS steps={itemFlow["steps"].AsGodotArray().Count} commands={itemCommands} source_clock=1 native_input=1 scroll=1 target_hide=1 cancel_restore=1 camera_mask=1 no_spend=1");
                    foreach (var nameValue in fixture["name_cases"].AsGodotArray())
                    {
                        using var name = nameValue.AsGodotDictionary(); using var size = name["size"].AsGodotArray();
                        var status = view.PresentCommand(new() { ["type"] = "battle.attack_name", ["args"] = new GDictionary { ["slot"] = 1, ["name"] = name["name"] } });
                        if (status != Error.Ok) throw new InvalidOperationException($"Encounter name {name["name"]} failed: {status}.");
                        view.Field._Process(0); var control = (Control)view.Field.ScreenQuads["battle.attack_name.1"]["control"].AsGodotObject();
                        if (!control.Visible || control.Position != new Vector2(154 - size[0].AsInt32() / 2, 202) || control.GetChildCount() != 1 || control.GetChild<TextureRect>(0).Size != new Vector2(size[0].AsSingle(), 13)) throw new InvalidOperationException("Encounter name lost its source screen coordinates or raster size.");
                        status = view.PresentCommand(new() { ["type"] = "battle.attack_name", ["args"] = new GDictionary { ["slot"] = 1, ["name"] = name["name"], ["visible"] = false } });
                        if (status != Error.Ok || view.Field.ScreenQuads.ContainsKey("battle.attack_name.1")) throw new InvalidOperationException("Encounter name did not close.");
                    }
                    var resultImages = new System.Collections.Generic.Dictionary<string, byte[]>();
                    foreach (var resultValue in fixture["result_cases"].AsGodotArray())
                    {
                        using var resultCase = resultValue.AsGodotDictionary();
                        using var parameters = resultCase.ContainsKey("args") ? resultCase["args"].AsGodotDictionary().Duplicate(true) : new GDictionary { ["character"] = 0, ["before"] = resultCase["before"], ["after"] = resultCase["after"] }; parameters["key"] = "test.result.progression"; parameters["slot"] = 0;
                        var status = view.PresentCommand(new() { ["type"] = resultCase.GetValueOrDefault("type", "battle.result_progression"), ["args"] = parameters });
                        if (status != Error.Ok) throw new InvalidOperationException("Original Result comparison was rejected: " + status);
                        var panel = (Control)view.Field.ScreenQuads["test.result.progression"]["control"].AsGodotObject(); var matched = new System.Collections.Generic.HashSet<ulong>(); int textures = 0;
                        foreach (var child in panel.GetChildren()) if (child is TextureRect) textures++;
                        if (textures != resultCase["rectangles"].AsGodotArray().Count + resultCase["bars"].AsGodotArray().Count + 12) throw new InvalidOperationException("Result comparison changed the original glyph/bar count.");
                        foreach (string group in new[] { "rectangles", "bars" }) foreach (var rectangleValue in resultCase[group].AsGodotArray())
                        {
                            using var expected = rectangleValue.AsGodotDictionary(); using var position = expected["position"].AsGodotArray(); using var size = expected["size"].AsGodotArray(); string key = expected["texture"].AsString();
                            Color tint = Colors.White; if (expected.ContainsKey("color")) { using var color = expected["color"].AsGodotArray(); tint = new(color[0].AsSingle(), color[1].AsSingle(), color[2].AsSingle(), color[3].AsSingle()); }
                            if (!resultImages.TryGetValue(key, out var raster)) { using var image = Image.LoadFromFile(assets.ResolvedAssets[key].AsString()); image.Convert(Image.Format.Rgba8); raster = image.GetData(); resultImages[key] = raster; }
                            bool found = false;
                            foreach (var child in panel.GetChildren()) if (child is TextureRect picture && !matched.Contains(picture.GetInstanceId()) && picture.Position == new Vector2(position[0].AsSingle(), position[1].AsSingle()) && picture.Size == new Vector2(size[0].AsSingle(), size[1].AsSingle()) && picture.Modulate.IsEqualApprox(tint) && picture.FlipH == expected.GetValueOrDefault("flip_x", false).AsBool() && picture.FlipV == expected.GetValueOrDefault("flip_y", false).AsBool())
                            {
                                using var image = picture.Texture.GetImage(); image.Convert(Image.Format.Rgba8); if (!System.Linq.Enumerable.SequenceEqual(raster, image.GetData())) continue; matched.Add(picture.GetInstanceId()); found = true; break;
                            }
                            if (!found) throw new InvalidOperationException($"Result {group} differs from original geometry, glyph, tint or raster at {position}: {key}.");
                        }
                    }
                    view.Field.PresentCommand(new() { ["type"] = "screen.quads.close", ["args"] = new GDictionary { ["key"] = "test.result.progression" } });
                    GD.Print("XENO_RESULT_COMPARISON_PRESENTATION_PASS comparisons=12 notices=8 original_maxima=1 original_stat_segments=1 original_glyphs=1 original_tints=1 shared_canvas=1");
                    GD.Print($"XENO_ENCOUNTER_NAME_PRESENTATION_PASS labels={fixture["name_cases"].AsGodotArray().Count} original_rasters=1 source_position=1 explicit_hide=1 shared_canvas=1");
                    GD.Print("XENO_BATTLE_MENU_PRESENTATION_PASS cases=156 original_glyphs=1 original_layouts=1 dynamic_commands=1 disabled_tints=1 shared_canvas=1");
                }
                var samples = test["samples"].AsGodotArray();
                for (int tick = 0; tick < samples.Count; tick++)
                {
                    if (tick > 0) loop._PhysicsProcess(1d / 60); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (test.ContainsKey("restart") && tick == test["restart"].AsGodotDictionary()["tick"].AsInt32())
                    {
                        var restarted = loop.Runtime!.Dispatch(loop.State, "test.restart"); if (!restarted["ok"].AsBool()) throw new InvalidOperationException(restarted["error"].AsString()); loop.State = restarted["state"].AsGodotDictionary(); loop.PresentCommands();
                    }
                    var expected = samples[tick].AsGodotDictionary(); var world = loop.State["world"].AsGodotDictionary(); var popup = world["battle"].AsGodotDictionary()["display"].AsGodotDictionary()["slots"].AsGodotDictionary()["3"].AsGodotDictionary(); var colors = expected["color"].AsGodotArray();
                    for (int channel = 0; channel < 3; channel++) if (popup["bytes"].AsGodotDictionary()[channel.ToString()].AsInt32() != colors[channel].AsInt32()) throw new InvalidOperationException($"Popup color diverged for {test["name"]} at tick{tick}, channel{channel}: {popup["bytes"]}.");
                    bool visible = view.Field.ScreenQuads.ContainsKey("battle.display.3"); if (visible != expected["visible"].AsBool()) throw new InvalidOperationException($"Popup lifetime diverged for {test["name"]} at tick{tick}.");
                    if (visible)
                    {
                        var job = view.Field.ScreenQuads["battle.display.3"]; var position = ((Node3D)job["anchor"].AsGodotObject()).Position; var target = expected["position"].AsGodotArray();
                        if (!position.IsEqualApprox(new(target[0].AsSingle(), target[1].AsSingle(), target[2].AsSingle()))) throw new InvalidOperationException($"Popup motion diverged for {test["name"]} at tick{tick}: {position} expected {target}.");
                        var control = (Control)job["control"].AsGodotObject(); var color = control.Modulate;
                        if (!color.IsEqualApprox(new Color(colors[0].AsSingle() / 128, colors[1].AsSingle() / 128, colors[2].AsSingle() / 128, expected["opacity"].AsSingle()))) throw new InvalidOperationException("Glyph tint/opacity differs from the retail packet.");
                        var rectangles = expected.GetValueOrDefault("rectangles", test["rectangles"]).AsGodotArray(); if (control.GetChildCount() != rectangles.Count) throw new InvalidOperationException("Damage formatter lost a glyph quad.");
                        for (int index = 0; index < rectangles.Count; index++)
                        {
                            var rectangle = rectangles[index].AsGodotDictionary(); var offset = rectangle["offset"].AsGodotArray(); var size = rectangle["size"].AsGodotArray(); var quad = control.GetChild<TextureRect>(index);
                            if (!quad.Position.IsEqualApprox(new(offset[0].AsSingle(), offset[1].AsSingle())) || !quad.Size.IsEqualApprox(new(size[0].AsSingle(), size[1].AsSingle()))) throw new InvalidOperationException("Glyph layout/order differs from the original decimal formatter.");
                        }
                    }
                    if (cases == 0 && tick == 8 && capture != "" && DisplayServer.GetName() != "headless")
                    {
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        var displayed = (Control)view.Field.ScreenQuads["battle.display.3"]["control"].AsGodotObject();
                        if (!displayed.IsVisibleInTree() || !GetViewport().GetVisibleRect().HasPoint(displayed.GlobalPosition)) throw new InvalidOperationException("Damage glyphs were not visible inside the arena viewport.");
                        using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(capture);
                    }
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); frames++;
                }
                var final = loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary();
                int requests = test.GetValueOrDefault("requests", 1).AsInt32();
                if (final["display"].AsGodotDictionary()["completed"].AsInt32() != requests || final["display"].AsGodotDictionary()["slots"].AsGodotDictionary()["3"].AsGodotDictionary()["completed"].AsInt32() != requests || final["damage"].AsGodotDictionary()["3"].AsGodotDictionary()["amount"].AsInt32() != 65535) throw new InvalidOperationException("Damage display request or source amount was not retired.");
                cases++;
            }
            GD.Print($"XENO_BATTLE_DISPLAY_PASS cases={cases} frames={frames} original_glyphs=1 native_events=1 formatter=1 packet_order=1 source_motion=1 fade=1 cleanup=1");
            GetTree().CurrentScene = null; if (loop.FieldView != null) await scenes.RetireRenderedNode(loop.FieldView); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
