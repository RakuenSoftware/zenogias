using Godot;
using System;
using Xeno.Disc;
using Xeno.Field;
using Xeno.Media;

namespace Xeno;

/// <summary>
/// The disc field's movie screen: the field movie loop's requests shown through the movie view (scenes/movie/boot.tscn)
/// and its one movie player, over the field. The stream is directory 0x19 of the field's disc, read the way 801d37cc
/// starts it (<see cref="StrStream(byte[], int, int, int)"/>).
/// </summary>
public sealed class FieldMovieScreen : IFieldMovieScreen
{
    private readonly Node _owner;
    private readonly XenoDisc _disc;
    private CanvasLayer? _layer;
    private MovieView? _view;

    public FieldMovieScreen(Node owner, XenoDisc disc) { _owner = owner; _disc = disc; }

    public void Play(int file, int sector, int firstFrame, int audioChannel, FieldMovie request)
    {
        if (request.State == 2)
            throw new NotSupportedException($"fe 67 texture movie (file {file}, frames {request.FirstFrame}..{request.LastFrame}) into VRAM ({request.X0}, {request.Y0}, {request.Width}x{request.Height}): the disc field has no live VRAM pages to decode into.");
        var stream = new StrStream(_disc.Movie(file), sector, firstFrame, audioChannel);
        if (_view != null) { _view.PlayDisc(stream); return; }   // a looping movie seeks back to its start (801d41ac)
        _layer = new CanvasLayer { Layer = 100 }; _owner.AddChild(_layer);
        _view = GD.Load<PackedScene>("res://scenes/movie/boot.tscn").Instantiate<MovieView>();
        _view.Skippable = false; // the loop reads the pad itself (800a7ffc)
        _layer.AddChild(_view);
        _view.PlayDisc(stream);
        GD.Print($"XENO_FIELD_MOVIE start file={file} sector={sector} first={firstFrame} last={request.LastFrame} state={request.State} xa_channel={audioChannel} cues={request.CueList} sectors={stream.Length}");
    }

    public int ShownFrame => _view?.Disc?.CurrentFrame ?? -1;
    public bool Ended => _view?.Disc is not { Playing: true };

    public void Stop()
    {
        GD.Print($"XENO_FIELD_MOVIE end frame={ShownFrame} shown={_view?.Disc?.FramesShown} xa_frames={_view?.Disc?.AudioFramesPushed}");
        _view?.Disc?.Stop();
        _layer?.QueueFree(); _layer = null; _view = null;
    }
}
