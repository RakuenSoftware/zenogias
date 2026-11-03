using Godot;
using System.Collections.Generic;

namespace Xeno;

public partial class MovieView : Control
{
    public VideoStreamPlayer Player = null!;
    public bool Leaving, Skippable = true;
    public int FrameLimit;
    private TitleLoop _loop = null!;
    private XenogearsAssets _assets = null!;
    public override void _Ready()
    {
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); Player = GetNode<VideoStreamPlayer>("Frame/Aspect/Player");
        if (_assets.Failure != "") { var message = GetNode<Label>("Message"); message.Text = _assets.Failure; message.Show(); return; }
        if (_loop.ActiveMovie.Count == 0) return; var args = _loop.ActiveMovie["args"].AsGodotDictionary(); string asset = args.GetValueOrDefault("asset", "opening_movie").AsString();
        Player.Stream = asset switch { "boot_movie" => _assets.BootMovie, "stars_movie" => _assets.StarsMovie, "opening_movie" => _assets.OpeningMovie, _ => _assets.ResolvedAssets.ContainsKey(asset) ? new VideoStreamTheora { File = _assets.ResolvedAssets[asset].AsString() } : null };
        if (Player.Stream == null) { _loop.FieldFailed("Missing installed movie " + asset); return; }
        FrameLimit = args.GetValueOrDefault("frames", 0).AsInt32(); if (FrameLimit > 0) FrameLimit -= args.GetValueOrDefault("first_frame", 1).AsInt32() - 1;
        Skippable = args.GetValueOrDefault("skippable", true).AsBool(); Player.Finished += OnFinished; Player.Play();
    }
    public override void _PhysicsProcess(double delta) { if (FrameLimit > 0 && Player.StreamPosition * 15 >= FrameLimit) OnFinished(); }
    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Skippable || Leaving || @event.IsEcho() || _assets.Failure != "") return;
        if (@event.IsActionPressed("ui_accept") || @event is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Start }) { GetViewport().SetInputAsHandled(); OnFinished(); }
    }
    public void OnFinished() { if (Leaving) return; Leaving = true; Player.Stop(); _loop.MovieFinished(); }
}
