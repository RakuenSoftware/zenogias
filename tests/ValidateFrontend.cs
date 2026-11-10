using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Wol.Engine;
using Wol.Engine.Controls;
using Wol.Engine.Display;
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
            TitleSequenceContracts.Run(ProjectSettings.GlobalizePath(assets.ResolvedAssets["title_events"]));
            await GetNode<SceneManager>("/root/SceneManager").ChangeScene("res://scenes/title/title.tscn", 0); var title = (TitleScreen)GetTree().CurrentScene; title.SetMenuVisible(true);
            loop.SceneTickHz = 30; title.FadeScreen("out", 16); title.FadeTween!.CustomStep(.27);
            float halfFade = title.GetNode<ColorRect>("Fade").Color.A; if (halfFade < .45f || halfFade > .6f) throw new InvalidOperationException("Title fade used render ticks instead of source ticks."); title.FadeTween.Kill(); title.GetNode<ColorRect>("Fade").Color = new Color(0, 0, 0, 0);
            if (title.Menu.GetChildCount() != 4) throw new InvalidOperationException("Title menu lost a choice."); var scale = title.Menu.Size / new Vector2(320, 224);
            for (int index = 0; index < 4; index++)
            {
                var button = title.Menu.GetChild<Button>(index); if (Math.Abs(button.Position.X / scale.X - 64) > 6) throw new InvalidOperationException("Choice left the shared visual path."); if (index > 0 && !Mathf.IsEqualApprox((button.Position.Y - title.Menu.GetChild<Button>(index - 1).Position.Y) / scale.Y, 20)) throw new InvalidOperationException("Menu vertical rhythm changed.");
            }
            title.Menu.GetNode<Button>("Settings").EmitSignal(BaseButton.SignalName.Pressed); if (!title.Settings.Visible || !loop.Paused) throw new InvalidOperationException("Settings did not pause events.");
            var graphics = title.GetNode<GraphicsSettings>("Settings/Scroll/Options/Graphics");
            var artToggle = graphics.GetNode<CheckButton>("EnhanceSprites"); var textToggle = graphics.GetNode<CheckButton>("EnhanceText");
            artToggle.SetPressedNoSignal(false); artToggle.EmitSignal(BaseButton.SignalName.Toggled, false);
            if (assets.SpriteScaling.Enlarges || !assets.TextScaling.Enlarges || !graphics.GetNode<OptionButton>("SpriteScale").Disabled) throw new InvalidOperationException("Enhanced 2D art toggle did not apply independently.");
            textToggle.SetPressedNoSignal(false); textToggle.EmitSignal(BaseButton.SignalName.Toggled, false);
            if (assets.TextScaling.Enlarges || assets.SpriteScaling.Enlarges) throw new InvalidOperationException("Enhanced text toggle did not apply.");
            artToggle.EmitSignal(BaseButton.SignalName.Toggled, true);
            if (!assets.SpriteScaling.Enlarges || assets.TextScaling.Enlarges) throw new InvalidOperationException("Enhanced 2D art re-enabled text.");
            textToggle.EmitSignal(BaseButton.SignalName.Toggled, true);
            if (assets.SpriteScaling != new TextureScaling(2, false) || assets.TextScaling != new TextureScaling(4, true)) throw new InvalidOperationException("Enhanced defaults are not 2x art and 4x text."); var rates = graphics.GetNode<OptionButton>("FrameLimit");
            if (graphics.HasNode("PaperWhite") || graphics.HasNode("Peak") || graphics.GetNode<CheckButton>("HDR").Text != "Automatic") throw new InvalidOperationException("Xeno still exposes manual HDR luminance controls.");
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
            // The shared controls panel: Jump rebinds to J through it, the key it had goes, and Reset brings it back.
            var controls = title.GetNode<ControlsSettings>("Settings/Scroll/Options/Controls"); var jumpKey = controls.GetNode<Button>("Bindings/field_jump_Keyboard_0"); jumpKey.EmitSignal(BaseButton.SignalName.Pressed);
            GetTree().Root.PushInput(new InputEventKey { PhysicalKeycode = Key.J, Keycode = Key.J, Pressed = true }); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            bool HasKey(string action, Key key) => InputMap.ActionGetEvents(action).Any(e => e is InputEventKey k && k.PhysicalKeycode == key);
            if (controls.Waiting || !HasKey("field_jump", Key.J) || HasKey("field_jump", Key.X) || !title.Settings.Visible) throw new InvalidOperationException("The controls panel did not rebind Jump.");
            // With --capture=DIR on a display, the panel as rebound is saved for review.
            foreach (string argument in OS.GetCmdlineUserArgs())
                if (argument.StartsWith("--capture=") && DisplayServer.GetName() != "headless")
                {
                    DirAccess.MakeDirRecursiveAbsolute(argument[10..]);
                    for (int frame=0;frame<4;frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    using (var image = GetViewport().GetTexture().GetImage()) { image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(argument[10..] + "/settings_graphics.png"); }
                    var scroll = title.GetNode<ScrollContainer>("Settings/Scroll"); scroll.ScrollVertical = (int)controls.Position.Y - 40; for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    DirAccess.MakeDirRecursiveAbsolute(argument[10..]); GetViewport().GetTexture().GetImage().SavePng(argument[10..] + "/settings_controls.png");
                }
            controls.GetNode<Button>("Reset").EmitSignal(BaseButton.SignalName.Pressed); if (!HasKey("field_jump", Key.X) || HasKey("field_jump", Key.J)) throw new InvalidOperationException("Reset did not restore Jump.");
            title.GetNode<Godot.Range>("Settings/Scroll/Options/Volume").Value = 35; if (!Mathf.IsEqualApprox(loop.Volume, .35f)) throw new InvalidOperationException("Volume did not apply."); title.Settings.EmitSignal(AcceptDialog.SignalName.Confirmed);
            using (var config = new ConfigFile()) { if (config.Load(TitleLoop.Preferences) != Error.Ok || config.GetValue("graphics", "interpolate_frames", true).AsBool() || config.HasSectionKey("xeno", "enhance_sprites") || !config.GetValue("graphics", "enhance_sprites", false).AsBool() || !config.GetValue("graphics", "enhance_text", false).AsBool() || config.GetValue("graphics", "sprite_scale").AsInt32() != 2 || config.GetValue("graphics", "font_scale").AsInt32() != 4 || config.GetValue("graphics", "msaa").AsInt32() != 3 || config.GetValue("display", "resolution").AsVector2I() != display.WindowResolution) throw new InvalidOperationException("Preferences did not persist."); }
            await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(title); loop.Paused = true;
            foreach (var dimensions in new[] { new Vector2I(3840, 2160), new(1920, 1200), new(3440, 1440), new(900, 1200), new(1237, 811) })
            {
                var viewport = new SubViewport { Size = dimensions, RenderTargetUpdateMode = SubViewport.UpdateMode.Always }; AddChild(viewport); var movie = GD.Load<PackedScene>("res://scenes/movie/boot.tscn").Instantiate<MovieView>(); viewport.AddChild(movie); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var rect = movie.Player.GetGlobalRect(); float width = Math.Min(dimensions.X, dimensions.Y * 4f / 3); if (Math.Abs(rect.Size.X - width) > 2 || Math.Abs(rect.Size.Y - width * 3 / 4) > 2 || rect.GetCenter().DistanceTo((Vector2)dimensions / 2) > 3) throw new InvalidOperationException("Movie lost centered 4:3 framing at " + dimensions);
                await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(viewport);
            }
            GD.Print("XENO_CSHARP_FRONTEND_PASS menu=4 settings=1 controls=1 aa_aniso=1 verified_refresh_rates=1 resolutions=1 preference_roundtrip=1 movie_aspects=5");
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); return; }
        finally { if (preferences != null) { using var file = FileAccess.Open(TitleLoop.Preferences, FileAccess.ModeFlags.Write); file.StoreBuffer(preferences); } else DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(TitleLoop.Preferences)); }
        GetTree().Quit();
    }
}
