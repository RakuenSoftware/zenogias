// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Field;

/// <summary>Where the field movie loop shows a movie: the one movie player (runtime: <c>Xeno.Media.XenoMoviePlayer</c>
/// behind the movie view).</summary>
public interface IFieldMovieScreen
{
    /// <summary>
    /// 800a7218 -> 801d37cc: starts directory 0x19 file <paramref name="file"/> at <paramref name="sector"/>, dropping
    /// frames before <paramref name="firstFrame"/>, with the stream's XA audio of file 1 channel
    /// <paramref name="audioChannel"/> (-2: none); shown full screen (states 0 and 1) or into the VRAM rectangle of the
    /// request (state 2).
    /// </summary>
    void Play(int file, int sector, int firstFrame, int audioChannel, FieldMovie request);
    /// <summary>Number of the frame on screen (the decoder callback 800a7120 stores it in 800b06a0); -1 before the first.</summary>
    int ShownFrame { get; }
    /// <summary>The stream has no more sectors.</summary>
    bool Ended { get; }
    /// <summary>801d43b0: stops the decoder.</summary>
    void Stop();
}

/// <summary>What the field runs during one frame of the movie loop (800a7e88, by 800adb74).</summary>
public enum FieldMovieFrame
{
    /// <summary>State 0, and every state before the first frame (800a7e5c): nothing of the field runs.</summary>
    None,
    /// <summary>State 1 (80075910): pad, the script frame (actor 0 only, 800a2054) and the dialogue windows; no field draw.</summary>
    Scripts,
    /// <summary>State 2 (80077dac + 8007554c): the whole field frame.</summary>
    Field,
}

/// <summary>
/// The field movie loop (800a7c58), entered from the field frame when a movie is requested (800789a8) and run one field
/// frame at a time: <see cref="Begin"/> is its prologue, <see cref="Frame"/> one pass of its loop (800a7e88..800a80b0),
/// <see cref="End"/> its epilogue (800a80b4..800a82f0). It reads and writes only the movie words
/// (<see cref="FieldMovie"/>), the one sound service's cue routines and the movie screen.
/// </summary>
public sealed class FieldMovieLoop
{
    private readonly FieldMovie _movie;
    private readonly IFieldSound _sound;
    private readonly IFieldMovieScreen _screen;

    private readonly FieldPictures? _pictures;
    private readonly System.Action? _reloadTextures;

    /// <param name="pictures">The field's picture words: after a full-screen movie the loop requests the screen picture.</param>
    /// <param name="reloadTextures">80070488 / 80070508: the field's texture stream read into VRAM again after a full-screen movie.</param>
    public FieldMovieLoop(FieldMovie movie, IFieldSound sound, IFieldMovieScreen screen, FieldPictures? pictures = null, System.Action? reloadTextures = null)
    {
        _movie = movie; _sound = sound; _screen = screen; _pictures = pictures; _reloadTextures = reloadTextures;
    }

    public bool Running { get; private set; }
    /// <summary>The XA channel the stream was started with (-2: none).</summary>
    private int Channel = -2;
    /// <summary>The loop left on the pad (mode bit 0x80 and pad bit 0x20, 800a7ffc).</summary>
    public bool Skipped { get; private set; }

    /// <summary>
    /// 800789a8: when a movie is requested (800adb70) the loop starts: the stop requests are cleared (800a7c70), the cue
    /// list is loaded (80085788, list != 0xff) and the stream starts (800a7218), and 800adb7c is set (800a7e54).
    /// 800a7218 passes the decoder flags 3 when there is a cue list or mode bit 0x40 (800adb80), else 1, and channel 1:
    /// the decoder sets CD mode 0x148 with the XA filter on file 1 / that channel (801d38fc..801d3930) and, for flag 2,
    /// clears 0x41 from the mode (801d3974..801d3994): XA audio plays only for flags 1. A movie with sound cues (fe a0)
    /// is silent except for the cues. The field loop checks the request only when the draw buffer index (800adb08, toggled
    /// by every frame's buffer swap 80073f50) is 1 (800789a0), so a request waits at most one frame.
    /// </summary>
    public bool Begin(int drawBuffer)
    {
        if (Running || _movie.Request == 0 || drawBuffer != 1) return false;
        _movie.StopRequests = 0;
        if (_movie.CueList != 0xff) _sound.StartMovieCues(_movie.CueList);
        bool silent = _movie.CueList != 0xff || (_movie.Flags & 0x40) != 0;
        Channel = silent ? -2 : 1;
        _movie.Frame = 0;                                                                                   // 800a7228: the stream start clears 800b06a0
        _screen.Play(_movie.File + 2, _movie.Sector, _movie.FirstFrame, Channel, _movie);
        _movie.Started = 1;
        Running = true; Skipped = false; _skipWait = 0;
        return true;
    }

    /// <summary>What the field runs this frame (<see cref="FieldMovieFrame"/>); the caller runs it, then calls <see cref="Frame"/>.</summary>
    public FieldMovieFrame FieldWork => !Running || _skipWait > 0 || _screen.ShownFrame < 0 ? FieldMovieFrame.None : _movie.State switch
    {
        1 => FieldMovieFrame.Scripts,
        2 => FieldMovieFrame.Field,
        _ => FieldMovieFrame.None,
    };

    /// <summary>
    /// The decoder and cue part of one loop pass (800a732c: 801d3f7c then 80085678), then the exits, as the retail build
    /// runs them (800c268c = 1: the word at 80010000 is -1, 80077e88..80077ed0): with mode bit 0x80 (800adb80) the loop
    /// reads the pad (80074700, <paramref name="readPad"/> returns the repeat word 800c3900 it gathered) and a 0x20 there
    /// skips (800a7ffc..800a802c): the CD-input volume fades to 0 over 10 driver ticks (80038d18(0, 10)) and the loop waits
    /// five vertical blanks (800a803c..800a8058) before its epilogue, whose first wait (800a80b4) makes six: three field
    /// frames, during which nothing of the field runs. Otherwise a stop request in state 2 (800a8074) and the last frame
    /// unless the movie loops (800a8088..800a80ac) end it. Returns true when the loop ended this frame.
    /// </summary>
    public bool Frame(System.Func<int> readPad)
    {
        if (!Running) return false;
        if (_skipWait > 0)
        {
            if (--_skipWait > 0) return false;
            End();
            return true;
        }
        int shown = _screen.ShownFrame;
        if (shown >= 0) _movie.Frame = shown;
        if (_movie.CueList != 0xff) _sound.StepMovieCues(_movie.FirstFrame, _movie.Frame);
        if (shown < 0)
        {
            if (_screen.Ended) throw new InvalidOperationException($"Field movie file {_movie.File + 2} from sector {_movie.Sector} has no frame from {_movie.FirstFrame}.");
            return false;                                                                                   // 800a7e5c: waits for the first frame
        }
        // A looping movie (800c3a3a, decoder flag 2 at 801d3864): once the decoder's frame reaches the last frame the step
        // 801d3f7c..801d4090 seeks back to the start sector (801d41ac with the stored file, sector, channel and mode).
        if (_movie.Loop != 0 && _movie.Frame >= (ushort)_movie.LastFrame) _screen.Play(_movie.File + 2, _movie.Sector, _movie.FirstFrame, Channel, _movie);
        if ((_movie.Flags & 0x80) != 0 && (readPad() & 0x20) != 0)
        {
            Skipped = true;
            _sound.RampCdVolume(0, 10);                                                                     // 800a8034
            _skipWait = SkipFrames;
            return false;
        }
        bool stop = _movie.State == 2 && _movie.StopRequests != 0;
        bool last = _movie.Loop == 0 && _movie.Frame >= (ushort)_movie.LastFrame;
        // The stream ending before the last frame would leave retail's loop waiting for a frame that never comes; the
        // loop ends with the stream instead.
        if (!stop && !last && !_screen.Ended) return false;
        End();
        return true;
    }

    /// <summary>Field frames (two vertical blanks each) from the skip to the epilogue: 800a8040's five waits and 800a80b4's.</summary>
    public const int SkipFrames = 3;
    private int _skipWait;

    /// <summary>800a80b4..800a82f0: the decoder stops; after a full-screen movie (state other than 2) the field's texture
    /// stream is read into VRAM again (80070488 / 80070508) and the screen picture dissolves from the frame on screen over
    /// 0x20 frames (800adb3c = 0x20, 800adb38 = 1, 800a82b8..800a82cc); the cue set is released (80085738), the cue list
    /// and the state are cleared (800c3a38 = 0xff, 800adb74 = 0) and the request is taken (800789b4).</summary>
    public void End()
    {
        if (!Running) return;
        _screen.Stop();
        if (_movie.State != 2)
        {
            _reloadTextures?.Invoke();
            if (_pictures != null) { _pictures.ScreenTicks = 0x20; _pictures.ScreenMode = 1; }
        }
        if (_movie.CueList != 0xff) _sound.EndMovieCues();
        _movie.CueList = 0xff; _movie.State = 0; _movie.Request = 0;
        Running = false; _skipWait = 0;
    }
}
