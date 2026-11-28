// SPDX-License-Identifier: AGPL-3.0-only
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
    private readonly Func<int, (XenoDisc Disc, int File)> _source;
    private readonly ICdVolume? _cdVolume;
    private CanvasLayer? _layer;
    private MovieView? _view;

    private readonly XenoVramPictures? _vram;
    private readonly XenoScreenPicture? _picture;
    private XenoMoviePlayer? _texture;
    private Rect2I _rectangle;

    /// <param name="source">The disc and directory 0x19 file a request's file plays from (<see cref="TitleLoop.FieldMovieSource"/>).</param>
    /// <param name="cdVolume">The sound driver's CD-input volume, which the decoder sets and the XA audio follows.</param>
    /// <param name="vram">The field's live VRAM owner, which state-2 movies (fe 67) decode into.</param>
    /// <param name="picture">The screen picture whose next displayed-frame copy is the last frame of a full-screen movie.</param>
    public FieldMovieScreen(Node owner, Func<int, (XenoDisc Disc, int File)> source, ICdVolume? cdVolume, XenoVramPictures? vram = null, XenoScreenPicture? picture = null) { _owner = owner; _source = source; _cdVolume = cdVolume; _vram = vram; _picture = picture; }

    public void Play(int file, int sector, int firstFrame, int audioChannel, FieldMovie request)
    {
        var (disc, played) = _source(file);
        var stream = new StrStream(disc.Movie(played), sector, firstFrame, audioChannel) { LastFrame = request.LastFrame };
        if (played != file || disc.DiscNumber != 1) GD.Print($"XENO_FIELD_MOVIE source request_file={file} disc={disc.DiscNumber} file={played}");
        if (request.State == 2) { PlayIntoVram(stream, file, request); return; }
        if (_view != null) { _view.PlayDisc(stream, XenogearsAssets.MovieKey(disc.DiscNumber, played), _cdVolume); return; }   // a looping movie seeks back to its start (801d41ac)
        _layer = new CanvasLayer { Layer = 100 }; _owner.AddChild(_layer);
        _view = GD.Load<PackedScene>("res://scenes/movie/boot.tscn").Instantiate<MovieView>();
        _view.Skippable = false; // the loop reads the pad itself (800a7ffc)
        _layer.AddChild(_view);
        _view.PlayDisc(stream, XenogearsAssets.MovieKey(disc.DiscNumber, played), _cdVolume);
        GD.Print($"XENO_FIELD_MOVIE start file={file} sector={sector} first={firstFrame} last={request.LastFrame} state={request.State} xa_channel={audioChannel} cues={request.CueList} sectors={stream.Length}");
    }

    /// <summary>
    /// fe 67 (state 2): the decoder (801d3538 with 800c3a36 = 0) writes each frame's 16-bit MDEC words (DecDCTin mode 0
    /// at 801d46a0, STP bit clear) into the request's VRAM rectangle while the field runs; the live VRAM owner decodes
    /// the texture pages that read it again. The 15-bit words are rounded as the MDEC rounds them (<see cref="Xeno.Disc.PsxVram.MdecWord"/>).
    /// </summary>
    private void PlayIntoVram(StrStream stream, int file, FieldMovie request)
    {
        var vram = _vram ?? throw new InvalidOperationException("A texture movie needs the field's live VRAM owner.");
        _rectangle = new Rect2I(request.X0, request.Y0, request.Width, request.Height);
        if (_rectangle.Position.X < 0 || _rectangle.Position.Y < 0 || _rectangle.Size.X <= 0 || _rectangle.Size.Y <= 0 || _rectangle.End.X > XenoVramPictures.Width || _rectangle.End.Y > XenoVramPictures.Height)
            throw new InvalidOperationException($"fe 67 texture movie rectangle {_rectangle} leaves VRAM.");
        if (_texture == null)
        {
            _texture = new XenoMoviePlayer { Name = "TextureMovie", CdVolume = _cdVolume }; _owner.AddChild(_texture);
            _texture.FramePresented += (width, height, rgb) =>
            {
                int w = Math.Min(width, _rectangle.Size.X), h = Math.Min(height, _rectangle.Size.Y); var words = new ushort[w * h];
                for (int row = 0; row < h; row++)
                    for (int column = 0; column < w; column++)
                    {
                        int at = (row * width + column) * 3;
                        words[row * w + column] = Xeno.Disc.PsxVram.MdecWord(rgb[at], rgb[at + 1], rgb[at + 2]);
                    }
                vram.Words.Write(_rectangle.Position.X, _rectangle.Position.Y, w, h, words);
            };
        }
        _texture.Play(stream);   // a looping movie seeks back to its start (801d41ac)
        GD.Print($"XENO_FIELD_MOVIE start file={file} sector={stream.Start} first={request.FirstFrame} last={request.LastFrame} state=2 rectangle={_rectangle.Position.X},{_rectangle.Position.Y},{_rectangle.Size.X},{_rectangle.Size.Y} sectors={stream.Length}");
    }

    public int ShownFrame => _texture != null ? _texture.CurrentFrame : _view?.Disc?.CurrentFrame ?? -1;
    public bool Ended => _texture != null ? !_texture.Playing : _view?.Disc is not { Playing: true };

    public void Stop()
    {
        if (_texture != null)
        {
            // 800a8198: state 2 does not restore VRAM; the last frame stays in the texture pages.
            GD.Print($"XENO_FIELD_MOVIE end frame={_texture.CurrentFrame} shown={_texture.FramesShown} state=2");
            _texture.Stop(); _texture.QueueFree(); _texture = null; return;
        }
        // The screen picture's displayed-frame copy after the loop (800adb38 = 1) reads the movie's last frame.
        if (_picture != null && _view?.Disc is { CurrentFrame: >= 0 } shown) _picture.NextCapture = shown.Texture.GetImage();
        GD.Print($"XENO_FIELD_MOVIE end frame={ShownFrame} shown={_view?.Disc?.FramesShown} xa_frames={_view?.Disc?.AudioFramesPushed}");
        _view?.Disc?.Stop();
        _layer?.QueueFree(); _layer = null; _view = null;
    }
}
