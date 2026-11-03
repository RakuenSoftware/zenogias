using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Wol.Engine;
using Wol.Engine.Display;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno.Tests;

public partial class ValidateFrontend : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        byte[]? preferences = FileAccess.FileExists(TitleLoop.Preferences) ? FileAccess.GetFileAsBytes(TitleLoop.Preferences) : null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); var display = GetNode<DisplaySettings>("/root/DisplaySettings"); display.SetProcess(false); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            var program = assets.EventProgram; var runtime = new WorldEventRuntime(program["catalog"].AsGodotArray(), program["actions"].AsGodotDictionary()); var state = runtime.Dispatch(runtime.InitialState(program["world"].AsGodotDictionary()), "boot")["state"].AsGodotDictionary(); var movies = new List<string>(); var types = new HashSet<string>();
            for (int tick = 0; tick < 6000 && movies.Count < 4; tick++)
            {
                // No confirm: exercise source idle deadlines rather than fabricating menu results.
                var result = runtime.AdvanceTicks(state); if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString()); state = result["state"].AsGodotDictionary();
                foreach (var value in state["outbox"].AsGodotArray().Duplicate(true))
                {
                    var command = value.AsGodotDictionary(); string type = command["type"].AsString(); types.Add(type); if (type is "wait" or "menu.open") continue;
                    if (type == "movie.play") movies.Add(command["args"].AsGodotDictionary().GetValueOrDefault("asset", "opening_movie").AsString());
                    result = runtime.CompleteCommand(state, command["id"].AsString()); if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString()); state = result["state"].AsGodotDictionary();
                }
            }
            if (!movies.SequenceEqual(new[] { "boot_movie", "opening_movie", "stars_movie", "opening_movie" })) throw new InvalidOperationException("Attract order differs: " + string.Join(",", movies));
            GD.Print("XENO_CSHARP_ATTRACT_PASS logos=1 rotation=Eldridge,Stars,Eldridge source_idle_deadlines=1");
            await GetNode<SceneManager>("/root/SceneManager").ChangeScene("res://scenes/title/title.tscn", 0); var title = (TitleScreen)GetTree().CurrentScene; title.SetMenuVisible(true);
            loop.SceneTickHz = 30; title.FadeScreen("out", 16); title.FadeTween!.CustomStep(.27);
            float halfFade = title.GetNode<ColorRect>("Fade").Color.A; if (halfFade < .45f || halfFade > .6f) throw new InvalidOperationException("Title fade used render ticks instead of source ticks."); title.FadeTween.Kill(); title.GetNode<ColorRect>("Fade").Color = new Color(0, 0, 0, 0);
            if (title.Menu.GetChildCount() != 4) throw new InvalidOperationException("Title menu lost a choice."); var scale = title.Menu.Size / new Vector2(320, 224);
            for (int index = 0; index < 4; index++)
            {
                var button = title.Menu.GetChild<Button>(index); if (Math.Abs(button.Position.X / scale.X - 64) > 6) throw new InvalidOperationException("Choice left the shared visual path."); if (index > 0 && !Mathf.IsEqualApprox((button.Position.Y - title.Menu.GetChild<Button>(index - 1).Position.Y) / scale.Y, 20)) throw new InvalidOperationException("Menu vertical rhythm changed.");
            }
            title.Menu.GetNode<Button>("Settings").EmitSignal(BaseButton.SignalName.Pressed); if (!title.Settings.Visible || !loop.Paused) throw new InvalidOperationException("Settings did not pause events.");
            var sprites = title.GetNode<CheckButton>("Settings/Scroll/Options/EnhancedSprites"); sprites.SetPressedNoSignal(false); sprites.EmitSignal(BaseButton.SignalName.Toggled, false);
            if (assets.EnhanceSprites) throw new InvalidOperationException("Sprite enhancement toggle did not apply.");
            var graphics = title.GetNode<GraphicsSettings>("Settings/Scroll/Options/Graphics"); var rates = graphics.GetNode<OptionButton>("FrameLimit");
            foreach (var test in new[] { (60d, new[] { 0, 30, 60 }), (120d, new[] { 0, 30, 60, 120 }), (240d, new[] { 0, 30, 60, 120, 240 }), (59.94, new[] { 0, 30, 60 }), (-1d, new[] { 0 }) })
            {
                if (!display.AvailableFrameRates(test.Item1).SequenceEqual(test.Item2)) throw new InvalidOperationException("Unverified display rate offered."); display.DisplayRefresh = test.Item1; display.FrameLimit = 0; display.EmitSignal(DisplaySettings.SignalName.DisplayRatesChanged); var offered = new List<int>(); for (int index = 0; index < rates.ItemCount; index++) offered.Add(rates.GetItemId(index)); if (!offered.SequenceEqual(test.Item2)) throw new InvalidOperationException("Actual dropdown differs from supported modes.");
            }
            display.UpdateDisplayRate(); graphics.Refresh();
            var interpolation = graphics.GetNode<CheckButton>("Interpolation"); interpolation.SetPressedNoSignal(false); interpolation.EmitSignal(BaseButton.SignalName.Toggled,false);
            if (display.InterpolateFrames || GetNode<SceneManager>("/root/SceneManager").PresentationInterpolation) throw new InvalidOperationException("Shared frame interpolation toggle did not apply.");
            graphics.GetNode<OptionButton>("MSAA").EmitSignal(OptionButton.SignalName.ItemSelected, 3L); graphics.GetNode<OptionButton>("Anisotropy").EmitSignal(OptionButton.SignalName.ItemSelected, 4L); graphics.GetNode<Godot.Range>("RenderScale").Value = 150;
            if (GetTree().Root.Msaa3D != Viewport.Msaa.Msaa8X || GetTree().Root.Get("anisotropic_filtering_level").AsInt32() != 4 || !Mathf.IsEqualApprox(GetTree().Root.Scaling3DScale, 1.5f) || Godot.Engine.PhysicsTicksPerSecond != 60) throw new InvalidOperationException("Native quality or fixed simulation changed.");
            var resolution = graphics.GetNode<OptionButton>("Resolution"); if (DisplayServer.GetName() == "headless" ? !resolution.Disabled : resolution.ItemCount != display.AvailableResolutions.Count) throw new InvalidOperationException("Resolution list contains unverified modes.");
            title.GetNode<Godot.Range>("Settings/Scroll/Options/Volume").Value = 35; if (!Mathf.IsEqualApprox(loop.Volume, .35f)) throw new InvalidOperationException("Volume did not apply."); title.Settings.EmitSignal(AcceptDialog.SignalName.Confirmed);
            using (var config = new ConfigFile()) { if (config.Load(TitleLoop.Preferences) != Error.Ok || config.GetValue("graphics", "interpolate_frames", true).AsBool() || config.GetValue("xeno", "enhance_sprites", true).AsBool() || config.GetValue("graphics", "msaa").AsInt32() != 3 || config.GetValue("display", "resolution").AsVector2I() != display.WindowResolution) throw new InvalidOperationException("Preferences did not persist."); }
            await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(title); loop.Paused = true; loop.ActiveMovie = new() { ["args"] = new GDictionary { ["asset"] = "opening_movie", ["frames"] = 0 } };
            foreach (var dimensions in new[] { new Vector2I(3840, 2160), new(1920, 1200), new(3440, 1440), new(900, 1200), new(1237, 811) })
            {
                var viewport = new SubViewport { Size = dimensions, RenderTargetUpdateMode = SubViewport.UpdateMode.Always }; AddChild(viewport); var movie = GD.Load<PackedScene>("res://scenes/movie/boot.tscn").Instantiate<MovieView>(); viewport.AddChild(movie); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var rect = movie.Player.GetGlobalRect(); float width = Math.Min(dimensions.X, dimensions.Y * 4f / 3); if (Math.Abs(rect.Size.X - width) > 2 || Math.Abs(rect.Size.Y - width * 3 / 4) > 2 || rect.GetCenter().DistanceTo((Vector2)dimensions / 2) > 3) throw new InvalidOperationException("Movie lost centered 4:3 framing at " + dimensions);
                await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(viewport);
            }
            loop.ActiveMovie.Clear(); GD.Print("XENO_CSHARP_FRONTEND_PASS menu=4 settings=1 aa_aniso=1 verified_refresh_rates=1 resolutions=1 preference_roundtrip=1 movie_aspects=5");
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); return; }
        finally { if (preferences != null) { using var file = FileAccess.Open(TitleLoop.Preferences, FileAccess.ModeFlags.Write); file.StoreBuffer(preferences); } else DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(TitleLoop.Preferences)); }
        GetTree().Quit();
    }
}
