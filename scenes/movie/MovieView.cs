using System;
using Godot;
using System.Collections.Generic;
using Wol.Engine.Flow;
using Xeno.Media;

namespace Xeno;

/// <summary>
/// The movie view. On the disc path (<see cref="TitleLoop.DiscFields"/>) every movie - title movies and the field movie
/// loop's - plays from the copied disc through the one movie player, <see cref="XenoMoviePlayer"/> (MDEC + XA in C#).
/// The installed OGV streams (<see cref="Player"/>) remain only for the converted pipeline until it is removed.
/// </summary>
public partial class MovieView : Control
{
    /// <summary>Title movies on the disc: (disc, directory 0x19 file) as the import named them.</summary>
    internal static readonly Dictionary<string, (int Disc, int File)> TitleMovies = new() { ["boot_movie"] = (1, 18), ["opening_movie"] = (1, 15), ["stars_movie"] = (2, 8) };

    public VideoStreamPlayer Player = null!;
    /// <summary>The one movie player (disc path); null until a disc movie plays.</summary>
    public XenoMoviePlayer? Disc { get; private set; }
    private TextureRect? _picture;
    public bool Leaving, Skippable = true;
    public int FrameLimit;
    private int _finalFrame;
    private PresentationReceipt? _titleReceipt, _fieldReceipt;
    private FieldMovieState? _fieldMovie;
    private XenoBootProgram? _boot;
    private int _bootTicks;
    /// <summary>The frame on screen (-1 before the first).</summary>
    public int ShownFrame => Disc?.CurrentFrame ?? -1;
    private TitleLoop _loop = null!;
    private XenogearsAssets _assets = null!;
    public override void _Ready()
    {
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); Player = GetNode<VideoStreamPlayer>("Frame/Aspect/Player");
        if (TitleLoop.DiscFields && _loop.Boot is { } boot)
        {
            _boot = boot; Skippable = false; // the boot loop reads the pad itself (800769a4)
            var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            var sound = _assets.Sound(disc);
            sound.RampCdVolume(0, 0);                                                             // 8007384c: game mode 6 starts with the CD-input volume at 0
            boot.CdVolume = sound.RampCdVolume;                                                   // the skip's fade (80076a74 / 80076acc)
            PlayDisc(new StrStream(disc.Movie(boot.MovieFile), XenoBootProgram.Sector, XenoBootProgram.FirstFrame, XenoBootProgram.AudioChannel) { LastFrame = boot.FinalFrame }, sound);
            GD.Print($"XENO_BOOT movie_start file={boot.MovieFile} first={XenoBootProgram.FirstFrame} last={boot.FinalFrame} skip_locked={boot.SkipLocked}");
            return;
        }
        if (TitleLoop.DiscFields && _loop.Title?.Movie is { } discMovie)
        {
            _titleReceipt = _loop.Title.MovieReceipt;
            if (!TitleMovies.TryGetValue(discMovie.Asset, out var source)) { _loop.FieldFailed("No disc movie for title movie " + discMovie.Asset); return; }
            Skippable = discMovie.Skippable; _finalFrame = discMovie.FinalFrame;
            PlayDisc(new StrStream(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(source.Disc).Movie(source.File)));
            Disc!.Finished += OnFinished; return;
        }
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

    /// <summary>Shows <paramref name="stream"/> full screen through the one movie player (title movies and the field movie loop).</summary>
    public void PlayDisc(StrStream stream, ICdVolume? cdVolume = null)
    {
        Player.Hide(); Player.Stop();
        if (Disc == null)
        {
            Disc = new XenoMoviePlayer { Name = "Disc" }; AddChild(Disc);
            _picture = new TextureRect { Texture = Disc.Texture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore };
            GetNode<AspectRatioContainer>("Frame/Aspect").AddChild(_picture);
        }
        Disc.CdVolume = cdVolume;
        Disc.Play(stream);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Leaving) return;
        if (_boot != null && Disc != null)
        {
            // One pass of the boot movie loop per field-rate frame (two vertical blanks: 8004b54c(1) twice per pass).
            if ((_bootTicks++ & 1) != 0) return;
            if (Disc.CurrentFrame >= 0) _boot.Frame(Disc.CurrentFrame);
            if (!Disc.Playing && _boot.Ending == 0) _boot.Frame(_boot.FinalFrame); // the stream ended before the last frame
            if (_boot.Pass(TitleLoop.SourceButtons())) { Leaving = true; Disc.Stop(); _loop.BootFinished(_boot); }
            return;
        }
        if (Disc != null)
        {
            if (_titleReceipt != null && _finalFrame > 0 && Disc.CurrentFrame >= _finalFrame) OnFinished();
            return;
        }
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
        if (!Skippable || Leaving || @event.IsEcho() || Disc == null && _assets.Failure != "") return;
        if (@event.IsActionPressed("ui_accept") || @event is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Start }) { GetViewport().SetInputAsHandled(); OnFinished(); }
    }
    public void OnFinished()
    {
        if (Leaving) return;
        Leaving = true; Player.Stop(); Disc?.Stop();
        if (_titleReceipt is { } receipt) _loop.TitleMovieFinished(receipt); else if (_fieldReceipt is { } fieldReceipt) _loop.FieldMovieFinished(fieldReceipt);
    }
}
