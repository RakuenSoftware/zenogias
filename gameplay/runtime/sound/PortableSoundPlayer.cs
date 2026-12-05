// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using Wol.Engine.Audio;

namespace Xeno.Sound;

/// <summary>
/// Backend-free live streamer for <see cref="XenoSound"/>: steps the 240 Hz sound driver and pushes
/// 44.1 kHz interleaved stereo PCM16 frames to an <see cref="IPcmAudioOutput"/>.
/// </summary>
public sealed class PortableSoundPlayer : IDisposable
{
    public XenoSound? Sound { get; set; }
    public float Latency { get; set; } = 0.1f;
    public string Bus { get; set; } = "Master";
    private IPcmAudioOutput? _output;

    public double DriverSeconds { get; private set; }
    public double AudioSeconds { get; private set; }
    public double LevelSquares { get; private set; }
    public long LevelSamples { get; private set; }
    public void ResetLevel() { LevelSquares = 0; LevelSamples = 0; }
    public double Rms => LevelSamples == 0 ? 0 : Math.Sqrt(LevelSquares / LevelSamples);

    public void Start(IAudioHost audio)
    {
        Stop();
        _output = audio.CreatePcmOutput(XenoSoundDriver.SampleRate, Latency, Bus);
        Fill();
    }

    public void Stop()
    {
        _output?.Dispose();
        _output = null;
    }

    public void Fill()
    {
        if (Sound == null || _output == null) return;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (_output.FramesAvailable >= 184)
        {
            byte[] pcm = Sound.Driver.StepBytes();
            int frames = pcm.Length / 4;
            for (int i = 0; i < frames; i++)
            {
                float l = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 4)) / 32768f;
                float r = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 4 + 2)) / 32768f;
                LevelSquares += l * l + r * r;
            }
            LevelSamples += 2 * frames;
            _output.PushFrames(pcm);
            AudioSeconds += (double)frames / XenoSoundDriver.SampleRate;
        }
        DriverSeconds += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds;
    }

    public void Dispose() => Stop();
}
