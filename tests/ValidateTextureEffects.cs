using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Runs the screen sprite, texture upload and palette fade commands over installed fields on the real renderer.</summary>
public partial class ValidateTextureEffects : Node, IFlowPresentation<XenoPresentation>
{
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    private string _capture = "";
    public void Present(in PresentationReceipt receipt, in XenoPresentation command)
    {
        if (command.Execute(_events.World, receipt) != Error.Ok) throw new Exception("A bound texture command failed.");
        if (receipt.Awaited && !command.OwnsCompletion && !_events.Complete(receipt)) throw new Exception("An immediate command lost its owner.");
    }
    public void Cancel(in PresentationReceipt receipt) { }
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            string fixturePath = "";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--assets="))
                {
                    string file = argument[9..], folder = System.IO.Path.GetDirectoryName(file)!;
                    using var manifest = JsonDocument.Parse(System.IO.File.ReadAllText(file)); foreach (var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name] = folder + "/" + entry.Value.GetProperty("file").GetString();
                }
                else if (argument.StartsWith("--fixture=")) fixturePath = argument[10..];
                else if (argument.StartsWith("--capture=")) _capture = argument[10..];
            }
            using var fixture = JsonDocument.Parse(System.IO.File.ReadAllText(fixturePath));
            _audio = new AudioDirector(); AddChild(_audio); _audio.PresentationHz = 30;
            int sprites = await Sprites(assets, fixture.RootElement.GetProperty("sprites").GetInt32());
            int cases = 0, pictures = 0, pixels = 0;
            foreach (var item in fixture.RootElement.GetProperty("cases").EnumerateArray()) { var (count, bytes) = await Case(assets, item); cases++; pictures += count; pixels += bytes / 4; }
            GD.Print($"XENO_TEXTURE_EFFECTS_PASS sprites={sprites} cases={cases} pictures={pictures} exact_pixels={pixels}");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    private (FieldScene Field, XenoFieldState State, XenoPaletteFades? Fades, Dictionary<string, Texture2D> Textures) Open(XenogearsAssets assets, int id, string program)
    {
        using var content = assets.FieldContent(id); if (content.Count == 0) throw new Exception("Missing installed field " + id);
        using var document = content["document"].AsGodotDictionary(); using var textures = content["textures"].AsGodotDictionary();
        var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        if (field.LoadField(document, textures) != Error.Ok) throw new Exception("Installed field " + id + " failed to load.");
        var fades = XenoPaletteFades.Load(field, document, textures); var named = new Dictionary<string, Texture2D>();
        foreach (var pair in textures) named.Add(pair.Key.AsString(), (Texture2D)pair.Value.AsGodotObject());
        using var source = JsonDocument.Parse(program); var catalog = source.RootElement.GetProperty("catalog");
        var bindings = new XenoSceneBindings(source.RootElement, field, _audio, static (_, _) => null) { PaletteFades = fades };
        var programs = new FlowProgram<XenoWorld, XenoPresentation>[catalog.GetArrayLength()];
        for (int slot = 0; slot < programs.Length; slot++) programs[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(catalog[slot], bindings, waitSignal: slot, observerSlot: slot);
        bindings.Seal(); _sprites = bindings.ScreenSprites; var world = new XenoWorld(); var actor = new CharacterState(0) { Hp = 1, MaxHp = 1 }; world.Roster.AddInactive(actor); world.Roster.SetActive(new[] { 0 });
        _events = new(world, programs, this, bindings.ClockObservers); bindings.Field.Events = _events;
        return (field, bindings.Field, fades, named);
    }
    private async System.Threading.Tasks.Task<Image> Frame(string name)
    {
        for (int frame = 0; frame < 3; frame++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = GetViewport().GetTexture().GetImage(); if (_capture != "") image.SavePng(_capture + "/capture-" + name + ".png"); return image;
    }
    private void Tick(XenoFieldState state) { _events.AdvanceTick(); _sprites?.EndTick(); }
    private XenoScreenSprites? _sprites;
    private async System.Threading.Tasks.Task<int> Sprites(XenogearsAssets assets, int id)
    {
        const string world = """{"source":{"variable_signed":{"1030":true,"1032":true,"1044":true,"1048":true}},"world":{"vars":{"1030":0,"1032":0,"1044":0,"1048":0}},"catalog":[""";
        static string Flow(string name, string commands) => "{\"id\":\"" + name + "\",\"entry\":\"start\",\"nodes\":{\"start\":{\"transitions\":[{\"automatic\":true,\"commands\":[" + commands + "],\"end\":\"complete\"}]}}}";
        string program = world
            + Flow("open", """{"type":"screen.sprites","args":{"active":true},"await":false}""") + ","
            + Flow("draw", """{"type":"screen.sprite","args":{"sprite":0,"offset":[-4,-12]},"args_from":{"x":["vars","1030"],"y":["vars","1032"]},"await":false},{"type":"screen.sprite.color","args":{"red":255,"blue":0},"args_from":{"sprite":["vars","1044"],"green":["vars","1048"]},"await":false},{"type":"screen.sprite","args":{"x":100,"y":50,"offset":[-4,-4]},"args_from":{"sprite":["vars","1044"]},"await":false}""") + ","
            + Flow("pointer", """{"type":"screen.sprite","args":{"sprite":0,"x":300,"y":200,"offset":[0,0]},"await":false}""") + ","
            + Flow("close", """{"type":"screen.sprites","args":{"active":false},"await":false}""") + "]}";
        var (field, state, _, _) = Open(assets, id, program); var block = _sprites ?? throw new Exception("The screen sprite block was not bound.");
        var display = field.ScreenQuads[XenoScreenSprites.Key];
        if (display.Control.Visible || block.Active) throw new Exception("Screen sprites were live before their allocation.");
        var before = await Frame("sprites-before");
        _events.Start(0); _events.Drain(); Tick(state);
        for (int sprite = 0; sprite < XenoScreenSprites.Count; sprite++) if (block.Visible(sprite) || block.Position(sprite) != new Vector2(160, 112) || block.Color(sprite) != Colors.White) throw new Exception("Allocation did not reset sprite " + sprite);
        if (!display.Control.Visible) throw new Exception("Allocation left the sprite canvas hidden.");
        state.Variables.Write(1030, 120); state.Variables.Write(1032, 90); state.Variables.Write(1044, 7); state.Variables.Write(1048, 64);
        _events.Start(1); _events.Drain(); Tick(state);
        for (int sprite = 0; sprite < XenoScreenSprites.Count; sprite++) if (block.Visible(sprite) != (sprite is 0 or 7)) throw new Exception("Wrong sprites were drawn this tick.");
        if (block.Position(0) != new Vector2(116, 78) || block.Position(7) != new Vector2(96, 46) || !block.Color(7).IsEqualApprox(new(255 / 128f, .5f, 0)) || block.Color(0) != Colors.White) throw new Exception("Sprite placement or colour is wrong.");
        var drawn = await Frame("sprites-drawn");
        // The marker is an 8x8 cell tinted red-orange; the pointer keeps its grey ramp.
        var marker = display.Drawings[7].GetGlobalRect(); var pointer = display.Drawings[0].GetGlobalRect(); var scale = display.Control.GetGlobalTransformWithCanvas().Scale * GetViewport().GetScreenTransform().Scale;
        int markerPixels = 0, pointerPixels = 0;
        foreach (var (rectangle, tinted) in new[] { (marker, true), (pointer, false) })
        {
            var origin = display.Control.GetViewport().GetScreenTransform() * display.Drawings[tinted ? 7 : 0].GetGlobalTransformWithCanvas().Origin; var size = rectangle.Size * scale;
            for (int y = (int)origin.Y; y < (int)(origin.Y + size.Y); y++) for (int x = (int)origin.X; x < (int)(origin.X + size.X); x++)
            {
                if (x < 0 || y < 0 || x >= drawn.GetWidth() || y >= drawn.GetHeight()) continue;
                var now = drawn.GetPixel(x, y); if (now.IsEqualApprox(before.GetPixel(x, y))) continue;
                if (tinted) { if (now.R > now.G + .1f && now.B < .05f) markerPixels++; }
                else if (Math.Abs(now.R - now.G) < .02f && Math.Abs(now.G - now.B) < .02f) pointerPixels++;
            }
        }
        if (markerPixels == 0 || pointerPixels == 0) throw new Exception($"Drawn sprites did not reach the screen: marker={markerPixels} pointer={pointerPixels}");
        _events.Start(2); _events.Drain(); Tick(state);
        if (!block.Visible(0) || block.Visible(7) || block.Position(0) != new Vector2(300, 200)) throw new Exception("A sprite outlived the tick that drew it.");
        Tick(state); if (block.Visible(0)) throw new Exception("An undrawn pointer stayed on screen.");
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 256; repeat++) { _events.Start(1); _events.Drain(); Tick(state); }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        _events.Start(3); _events.Drain(); Tick(state);
        if (display.Control.Visible || block.Active) throw new Exception("Freeing the block left it on screen.");
        _events.Start(1); _events.Drain(); Tick(state); if (display.Control.Visible) throw new Exception("A freed block drew again.");
        var after = await Frame("sprites-freed");
        GD.Print($"XENO_SCREEN_SPRITES_PASS drawn=2 marker_pixels={markerPixels} pointer_pixels={pointerPixels} redraw_bytes={allocated}");
        field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); return XenoScreenSprites.Count;
    }
    private async System.Threading.Tasks.Task<(int Pictures, int Bytes)> Case(XenogearsAssets assets, JsonElement item)
    {
        string name = item.GetProperty("name").GetString()!;
        string program = "{\"source\":{\"variable_signed\":{\"1028\":true}},\"world\":{\"vars\":{\"1028\":0}},\"catalog\":" + item.GetProperty("flows").GetRawText() + "}";
        var (field, state, fades, textures) = Open(assets, item.GetProperty("field").GetInt32(), program);
        var original = new Dictionary<StandardMaterial3D, Texture2D?>(); foreach (var material in field.Materials) original[material] = material.AlbedoTexture;
        // Look at the geometry that samples the checked pictures, lit flat.
        var watched = new HashSet<Texture2D>(); foreach (var view in item.GetProperty("view").EnumerateArray()) watched.Add(textures[view.GetString()!]);
        field.PrepareEnvironment(); if (field.SetAmbientLight(Colors.White) != Error.Ok) throw new Exception("Cannot light the checked field.");
        Aabb? bounds = null;
        foreach (var node in field.FindChildren("*", "MeshInstance3D", true, false))
        {
            var mesh = (MeshInstance3D)node; if (mesh.Mesh == null) continue;
            for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
                if (mesh.GetActiveMaterial(surface) is StandardMaterial3D material && material.AlbedoTexture is { } shown && watched.Contains(shown)) { var box = mesh.GlobalTransform * mesh.GetAabb(); bounds = bounds is { } known ? known.Merge(box) : box; }
        }
        if (bounds is not { } target) throw new Exception(name + ": no mesh samples the checked pictures.");
        var extent = target.Size; var normal = extent.X <= extent.Y && extent.X <= extent.Z ? Vector3.Right : extent.Y <= extent.Z ? Vector3.Up : Vector3.Back;
        float reach = Math.Max(extent.X, Math.Max(extent.Y, extent.Z)) * 1.1f + 1;
        field.Camera.Far = reach * 4 + 100; field.Camera.LookAtFromPosition(target.GetCenter() + normal * reach, target.GetCenter(), normal == Vector3.Up ? Vector3.Back : Vector3.Up);
        var before = await Frame(name + "-before");
        for (int slot = 0; slot < _events.ProgramCount; slot++) { _events.Start(slot); _events.Drain(); Tick(state); Tick(state); }
        int pictures = 0, bytes = 0;
        foreach (var check in item.GetProperty("checks").EnumerateArray())
        {
            var source = textures[check.GetProperty("texture").GetString()!]; int users = 0;
            if (check.TryGetProperty("bound", out var bound))
            {
                var replacement = textures[bound.GetString()!];
                foreach (var material in field.Materials) if (material.AlbedoTexture == replacement) users++;
                foreach (var entry in original) if (entry.Value == source && entry.Key.AlbedoTexture != replacement) throw new Exception(name + ": a material kept its replaced picture.");
                if (users == 0) throw new Exception(name + ": no material shows " + bound.GetString());
            }
            else
            {
                var drawn = fades?.Drawn(source) ?? throw new Exception(name + ": the palette row drew no picture for " + check.GetProperty("texture").GetString());
                foreach (var material in field.Materials) if (material.AlbedoTexture == drawn) users++;
                if (users == 0) throw new Exception(name + ": no material shows the scaled picture.");
                using var expected = Image.LoadFromFile(check.GetProperty("expected").GetString()!); expected.Convert(Image.Format.Rgba8);
                using var actual = drawn.GetImage(); actual.Convert(Image.Format.Rgba8);
                byte[] wanted = expected.GetData(), shown = actual.GetData();
                if (wanted.Length != shown.Length) throw new Exception($"{name}: scaled picture size differs: {expected.GetWidth()}x{expected.GetHeight()} {wanted.Length} against {actual.GetWidth()}x{actual.GetHeight()} {shown.Length} mipmaps={actual.HasMipmaps()}.");
                for (int offset = 0; offset < wanted.Length; offset++) if (wanted[offset] != shown[offset]) throw new Exception($"{name}: pixel byte {offset} is {shown[offset]}, VRAM decodes {wanted[offset]}.");
                bytes += wanted.Length;
            }
            pictures++;
        }
        var after = await Frame(name + "-after"); int changed = 0;
        for (int y = 0; y < after.GetHeight(); y += 2) for (int x = 0; x < after.GetWidth(); x += 2) if (!after.GetPixel(x, y).IsEqualApprox(before.GetPixel(x, y))) changed++;
        if (changed == 0) throw new Exception(name + ": the rendered field did not change.");
        GD.Print($"XENO_TEXTURE_EFFECT_VIEW case={name} changed_samples={changed}");
        field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); return (pictures, bytes);
    }
}
