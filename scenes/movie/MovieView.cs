using System;
using Godot;
using System.Collections.Generic;
using Wol.Engine.Flow;

namespace Xeno;

public partial class MovieView : Control
{
    public VideoStreamPlayer Player = null!;
    public bool Leaving, Skippable = true;
    public int FrameLimit;
    private PresentationReceipt? _titleReceipt, _fieldReceipt;
    private FieldMovieState? _fieldMovie;
    private TitleLoop _loop = null!;
    private XenogearsAssets _assets = null!;
    public override void _Ready()
    {
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); Player = GetNode<VideoStreamPlayer>("Frame/Aspect/Player");
        if (_assets.Failure != "") { var message = GetNode<Label>("Message"); message.Text = _assets.Failure; message.Show(); return; }
        if (_loop.Title?.Movie is { } titleMovie)
        {
            _titleReceipt = _loop.Title.MovieReceipt;
            string path = _assets.ResolvedAssets.GetValueOrDefault(titleMovie.Asset, "");
            Player.Stream = titleMovie.Asset switch { "boot_movie" => _assets.BootMovie, "opening_movie" => _assets.OpeningMovie, "stars_movie" => _assets.StarsMovie, _ => path != "" ? new VideoStreamTheora { File = path } : null };
            if (Player.Stream == null) { _loop.FieldFailed("Missing installed title movie " + titleMovie.Asset); return; }
            FrameLimit = titleMovie.FinalFrame == 0 ? 0 : titleMovie.FinalFrame - titleMovie.FirstFrame + 1;
            Skippable = titleMovie.Skippable; Player.Finished += OnFinished; Player.Play(); return;
        }
        _fieldMovie=_loop.FieldMovie;
        if (_fieldMovie?.Active is not { } movie) return;
        _fieldReceipt=_fieldMovie.Receipt;
        string asset=movie.Asset;
        Player.Stream=asset switch { "boot_movie"=>_assets.BootMovie,"stars_movie"=>_assets.StarsMovie,"opening_movie"=>_assets.OpeningMovie,_=>_assets.ResolvedAssets.TryGetValue(asset,out var path)?new VideoStreamTheora { File=path }:null };
        if (Player.Stream==null) { _loop.FieldFailed("Missing installed movie "+asset); return; }
        FrameLimit=movie.FinalFrame==0?0:movie.FinalFrame-movie.FirstFrame+1;
        Skippable=movie.Skippable; Player.Finished+=OnFinished; Player.Play();
    }
    public override void _PhysicsProcess(double delta)
    {
        if (Leaving) return;
        if (_fieldMovie?.Active is { } movie && _fieldReceipt is { } receipt)
        {
            int frame=movie.FirstFrame+(int)Math.Floor(Player.StreamPosition*15);
            if (movie.FinalFrame>0) frame=Math.Min(frame,movie.FinalFrame);
            _fieldMovie.SetFrame(receipt,frame);
            // 80085678 plays every cue the frame has reached, in list order.
            while (_fieldMovie.TakeCue(receipt,out var cue))
                if (_loop.Audio.PlaySound((AudioStream)cue.Sound,cue.Channel,default,cue.Volume)!=Error.Ok) { _loop.FieldFailed("Cannot play a movie cue sound."); return; }
        }
        if (FrameLimit>0 && Player.StreamPosition*15>=FrameLimit) OnFinished();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Skippable || Leaving || @event.IsEcho() || _assets.Failure != "") return;
        if (@event.IsActionPressed("ui_accept") || @event is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Start }) { GetViewport().SetInputAsHandled(); OnFinished(); }
    }
    public void OnFinished() { if (Leaving) return; Leaving = true; Player.Stop(); if (_titleReceipt is { } receipt) _loop.TitleMovieFinished(receipt); else if (_fieldReceipt is { } fieldReceipt) _loop.FieldMovieFinished(fieldReceipt); }
}
