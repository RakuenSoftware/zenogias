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

    public override void _Ready()
    {
        _player = new AudioStreamPlayer { Bus = Bus, Stream = new AudioStreamGenerator { MixRate = XenoSoundDriver.SampleRate, BufferLength = Latency } };
        AddChild(_player); _player.Play();
        _playback = (AudioStreamGeneratorPlayback)_player.GetStreamPlayback();
        Fill();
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
                _buffer[i] = new Vector2(BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 4)) / 32768f, BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 4 + 2)) / 32768f);
            _playback.PushBuffer(_buffer);
            AudioSeconds += (double)frames / XenoSoundDriver.SampleRate;
        }
        DriverSeconds += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds;
    }
}
