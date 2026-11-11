using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Runs texture copies, the mode-5 old frame and a texture movie through the live VRAM composer of installed
/// fields and compares every composed picture, read back from its texture, with the VRAM simulation's pixels.</summary>
public partial class ValidateVramPictures : Node, IFlowPresentation<XenoPresentation>
{
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    private string _capture = "";
    private XenoVramPictures _vram = null!;
    private XenoFieldState _state = null!;
    public void Present(in PresentationReceipt receipt, in XenoPresentation command)
    {
        if (command.Execute(_events.World, receipt) != Error.Ok) throw new Exception("A bound VRAM command failed.");
        if (receipt.Awaited && !command.OwnsCompletion && !_events.Complete(receipt)) throw new Exception("An immediate command lost its owner.");
    }
    public void Cancel(in PresentationReceipt receipt) => _vram?.Cancel(receipt);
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
            int cases = 0, pictures = 0; long pixels = 0;
            foreach (var item in fixture.RootElement.GetProperty("cases").EnumerateArray()) { var (count, bytes) = await Case(assets, item); cases++; pictures += count; pixels += bytes / 4; }
            var (movieChecks, moviePixels, started, stopped, stopTick) = await MovieCase(assets, fixture.RootElement.GetProperty("movie"));
            GD.Print($"XENO_VRAM_PICTURES_PASS cases={cases + 1} pictures={pictures + movieChecks} exact_pixels={pixels + moviePixels} movie_started_tick={started} movie_stopped_tick={stopped} stop_resumed_tick={stopTick}");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    private (FieldScene Field, Dictionary<string, Texture2D> Textures) Open(XenogearsAssets assets, int id, string program)
    {
        using var content = assets.FieldContent(id); if (content.Count == 0) throw new Exception("Missing installed field " + id);
        using var document = content["document"].AsGodotDictionary(); using var textures = content["textures"].AsGodotDictionary();
        var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        if (field.LoadField(document, textures) != Error.Ok) throw new Exception("Installed field " + id + " failed to load.");
        var named = new Dictionary<string, Texture2D>(); foreach (var pair in textures) named.Add(pair.Key.AsString(), (Texture2D)pair.Value.AsGodotObject());
        _vram = XenoVramPictures.Load(field, document, textures, assets.FieldData(document)) ?? throw new Exception("Field " + id + " installs no live-composed pictures.");
        using var source = JsonDocument.Parse(program); var catalog = source.RootElement.GetProperty("catalog");
        var bindings = new XenoSceneBindings(source.RootElement, field, _audio, static (_, _) => null) { Vram = _vram };
        var programs = new FlowProgram<XenoWorld, XenoPresentation>[catalog.GetArrayLength()];
        for (int slot = 0; slot < programs.Length; slot++) programs[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(catalog[slot], bindings, waitSignal: slot, observerSlot: slot);
        bindings.Seal(); var world = new XenoWorld(); var actor = new CharacterState(0) { Hp = 1, MaxHp = 1 }; world.Roster.AddInactive(actor); world.Roster.SetActive(new[] { 0 });
        _events = new(world, programs, this, bindings.ClockObservers); bindings.Field.Events = _events; _state = bindings.Field;
        _vram.Complete = receipt => _events.Complete(receipt);
        return (field, named);
    }
    private void Tick() { _events.AdvanceTick(); var served = _vram.EndTick(); if (served != Error.Ok) throw new Exception("The VRAM composer failed a tick: " + served); }
    /// <summary>The picture now in a texture against the simulation's pixels; also the composer's own copy.</summary>
    private int Check(Dictionary<string, Texture2D> textures, string texture, string expectedPath, string label)
    {
        var expected = Image.LoadFromFile(expectedPath); expected.Convert(Image.Format.Rgba8);
        using var shown = textures[texture].GetImage(); shown.ClearMipmaps(); shown.Convert(Image.Format.Rgba8);
        if (_capture != "") shown.SavePng(_capture + "/shown-" + label + ".png");
        byte[] want = expected.GetData(), have = shown.GetData(), held = _vram.Pixels(texture) ?? throw new Exception("No composed picture " + texture);
        if (want.Length != have.Length) throw new Exception($"{label}: {texture} has the wrong size.");
        int differing = 0; for (int index = 0; index < want.Length; index += 4) if (want[index] != have[index] || want[index + 1] != have[index + 1] || want[index + 2] != have[index + 2] || want[index + 3] != have[index + 3] || want[index + 3] != held[index + 3] || want[index] != held[index]) differing++;
        if (differing != 0) throw new Exception($"{label}: {texture} differs from the VRAM simulation in {differing} pixels.");
        return want.Length;
    }
    private async System.Threading.Tasks.Task<(int, int)> Case(XenogearsAssets assets, JsonElement item)
    {
        string name = item.GetProperty("name").GetString()!; int id = item.GetProperty("field").GetInt32();
        // Fixed copies run through the bound textures.patch command; copies with variable operands are the composer's own entries.
        var patches = new List<string>(); foreach (var step in item.GetProperty("steps").EnumerateArray()) if (step.TryGetProperty("copy", out var copy) && !copy.GetString()!.Contains('.')) patches.Add(copy.GetString()!);
        var flows = new List<string>(); foreach (string patch in patches) flows.Add("{\"id\":\"copy-" + patch + "\",\"entry\":\"start\",\"nodes\":{\"start\":{\"transitions\":[{\"automatic\":true,\"commands\":[{\"type\":\"textures.patch\",\"args\":{\"patch\":\"" + patch + "\"},\"await\":false}],\"end\":\"complete\"}]}}}");
        var (field, textures) = Open(assets, id, "{\"source\":{\"variable_signed\":{}},\"world\":{\"vars\":{}},\"catalog\":[" + string.Join(",", flows) + "]}");
        foreach (var step in item.GetProperty("steps").EnumerateArray())
        {
            if (step.TryGetProperty("copy", out var copy))
            {
                string patch = copy.GetString()!; int slot = patches.IndexOf(patch);
                if (slot >= 0) { _events.Start(slot); _events.Drain(); }
                else if (_vram.Copy(patch) != Error.Ok) throw new Exception("Composed copy failed: " + patch);
            }
            else if (step.TryGetProperty("old_frame", out var frame)) { using var image = Image.LoadFromFile(frame.GetString()!); if (_vram.WriteOldFrame(image) != Error.Ok) throw new Exception("The old frame was not written."); }
            else if (step.TryGetProperty("display", out var display)) { string path = display.GetString()!; _vram.Display = () => Image.LoadFromFile(path); }
            else throw new Exception("Unknown VRAM step in " + name);
        }
        if (_vram.Flush() != Error.Ok) throw new Exception("The composed pictures failed to flush.");
        int count = 0, bytes = 0, index = 0;
        foreach (var check in item.GetProperty("checks").EnumerateArray()) { bytes += Check(textures, check.GetProperty("texture").GetString()!, check.GetProperty("expected").GetString()!, name + "-" + index++); count++; }
        await Show(field, name);
        field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); return (count, bytes);
    }
    private async System.Threading.Tasks.Task Show(FieldScene field, string name)
    {
        if (_capture == "") return;
        for (int frame = 0; frame < 3; frame++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage(); image.SavePng(_capture + "/capture-" + name + ".png");
    }
    private async System.Threading.Tasks.Task<(int, int, int, int, int)> MovieCase(XenogearsAssets assets, JsonElement item)
    {
        int id = item.GetProperty("field").GetInt32(); var (field, textures) = Open(assets, id, item.GetProperty("program").GetRawText());
        var checks = new Dictionary<int, JsonElement>(); foreach (var check in item.GetProperty("checks").EnumerateArray()) checks[check.GetProperty("tick").GetInt32()] = check;
        int last = 0; foreach (int tick in checks.Keys) last = Math.Max(last, tick);
        int started = -1, stopped = -1, count = 0, bytes = 0;
        _events.Start(0);
        for (int tick = 0; tick <= Math.Max(last, item.GetProperty("timing").GetProperty("stopped").GetInt32()) + 2; tick++)
        {
            _events.Drain(); Tick();
            if (started < 0 && _state.Variables.Read(1040, false) == 1) started = tick;
            if (stopped < 0 && _state.Variables.Read(1042, false) == 1) stopped = tick;
            if (!checks.TryGetValue(tick, out var check)) continue;
            if (_vram.MovieFrame != check.GetProperty("frame").GetInt32()) throw new Exception($"Tick {tick}: movie frame {_vram.MovieFrame}, expected {check.GetProperty("frame").GetInt32()}.");
            int index = 0; foreach (var picture in check.GetProperty("pictures").EnumerateArray()) { bytes += Check(textures, picture.GetProperty("texture").GetString()!, picture.GetProperty("expected").GetString()!, $"243-{tick}-{index++}"); count++; }
            if (tick == 60) await Show(field, "243-movie-60");
        }
        // fe 61 runs at tick 0 and resumes on tick 2; fe cc resumes two ticks after the last frame (written at the end of its tick).
        var timing = item.GetProperty("timing");
        if (started != timing.GetProperty("started").GetInt32() || stopped != timing.GetProperty("stopped").GetInt32()) throw new Exception($"Movie waits resumed at {started}/{stopped}, expected {timing.GetProperty("started").GetInt32()}/{timing.GetProperty("stopped").GetInt32()}.");
        if (_vram.MoviePlaying) throw new Exception("The movie outlived its last frame.");
        field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        // fe cb: the stop request ends the movie on the next pass of its loop and keeps the frame it wrote.
        (field, textures) = Open(assets, id, item.GetProperty("stop").GetRawText());
        _events.Start(0); int stopTick = -1, frameAtStop = -1;
        for (int tick = 0; tick < 40; tick++)
        {
            if (tick == 10) { _events.Start(1); }
            _events.Drain(); if (tick == 10) frameAtStop = _vram.MovieFrame; Tick();
            if (stopTick < 0 && _state.Variables.Read(1044, false) == 1) stopTick = tick;
        }
        if (_vram.MoviePlaying || frameAtStop < 0 || stopTick != 12) throw new Exception($"The stop request left the movie playing={_vram.MoviePlaying} frame={frameAtStop} resumed={stopTick}.");
        field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        return (count, bytes, started, stopped, stopTick);
    }
}
