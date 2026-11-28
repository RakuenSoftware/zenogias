// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;
using System.Collections.Generic;
using Xeno.Media;

namespace Xeno;

/// <summary>
/// The movie view. Every movie - the boot movie, the title's and the field movie loop's - plays from the copied disc through the
/// one movie player, <see cref="XenoMoviePlayer"/> (MDEC + XA in C#). An enabled content pack that replaces the movie's logical
/// name (<see cref="XenogearsAssets.MovieKey"/>) shows its Ogg/Theora stream instead (<see cref="Player"/>, with its own audio),
/// over the original's timeline: the disc stream still runs silent underneath, so frames, cues, seeks and the end are the
/// original's.
/// </summary>
public partial class MovieView : Control
{
    /// <summary>Title movies on the disc: (disc, directory 0x19 file).</summary>
    internal static readonly Dictionary<string, (int Disc, int File)> TitleMovies = new() { ["boot_movie"] = (1, 18), ["opening_movie"] = (1, 15), ["stars_movie"] = (2, 8) };

    /// <summary>A pack's replacement stream while one plays.</summary>
    public VideoStreamPlayer Player = null!;
    /// <summary>The one movie player; null until a movie plays.</summary>
    public XenoMoviePlayer? Disc { get; private set; }
    /// <summary>The logical name of the replacement on show, or null while the disc's own picture shows.</summary>
    public string? Replaced { get; private set; }
    private TextureRect? _picture;
    public bool Leaving, Skippable = true;
    private XenoBootProgram? _boot;
    private int _bootTicks;
    /// <summary>The frame on screen (-1 before the first).</summary>
    public int ShownFrame => Disc?.CurrentFrame ?? -1;
    private TitleLoop _loop = null!;
    private XenogearsAssets _assets = null!;
    public override void _Ready()
    {
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); Player = GetNode<VideoStreamPlayer>("Frame/Aspect/Player"); Player.Hide();
        if (_loop.Boot is not { } boot) return;
        _boot = boot; Skippable = false; // the boot loop reads the pad itself (800769a4)
        var disc = _loop.Disc;
        var sound = _assets.Sound(disc);
        sound.RampCdVolume(0, 0);                                                             // 8007384c: game mode 6 starts with the CD-input volume at 0
        boot.CdVolume = sound.RampCdVolume;                                                   // the skip's fade (80076a74 / 80076acc)
        PlayDisc(new StrStream(disc.Movie(boot.MovieFile), XenoBootProgram.Sector, XenoBootProgram.FirstFrame, XenoBootProgram.AudioChannel) { LastFrame = boot.FinalFrame }, XenogearsAssets.MovieKey(disc.DiscNumber, boot.MovieFile), sound);
        GD.Print($"XENO_BOOT movie_start file={boot.MovieFile} first={XenoBootProgram.FirstFrame} last={boot.FinalFrame} skip_locked={boot.SkipLocked}");
    }

    /// <summary>Shows <paramref name="stream"/> full screen through the one movie player (the boot movie and the field movie
    /// loop); <paramref name="movie"/> is its logical name, which an enabled pack may replace.</summary>
    public void PlayDisc(StrStream stream, string movie, ICdVolume? cdVolume = null)
    {
        if (Disc == null)
        {
            Disc = new XenoMoviePlayer { Name = "Disc" }; AddChild(Disc);
            _picture = new TextureRect { Texture = Disc.Texture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore };
            GetNode<AspectRatioContainer>("Frame/Aspect").AddChild(_picture);
        }
        Disc.CdVolume = cdVolume;
        var replacement = _assets.Replacement(movie);
        Replaced = replacement != null ? movie : null;
        Disc.VolumeLinear = replacement != null ? 0 : 1; _picture!.Visible = replacement == null;
        Player.Stop();
        if (replacement is { } pack) { Player.Stream = new VideoStreamTheora { File = pack.Path }; Player.Show(); }
        else Player.Hide();
        Disc.Play(stream);
        if (replacement != null) { Player.Play(); GD.Print($"XENO_MOVIE replaced movie={movie} by={replacement.Value.Path}"); }
    }

    public override void _PhysicsProcess(double delta)
    {
        // The replacement ends with the original's timeline.
        if (Replaced != null && Disc is { Playing: false } && Player.IsPlaying()) Player.Stop();
        if (Leaving || _boot == null || Disc == null) return;
        // One pass of the boot movie loop per field-rate frame (two vertical blanks: 8004b54c(1) twice per pass).
        if ((_bootTicks++ & 1) != 0) return;
        if (Disc.CurrentFrame >= 0) _boot.Frame(Disc.CurrentFrame);
        if (!Disc.Playing && _boot.Ending == 0) _boot.Frame(_boot.FinalFrame); // the stream ended before the last frame
        if (_boot.Pass(TitleLoop.SourceButtons())) { Leaving = true; Disc.Stop(); Player.Stop(); _loop.BootFinished(_boot); }
    }
}
