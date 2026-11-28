// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;

namespace Xeno.Sound;

/// <summary>The pack music player: the playing replacement and the held one, each its own stream player on the master bus.</summary>
public partial class XenoMusicReplacement : Node, IMusicReplacement
{
    private readonly Func<int, AudioStreamOggVorbis?> _source;
    private AudioStreamPlayer? _playing, _held;
    private Tween? _fade;
    public XenoMusicReplacement(Func<int, AudioStreamOggVorbis?> source) { _source = source; Name = "MusicReplacement"; }

    public bool Has(int music) => _source(music) != null;

    public void Start(int music, float volume)
    {
        Stop();
        var stream = _source(music) ?? throw new InvalidOperationException($"Music {music} lost its replacement.");
        _playing = new AudioStreamPlayer { Stream = stream, VolumeLinear = volume }; AddChild(_playing); _playing.Play();
        GD.Print($"XENO_MUSIC replaced music={music} by={stream.ResourceName}");
    }

    public void Stop() { _fade?.Kill(); _playing?.QueueFree(); _playing = null; }

    public void Hold()
    {
        CloseHeld(); _fade?.Kill();
        _held = _playing; _playing = null;
        if (_held != null) _held.StreamPaused = true;
    }

    public void Resume(float seconds)
    {
        Stop();
        _playing = _held; _held = null;
        if (_playing == null) return;
        _playing.VolumeLinear = 0; _playing.StreamPaused = false;
        Fade(1, seconds);
    }

    public void CloseHeld() { _held?.QueueFree(); _held = null; }

    public void Fade(float volume, float seconds)
    {
        if (_playing == null) return;
        _fade?.Kill();
        if (seconds <= 0) { _playing.VolumeLinear = volume; return; }
        _fade = CreateTween(); _fade.TweenProperty(_playing, "volume_linear", volume, seconds);
    }
}
