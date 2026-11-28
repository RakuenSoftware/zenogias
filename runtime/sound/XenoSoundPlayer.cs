// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Buffers.Binary;

namespace Xeno.Sound;

/// <summary>
/// Streams the live sound driver into Godot: each frame the driver is stepped at its 240 Hz tick and the rendered
/// 44.1 kHz stereo is pushed into an <see cref="AudioStreamGenerator"/>, keeping <see cref="Latency"/> seconds queued.
/// All <see cref="XenoSound"/> calls are made on the main thread between steps, so a request is heard after at most
/// the queued latency.
/// </summary>
public partial class XenoSoundPlayer : Node
{
    public XenoSound? Sound { get; set; }
    public float Latency { get; set; } = 0.1f;
    public string Bus { get; set; } = "Master";
    private AudioStreamPlayer? _player;
    private AudioStreamGeneratorPlayback? _playback;
    private Vector2[] _buffer = new Vector2[256];

    /// <summary>Wall-clock seconds spent in the driver and DSP, and audio seconds produced (for the CPU-cost report).</summary>
    public double DriverSeconds { get; private set; }
    public double AudioSeconds { get; private set; }
    /// <summary>Sum of squared samples (-1..1) and their count since the last <see cref="ResetLevel"/> (loudness checks).</summary>
    public double LevelSquares { get; private set; }
    public long LevelSamples { get; private set; }
    public void ResetLevel() { LevelSquares = 0; LevelSamples = 0; }
    public double Rms => LevelSamples == 0 ? 0 : System.Math.Sqrt(LevelSquares / LevelSamples);

    public override void _Ready()
    {
        if (_player == null)
        {
            _player = new AudioStreamPlayer { Bus = Bus, Stream = new AudioStreamGenerator { MixRate = XenoSoundDriver.SampleRate, BufferLength = Latency } };
            AddChild(_player);
        }
        StartPlayback();
    }

    private void StartPlayback()
    {
        if (_playback != null || _player == null) return;
        _player.Play();
        _playback = (AudioStreamGeneratorPlayback)_player.GetStreamPlayback();
        Fill();
    }

    public override void _ExitTree()
    {
        _player?.Stop();
        _playback?.Dispose();
        _playback = null;
        // Re-entry must reacquire playback after the retained child has entered the tree.
        RequestReady();
    }

    public override void _Process(double delta) => Fill();

    /// <summary>Steps the driver while the generator's queue (sized to <see cref="Latency"/>) has room for a whole tick.</summary>
    public void Fill()
    {
        if (Sound == null || _playback == null) return;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (_playback.GetFramesAvailable() >= 184)
        {
            byte[] pcm = Sound.Driver.StepBytes();
            int frames = pcm.Length / 4;
            if (_buffer.Length != frames) _buffer = new Vector2[frames];
            for (int i = 0; i < frames; i++)
            {
                var sample = new Vector2(BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 4)) / 32768f, BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 4 + 2)) / 32768f);
                _buffer[i] = sample; LevelSquares += sample.X * sample.X + sample.Y * sample.Y;
            }
            LevelSamples += 2 * frames;
            _playback.PushBuffer(_buffer);
            AudioSeconds += (double)frames / XenoSoundDriver.SampleRate;
        }
        DriverSeconds += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds;
    }
}
