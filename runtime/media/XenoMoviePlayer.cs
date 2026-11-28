// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;

namespace Xeno.Media;

/// <summary>
/// Plays one original STR movie (raw sectors from <see cref="Xeno.Disc.XenoDisc.Movie"/>) at runtime: MDEC frames
/// into <see cref="Texture"/>, XA audio into an <see cref="AudioStreamGenerator"/>. The stream clock is the disc's
/// 150 sectors per second; a frame is shown once the clock passes the sector that completed it.
/// </summary>
public partial class XenoMoviePlayer : Node
{
    /// <summary>The SPU's CD-input volume (the sound driver's, 80038d18), which scales the XA audio; null: full volume.
    /// The decoder sets it to 0 when a stream starts (801d41ac -> 801d41e0) and when it stops (801d4318 -> 801d4324), ramps
    /// it to 0x7fff over 0x28 driver ticks once a frame after the first is shown (801d3f94..801d3fd4) and to 0 over 0x28
    /// from three frames before the last (801d3fd8..801d4018), once each per start.</summary>
    public ICdVolume? CdVolume { get; set; }
    private bool _fadeIn, _fadeOut;
    [Signal] public delegate void FinishedEventHandler();
    private const double ReadAhead = 0.3;
    private StrStream? _stream;
    private readonly List<short> _audio = new();
    private int _audioRead;
    private readonly Queue<StrFrame> _frames = new();
    private byte[] _planes = [], _rgb = [];
    private Image? _image;
    private AudioStreamPlayer? _player;
    private AudioStreamGeneratorPlayback? _playback;
    private double _clock;

    public ImageTexture Texture { get; } = new();
    /// <summary>Raised with each frame shown: its width, height and 24-bit RGB rows (valid only during the call).</summary>
    public event Action<int, int, byte[]>? FramePresented;
    /// <summary>Number (from the STR header) of the frame on screen; -1 before the first.</summary>
    public int CurrentFrame { get; private set; } = -1;
    public bool Playing => _stream != null;
    /// <summary>Frames decoded and shown, and XA stereo sample frames handed to the audio stream, since the last Play.</summary>
    public int FramesShown { get; private set; }
    public long AudioFramesPushed { get; private set; }
    public string Bus { get; set; } = "Master";
    public float VolumeLinear { get; set; } = 1;

    public void Play(byte[] rawSectors) => Play(new StrStream(rawSectors));

    /// <summary>Plays a stream prepared with its read range (<see cref="StrStream(byte[], int, int, int)"/>).</summary>
    public void Play(StrStream stream)
    {
        Stop();
        CdVolume?.RampCdVolume(0, 0); _fadeIn = _fadeOut = true;
        _stream = stream; _clock = 0; FramesShown = 0; AudioFramesPushed = 0; CurrentFrame = -1; _audio.Clear(); _audioRead = 0;
        Fill();
        if (_stream.AudioRate != 0)
        {
            _player = new AudioStreamPlayer { Bus = Bus, VolumeLinear = VolumeLinear, Stream = new AudioStreamGenerator { MixRate = _stream.AudioRate, BufferLength = 1f } };
            AddChild(_player); StepCdVolume(); _player.Play(); _playback = (AudioStreamGeneratorPlayback)_player.GetStreamPlayback();
            PushAudio();
        }
        Present();
    }

    public void Stop()
    {
        if (_stream != null) CdVolume?.RampCdVolume(0, 0);
        _stream = null; _frames.Clear();
        _player?.Stop();
        _playback?.Dispose(); _playback = null;
        if (_player != null) { _player.QueueFree(); _player = null; }
    }

    public override void _Process(double delta)
    {
        if (_stream == null) return;
        _clock += delta;
        Fill(); PushAudio(); Present();
        StepCdVolume();
        if (_stream.Finished && _frames.Count == 0 && _clock * StrStream.SectorsPerSecond >= _stream.Length)
        {
            Stop(); EmitSignal(SignalName.Finished);
        }
    }

    /// <summary>801d3f7c's volume part, then the XA output at the CD-input volume.</summary>
    private void StepCdVolume()
    {
        if (_stream == null || CdVolume == null) return;
        if (_fadeIn && CurrentFrame > _stream.FirstFrame) { _fadeIn = false; CdVolume.RampCdVolume(0x7fff, 0x28); }
        if (_fadeOut && CurrentFrame >= _stream.LastFrame - 3) { _fadeOut = false; CdVolume.RampCdVolume(0, 0x28); }
        if (_player != null) _player.VolumeLinear = VolumeLinear * Math.Clamp(CdVolume.CdVolume, 0, 0x7fff) / 0x7fff;
    }

    private void Fill()
    {
        while (_stream != null && !_stream.Finished && _stream.Position < (_clock + ReadAhead) * StrStream.SectorsPerSecond)
            if (_stream.Next(_audio) is { } frame) _frames.Enqueue(frame);
    }

    private void PushAudio()
    {
        if (_playback == null) return;
        int frames = Math.Min(_playback.GetFramesAvailable(), (_audio.Count - _audioRead) / 2);
        if (frames <= 0) return;
        var buffer = new Vector2[frames];
        for (int i = 0; i < frames; i++, _audioRead += 2) buffer[i] = new Vector2(_audio[_audioRead] / 32768f, _audio[_audioRead + 1] / 32768f);
        _playback.PushBuffer(buffer); AudioFramesPushed += frames;
        if (_audioRead > 1 << 20) { _audio.RemoveRange(0, _audioRead); _audioRead = 0; }
    }

    private void Present()
    {
        StrFrame? shown = null;
        while (_frames.Count > 0 && (_frames.Peek().Time <= _clock || shown == null && CurrentFrame < 0)) shown = _frames.Dequeue();
        if (shown == null) return;
        int w = shown.Width, h = shown.Height;
        if (_planes.Length != w * h * 3 / 2) { _planes = new byte[w * h * 3 / 2]; _rgb = new byte[w * h * 3]; _image = null; }
        Mdec.Decode(shown.Bitstream, w, h, _planes.AsSpan(0, w * h), _planes.AsSpan(w * h, w * h / 4), _planes.AsSpan(w * h * 5 / 4, w * h / 4));
        Mdec.ToRgb(_planes.AsSpan(0, w * h), _planes.AsSpan(w * h, w * h / 4), _planes.AsSpan(w * h * 5 / 4, w * h / 4), w, h, _rgb);
        if (_image == null) { _image = Image.CreateFromData(w, h, false, Image.Format.Rgb8, _rgb); Texture.SetImage(_image); }
        else { _image.SetData(w, h, false, Image.Format.Rgb8, _rgb); Texture.Update(_image); }
        CurrentFrame = shown.Number; FramesShown++;
        FramePresented?.Invoke(w, h, _rgb);
    }

    public override void _ExitTree() => Stop();
}

/// <summary>The SPU's CD-input volume, owned by the sound driver: 80038d18 sets it (at once when ticks is 0, else ramped
/// over that many 240 Hz driver ticks); <see cref="CdVolume"/> is the level the driver hands to the SPU (0..0x7fff).</summary>
public interface ICdVolume
{
    void RampCdVolume(int volume, int ticks);
    int CdVolume { get; }
}
