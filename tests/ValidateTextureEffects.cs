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
    private XenoScreenPicture? _picture;
    private XenoTextureRegions? _regions;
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
            int lights = await Lights(assets, fixture.RootElement.GetProperty("lights").GetInt32());
            var (frames, samples) = await Picture(assets, fixture.RootElement.GetProperty("picture"));
            var (dissolveFrames, dissolveSamples) = await Dissolve(assets, fixture.RootElement.GetProperty("dissolve"));
            GD.Print($"XENO_TEXTURE_EFFECTS_PASS sprites={sprites} cases={cases} pictures={pictures} exact_pixels={pixels} picture_frames={frames} picture_samples={samples} dissolve_frames={dissolveFrames} dissolve_samples={dissolveSamples} light_writes={lights}");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    private (FieldScene Field, XenoFieldState State, XenoPaletteFades? Fades, Dictionary<string, Texture2D> Textures) Open(XenogearsAssets assets, int id, string program, Action<FieldScene>? prepare = null)
    {
        using var content = assets.FieldContent(id); if (content.Count == 0) throw new Exception("Missing installed field " + id);
        using var document = content["document"].AsGodotDictionary(); using var textures = content["textures"].AsGodotDictionary();
        var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        if (field.LoadField(document, textures) != Error.Ok) throw new Exception("Installed field " + id + " failed to load.");
        prepare?.Invoke(field);
        var fades = XenoPaletteFades.Load(field, document, textures); var named = new Dictionary<string, Texture2D>();
        foreach (var pair in textures) named.Add(pair.Key.AsString(), (Texture2D)pair.Value.AsGodotObject());
        using var source = JsonDocument.Parse(program); var catalog = source.RootElement.GetProperty("catalog");
        var bindings = new XenoSceneBindings(source.RootElement, field, _audio, static (_, _) => null) { PaletteFades = fades, ScreenPicture = _picture = XenoScreenPicture.Load(field, document, textures), TextureRegions = _regions = XenoTextureRegions.Load(field, document, textures) };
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
    /// <summary>fe 3e row 3: a colour that names some channels keeps the light's other words.</summary>
    private async System.Threading.Tasks.Task<int> Lights(XenogearsAssets assets, int id)
    {
        static string Flow(string name, string args) => "{\"id\":\"" + name + "\",\"entry\":\"start\",\"nodes\":{\"start\":{\"transitions\":[{\"automatic\":true,\"commands\":[{\"type\":\"lighting.directional\",\"args\":{" + args + ",\"color_space\":\"linear\"},\"await\":false}],\"end\":\"complete\"}]}}}";
        string program = "{\"source\":{\"variable_signed\":{}},\"world\":{\"vars\":{}},\"catalog\":["
            + Flow("installed", "\"id\":\"0\",\"green\":0.25,\"blue\":0.125") + ","
            + Flow("whole", "\"id\":\"0\",\"red\":0.75,\"green\":0.125,\"blue\":0.25") + ","
            + Flow("row3", "\"id\":\"0\",\"green\":0.5,\"blue\":0.5") + ","
            + Flow("unknown", "\"id\":\"2\",\"green\":0.5,\"blue\":0.5") + "]}";
        // The installed field lights light 0 at half strength, as the field view applies its document.
        var (field, state, _, _) = Open(assets, id, program, scene => { scene.PrepareEnvironment(); scene.PrepareDirectionalLight("0"); if (scene.SetDirectionalLight("0", new Color(.5f, .5f, .5f), new Vector3(504, 4033, -504) / 4096, true) != Error.Ok) throw new Exception("Cannot install the field light."); });
        Aabb? bounds = null;
        foreach (var node in field.FindChildren("*", "MeshInstance3D", true, false)) { var mesh = (MeshInstance3D)node; if (mesh.Mesh == null) continue; var box = mesh.GlobalTransform * mesh.GetAabb(); bounds = bounds is { } known ? known.Merge(box) : box; }
        if (bounds is not { } target) throw new Exception("The lit field has no geometry.");
        float reach = Math.Max(target.Size.X, Math.Max(target.Size.Y, target.Size.Z)) * .8f + 1;
        field.Camera.Far = reach * 4 + 100; field.Camera.LookAtFromPosition(target.GetCenter() + new Vector3(.4f, .6f, .7f).Normalized() * reach, target.GetCenter(), Vector3.Up);
        var light = field.DirectionalLights["0"]; var captures = new List<Image>(); int writes = 0;
        foreach (var (slot, wanted) in new[] { (0, new Color(.5f, .25f, .125f)), (1, new Color(.75f, .125f, .25f)), (2, new Color(.75f, .5f, .5f)) })
        {
            _events.Start(slot); _events.Drain(); Tick(state); writes++;
            var shown = light.LightColor.SrgbToLinear();
            if (Math.Abs(shown.R - wanted.R) > 1e-4f || Math.Abs(shown.G - wanted.G) > 1e-4f || Math.Abs(shown.B - wanted.B) > 1e-4f) throw new Exception($"Light write {slot} shows {shown}, the matrix words hold {wanted}.");
            captures.Add(await Frame("light-" + slot));
        }
        // After a whole colour the kept channel is the stored word itself.
        if (light.LightColor != new Color(.75f, .5f, .5f).LinearToSrgb()) throw new Exception("A partial colour did not keep the stored red word.");
        for (int pair = 0; pair < 2; pair++)
        {
            int changed = 0; var first = captures[pair]; var second = captures[pair + 1];
            for (int y = 0; y < first.GetHeight(); y += 4) for (int x = 0; x < first.GetWidth(); x += 4) if (!first.GetPixel(x, y).IsEqualApprox(second.GetPixel(x, y))) changed++;
            if (changed == 0) throw new Exception("A light colour write did not change the rendered field.");
        }
        // A light no command has coloured has unknown words.
        bool refused = false; try { _events.Start(3); _events.Drain(); } catch (Exception) { refused = true; }
        if (!refused) throw new Exception("A partial colour of an unknown light was accepted.");
        GD.Print($"XENO_LIGHT_ROWS_PASS writes={writes}");
        field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); return writes;
    }
    /// <summary>fe 9b in a field that uses it: the picture is the frame on screen when the request is served (800a4748), drawn
    /// alone for four frames and then dissolved into the returning field, frame by frame as the retail loop draws it.</summary>
    private async System.Threading.Tasks.Task<(int Frames, int Samples)> Dissolve(XenogearsAssets assets, JsonElement item)
    {
        int ticks = item.GetProperty("ticks").GetInt32(), frames = 0, samples = 0;
        string program = "{\"source\":{\"variable_signed\":{\"1028\":true}},\"world\":{\"vars\":{\"1028\":0}},\"catalog\":["
            + "{\"id\":\"dissolve\",\"entry\":\"start\",\"nodes\":{\"start\":{\"transitions\":[{\"automatic\":true,\"commands\":[{\"type\":\"screen.picture\",\"args\":{\"mode\":\"dissolve\",\"ticks\":" + ticks + "},\"await\":false}],\"end\":\"complete\"}]}}},"
            + "{\"id\":\"clock\",\"entry\":\"start\",\"nodes\":{\"start\":{\"transitions\":[{\"automatic\":true,\"effects\":[{\"op\":\"add\",\"path\":[\"vars\",\"1028\"],\"value\":1}],\"commands\":[{\"type\":\"wait\",\"args\":{\"ticks\":1},\"await\":true}],\"to\":\"start\"}]}}}]}";
        var (field, state, _, _) = Open(assets, item.GetProperty("field").GetInt32(), program); var picture = _picture ?? throw new Exception("The dissolving field has no screen picture.");
        if (!picture.Captures || picture.Current != null) throw new Exception("The fe 9b field did not install an empty displayed-frame picture.");
        field.PrepareEnvironment(); if (field.SetAmbientLight(Colors.White) != Error.Ok) throw new Exception("Cannot light the checked field.");
        Aabb? bounds = null;
        foreach (var node in field.FindChildren("*", "MeshInstance3D", true, false)) { var mesh = (MeshInstance3D)node; if (mesh.Mesh == null) continue; var box = mesh.GlobalTransform * mesh.GetAabb(); bounds = bounds is { } known ? known.Merge(box) : box; }
        if (bounds is not { } target) throw new Exception("The dissolving field has no geometry.");
        float reach = Math.Max(target.Size.X, Math.Max(target.Size.Y, target.Size.Z)) * .8f + 1;
        field.Camera.Far = reach * 4 + 100; field.Camera.LookAtFromPosition(target.GetCenter() + new Vector3(.4f, .6f, .7f).Normalized() * reach, target.GetCenter(), Vector3.Up);
        if (field.SetScreenBackground(new Color(.25f, .45f, .35f)) != Error.Ok) throw new Exception("Cannot colour the checked field.");
        _events.Start(1); _events.Drain();
        long Clock() => state.Variables.Read(1028, true);
        void Step() { if (picture.Frozen) { picture.EndTick(); return; } _events.AdvanceTick(); picture.EndTick(); field.AdvancePresentation(); }
        Step(); var before = await Frame("dissolve-before");
        int lit = 0; for (int y = 0; y < before.GetHeight(); y += 8) for (int x = 0; x < before.GetWidth(); x += 8) if (before.GetPixel(x, y).V > .1f) lit++;
        if (lit < 64) throw new Exception("The dissolving field draws nothing.");
        _events.Start(0); _events.Drain();
        // The request is served after the frame that stored it: the picture is that drawn frame.
        Step(); if (picture.Shown || picture.Idle || picture.Current == null) throw new Exception("fe 9b did not take the displayed frame when it was served.");
        int Compare(Image shown, int brightness, float returned)
        {
            var frame = picture.GetViewport().GetScreenTransform() * picture.GetGlobalTransformWithCanvas() * picture.Frame; int checkedPixels = 0; float scale = brightness / 128f;
            for (int y = (int)frame.Position.Y + 3; y < frame.End.Y - 1; y += 9) for (int x = (int)frame.Position.X + 3; x < frame.End.X - 1; x += 9)
            {
                var got = shown.GetPixel(x, y); var was = before.GetPixel(x, y);
                for (int channel = 0; channel < 3; channel++)
                {
                    float value = Math.Min(1, was[channel] * scale + was[channel] * returned);
                    if (Math.Abs(got[channel] - value) > 2.5f / 255) throw new Exception($"dissolve pixel ({x},{y}) channel {channel} is {got[channel] * 255:0.#}, retail adds to {value * 255:0.#} at brightness {brightness}.");
                }
                checkedPixels++;
            }
            return checkedPixels;
        }
        var sequence = item.GetProperty("frames"); long ran = Clock();
        for (int index = 0; index < sequence.GetArrayLength(); index++, frames++)
        {
            bool alone = picture.Frozen; Step(); int wanted = sequence[index][0].GetInt32(); bool still = sequence[index][1].GetInt32() != 0;
            if (!picture.Shown || picture.Brightness != wanted || alone != still) throw new Exception($"dissolve frame {index}: brightness {picture.Brightness} shown={picture.Shown} still={alone}, retail draws {wanted} still={still}.");
            if (Clock() != ran + (still ? 0 : 1)) throw new Exception($"dissolve frame {index}: scripts ran {Clock() - ran} ticks.");
            ran = Clock();
            if (index == 2) samples += Compare(await Frame("dissolve-alone"), 0x80, 0);
            if (index == 4 + ticks / 2 && ticks > 8)
            {
                float returned = 1 - field.ScreenFade.Color.A; if (picture.Brightness is <= 0 or >= 0x80 || returned is <= 0 or >= 1) throw new Exception("The dissolving frame is not between its ends.");
                samples += Compare(await Frame("dissolve-leaving"), picture.Brightness, returned);
            }
        }
        Step(); if (picture.Shown || !picture.Idle) throw new Exception("The dissolved frame outlived its fade.");
        for (int settle = 0; settle < ticks + 2; settle++) Step();
        if (field.ScreenFade.Color.A != 0) throw new Exception("The field did not return after the dissolve.");
        GD.Print($"XENO_SCREEN_DISSOLVE_RUN field={item.GetProperty("field").GetInt32()} ticks={ticks} frames={frames} samples={samples}");
        field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        return (frames, samples);
    }
    /// <summary>fe 9d / fe 9c: every frame's brightness against the retail loop, and the drawn pixels against the picture.</summary>
    private async System.Threading.Tasks.Task<(int Frames, int Samples)> Picture(XenogearsAssets assets, JsonElement item)
    {
        string name = item.GetProperty("picture").GetString()!; int frames = 0, samples = 0, run = 0;
        using var expected = Image.LoadFromFile(item.GetProperty("texture").GetString()!); expected.Convert(Image.Format.Rgb8);
        foreach (var timing in item.GetProperty("runs").EnumerateArray())
        {
            int fadeIn = timing.GetProperty("fade_in").GetInt32(), hold = timing.GetProperty("hold").GetInt32(), fadeOut = timing.GetProperty("fade_out").GetInt32();
            static string Flow(string id, string commands) => "{\"id\":\"" + id + "\",\"entry\":\"start\",\"nodes\":{\"start\":{\"transitions\":[{\"automatic\":true,\"effects\":[{\"op\":\"add\",\"path\":[\"vars\",\"1028\"],\"value\":1}],\"commands\":[" + commands + "],\"end\":\"complete\"}]}}}";
            string program = "{\"source\":{\"variable_signed\":{\"1028\":true}},\"world\":{\"vars\":{\"1028\":0}},\"catalog\":["
                + Flow("upload", "{\"type\":\"screen.picture.load\",\"args\":{\"picture\":\"" + name + "\"},\"await\":false}") + ","
                + Flow("in", "{\"type\":\"screen.picture\",\"args\":{\"mode\":\"in\",\"ticks\":" + fadeIn + "},\"await\":false}") + ","
                + Flow("out", "{\"type\":\"screen.picture\",\"args\":{\"mode\":\"out\",\"ticks\":" + fadeOut + "},\"await\":false}") + ","
                + "{\"id\":\"clock\",\"entry\":\"start\",\"nodes\":{\"start\":{\"transitions\":[{\"automatic\":true,\"effects\":[{\"op\":\"add\",\"path\":[\"vars\",\"1028\"],\"value\":16}],\"commands\":[{\"type\":\"wait\",\"args\":{\"ticks\":1},\"await\":true}],\"to\":\"start\"}]}}}]}";
            var (field, state, _, _) = Open(assets, item.GetProperty("field").GetInt32(), program); var picture = _picture ?? throw new Exception("The field's screen pictures were not bound.");
            // Look at the whole field, lit flat, so the fade under the picture is visible.
            field.PrepareEnvironment(); if (field.SetAmbientLight(Colors.White) != Error.Ok) throw new Exception("Cannot light the checked field.");
            Aabb? bounds = null;
            foreach (var node in field.FindChildren("*", "MeshInstance3D", true, false)) { var mesh = (MeshInstance3D)node; if (mesh.Mesh == null) continue; var box = mesh.GlobalTransform * mesh.GetAabb(); bounds = bounds is { } known ? known.Merge(box) : box; }
            if (bounds is not { } target) throw new Exception("The picture field has no geometry.");
            float reach = Math.Max(target.Size.X, Math.Max(target.Size.Y, target.Size.Z)) * .8f + 1;
            field.Camera.Far = reach * 4 + 100; field.Camera.LookAtFromPosition(target.GetCenter() + new Vector3(.4f, .6f, .7f).Normalized() * reach, target.GetCenter(), Vector3.Up);
            // This field is a dark room; a plain backdrop makes every sample of the frame take part in the fade.
            if (field.SetScreenBackground(new Color(.25f, .45f, .35f)) != Error.Ok) throw new Exception("Cannot colour the checked field.");
            if (picture.Shown || !picture.Idle) throw new Exception("A screen picture was live before its request.");
            // The clock flow counts the ticks in which scripts ran: 16 a tick.
            _events.Start(3); _events.Drain();
            long Clock() => state.Variables.Read(1028, true) >> 4;
            void Step() { if (picture.Frozen) { picture.EndTick(); return; } _events.AdvanceTick(); picture.EndTick(); field.AdvancePresentation(); }
            Step(); var before = await Frame($"picture-{run}-before");
            int lit = 0; for (int y = 0; y < before.GetHeight(); y += 8) for (int x = 0; x < before.GetWidth(); x += 8) if (before.GetPixel(x, y).V > .1f) lit++;
            if (lit < 64) throw new Exception("The picture field draws nothing to fade.");
            _events.Start(0); _events.Drain(); _events.Start(1); _events.Drain();
            // The frame that stored the request is drawn without the picture.
            Step(); if (picture.Shown || picture.Idle) throw new Exception("A picture request was served inside its own frame.");
            var sequence = timing.GetProperty("frames"); int index = 0; long ran = Clock();
            int Compare(Image shown, int brightness, float visible)
            {
                var frame = picture.GetViewport().GetScreenTransform() * picture.GetGlobalTransformWithCanvas() * picture.Frame; int checkedPixels = 0; float scale = brightness / 128f; bool linear = field.DialogueLayer.TextureFilter == CanvasItem.TextureFilterEnum.Linear;
                for (int y = 4; y < 224; y += 8) for (int x = 4; x < 320; x += 8)
                {
                    // The frame is fitted to the display, so a screen pixel filters the four texels around its centre.
                    var point = (frame.Position + new Vector2(x + .5f, y + .5f) * frame.Size / new Vector2(320, 224)).Floor();
                    var texel = (point + new Vector2(.5f, .5f) - frame.Position) * new Vector2(320, 224) / frame.Size - new Vector2(.5f, .5f); var corner = texel.Floor(); var weight = texel - corner;
                    Color Texel(int dx, int dy) => expected.GetPixel(Math.Clamp((int)corner.X + dx, 0, 319), Math.Clamp((int)corner.Y + dy, 0, 223));
                    var wanted = linear ? Texel(0, 0).Lerp(Texel(1, 0), weight.X).Lerp(Texel(0, 1).Lerp(Texel(1, 1), weight.X), weight.Y) : expected.GetPixel(Math.Clamp((int)Math.Round(texel.X), 0, 319), Math.Clamp((int)Math.Round(texel.Y), 0, 223));
                    var got = shown.GetPixel((int)point.X, (int)point.Y); var under = before.GetPixel((int)point.X, (int)point.Y) * visible;
                    for (int channel = 0; channel < 3; channel++)
                    {
                        float value = Math.Min(1, wanted[channel] * scale + under[channel]);
                        if (Math.Abs(got[channel] - value) > 2.5f / 255) throw new Exception($"run {run}: picture pixel ({x},{y}) channel {channel} is {got[channel] * 255:0.#}, retail adds to {value * 255:0.#} at brightness {brightness}.");
                    }
                    checkedPixels++;
                }
                return checkedPixels;
            }
            async System.Threading.Tasks.Task Play(int count, string stage)
            {
                for (int frame = 0; frame < count; frame++, index++, frames++)
                {
                    bool alone = picture.Frozen; Step(); int wanted = sequence[index][0].GetInt32(); bool still = sequence[index][1].GetInt32() != 0;
                    if (!picture.Shown || picture.Brightness != wanted || alone != still) throw new Exception($"run {run} {stage} frame {frame}: brightness {picture.Brightness} shown={picture.Shown} still={alone}, retail draws {wanted} still={still}.");
                    if (still && Clock() != ran) throw new Exception($"run {run}: scripts ran while the picture was drawn alone.");
                    if (!still) { if (Clock() != ran + 1) throw new Exception($"run {run} {stage} frame {frame}: scripts ran {Clock() - ran} ticks in one picture frame."); }
                    ran = Clock();
                }
            }
            await Play(fadeIn, "in");
            {
                await Play(hold - 1, "hold");
                // The field has faded to black: the frame is the picture alone at the held brightness.
                if (fadeIn > 1) samples += Compare(await Frame($"picture-{run}-held"), picture.Brightness, 0);
                else if (field.ScreenFade.Color.A < 1) throw new Exception("The field did not fade out under the picture.");
            }
            // The last held frame is the one whose scripts ask for the picture to leave.
            _events.Start(2); _events.Drain(); await Play(1, "hold");
            await Play(4, "alone"); samples += Compare(await Frame($"picture-{run}-alone"), 0x80, 0);
            await Play(fadeOut - 1, "out");
            if (fadeOut > 8)
            {
                // Part-way out the frame is the returning field plus the dimmed picture.
                float returned = 1 - field.ScreenFade.Color.A; if (picture.Brightness is <= 0 or >= 0x80 || returned is <= 0 or >= 1) throw new Exception("The leaving picture is not between its ends.");
                samples += Compare(await Frame($"picture-{run}-leaving"), picture.Brightness, returned);
            }
            // A request made during the fade is dropped with the mode register; the next frame has no picture.
            _events.Start(1); _events.Drain(); await Play(1, "out");
            Step(); frames++;
            if (picture.Shown || !picture.Idle || picture.Brightness != 0) throw new Exception($"run {run}: the picture outlived its fade.");
            for (int settle = 0; settle < fadeOut + 2; settle++) Step();
            if (field.ScreenFade.Color.A != 0 || picture.Shown) throw new Exception($"run {run}: the field did not return.");
            var after = await Frame($"picture-{run}-after"); int different = 0;
            for (int y = 0; y < after.GetHeight(); y += 4) for (int x = 0; x < after.GetWidth(); x += 4) if (!after.GetPixel(x, y).IsEqualApprox(before.GetPixel(x, y))) different++;
            if (different != 0) throw new Exception($"run {run}: {different} samples differ once the picture has gone.");
            GD.Print($"XENO_SCREEN_PICTURE_RUN in={fadeIn} hold={hold} out={fadeOut} frames={index} lit_field_samples={lit}");
            field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); run++;
        }
        return (frames, samples);
    }
    private async System.Threading.Tasks.Task<(int Pictures, int Bytes)> Case(XenogearsAssets assets, JsonElement item)
    {
        string name = item.GetProperty("name").GetString()!;
        string program = "{\"source\":{\"variable_signed\":{\"1028\":true,\"1030\":true}},\"world\":{\"vars\":{\"1028\":0,\"1030\":0}},\"catalog\":" + item.GetProperty("flows").GetRawText() + "}";
        var (field, state, fades, textures) = Open(assets, item.GetProperty("field").GetInt32(), program);
        var original = new Dictionary<StandardMaterial3D, Texture2D?>(); foreach (var material in field.Materials) original[material] = material.AlbedoTexture;
        // Look at the geometry that samples the checked pictures, lit flat.
        var watched = new HashSet<Texture2D>(); foreach (var view in item.GetProperty("view").EnumerateArray()) { watched.Add(textures[view.GetString()!]); if (field.TextureStripTexture(view.GetString()!) is { } strip) watched.Add(strip); }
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
        // Strip animations advance with the presentation clock.
        if (item.TryGetProperty("ticks", out var presented)) for (int tick = presented.GetInt32(); tick > 0; tick--) field.AdvancePresentation();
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
            else if (check.TryGetProperty("region", out var region))
            {
                // A picture several rectangles share is redrawn in place: the texture every material samples holds the copies.
                foreach (var material in field.Materials) if (material.AlbedoTexture == source) users++;
                if (users == 0) throw new Exception(name + ": no material shows the copied picture.");
                using var expected = Image.LoadFromFile(region.GetString()!); expected.Convert(Image.Format.Rgba8);
                using var live = source.GetImage(); if (live.HasMipmaps()) live.ClearMipmaps(); live.Convert(Image.Format.Rgba8);
                var kept = _regions?.Pixels(source) ?? throw new Exception(name + ": the picture has no installed regions.");
                byte[] wanted = expected.GetData(), shown = live.GetData(), held = kept.GetData();
                if (wanted.Length != shown.Length || wanted.Length != held.Length) throw new Exception(name + ": copied picture size differs.");
                for (int offset = 0; offset < wanted.Length; offset++) if (wanted[offset] != shown[offset] || wanted[offset] != held[offset]) throw new Exception($"{name}: pixel byte {offset} is {shown[offset]} (kept {held[offset]}), VRAM decodes {wanted[offset]}.");
                bytes += wanted.Length;
            }
            else if (check.TryGetProperty("strips", out var strips))
            {
                // Every animation that writes into this picture draws into the one texture its materials sample.
                var drawn = field.TextureStripTexture(check.GetProperty("texture").GetString()!) ?? throw new Exception(name + ": the scene draws no strips into " + check.GetProperty("texture").GetString());
                foreach (var material in field.Materials) if (material.AlbedoTexture == drawn) users++;
                if (users == 0) throw new Exception(name + ": no material shows the strip picture.");
                using var expected = Image.LoadFromFile(strips.GetString()!); expected.Convert(Image.Format.Rgba8);
                using var actual = drawn.GetImage(); actual.Convert(Image.Format.Rgba8);
                byte[] wanted = expected.GetData(), shown = actual.GetData();
                if (wanted.Length != shown.Length) throw new Exception(name + ": strip picture size differs.");
                for (int offset = 0; offset < wanted.Length; offset++) if (wanted[offset] != shown[offset]) throw new Exception($"{name}: strip pixel byte {offset} is {shown[offset]}, VRAM decodes {wanted[offset]}.");
                bytes += wanted.Length;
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
