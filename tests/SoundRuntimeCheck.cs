using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Xeno.Disc;
using Xeno.Sound;

namespace Xeno.Tests;

/// <summary>
/// Renders through the runtime sound service (original driver from the disc, banks/sequences from the disc) and
/// compares with a reference PCM (s16le, 44.1 kHz stereo; e.g. the installed OGG decoded by ffmpeg).
///   --disc=&lt;image or installed folder&gt; (--music=N | --sound=ID [--field-channel=C]) --seconds=S [--out=file.wav] [--reference=file.raw]
///   [--then-music=M --switch=T]  (changes music after T seconds, exercising release/bank rules)
///   [--bank=SLOT:RESOURCE]       (field bank change before playing)
/// </summary>
public partial class SoundRuntimeCheck : Node
{
    public override void _Ready()
    {
        try
        {
            var options = new Dictionary<string, string>();
            foreach (string argument in OS.GetCmdlineUserArgs())
                if (argument.StartsWith("--", StringComparison.Ordinal)) { int eq = argument.IndexOf('='); options[eq < 0 ? argument[2..] : argument[2..eq]] = eq < 0 ? "" : argument[(eq + 1)..]; }
            string discPath = options["disc"];
            using var disc = System.IO.File.Exists(discPath) ? XenoDisc.OpenImage(discPath) : XenoDisc.OpenInstalled(discPath);
            double seconds = double.Parse(options.GetValueOrDefault("seconds", "20"), System.Globalization.CultureInfo.InvariantCulture);
            var watch = Stopwatch.StartNew();
            var sound = XenoSound.Open(disc);
            sound.EnterField();
            if (options.TryGetValue("bank", out var bank)) { var parts = bank.Split(':'); sound.ChangeFieldBank(int.Parse(parts[0]), Convert.ToInt32(parts[1], 16)); }
            double setup = watch.Elapsed.TotalSeconds;
            string what;
            if (options.TryGetValue("music", out var music)) { sound.PlayMusic(int.Parse(music)); what = "music " + music; }
            else
            {
                int id = int.Parse(options["sound"]);
                if (options.TryGetValue("field-channel", out var channel)) sound.PlaySound(id, int.Parse(channel));
                else sound.Driver.PlaySound(id, 0x7f, 0x40);
                what = "sound " + id;
            }
            var pcm = new List<short>((int)(seconds * 44100 * 2) + 1000);
            long ticks = (long)(seconds * XenoSoundDriver.TickRate), switchTick = -1;
            if (options.TryGetValue("switch", out var at)) switchTick = (long)(double.Parse(at, System.Globalization.CultureInfo.InvariantCulture) * XenoSoundDriver.TickRate);
            watch.Restart();
            for (long tick = 0; tick < ticks; tick++)
            {
                if (tick == switchTick) sound.PlayMusic(int.Parse(options["then-music"]));
                sound.Driver.Step(pcm);
            }
            double render = watch.Elapsed.TotalSeconds;
            GD.Print($"XENO_SOUND_RENDER {what} audio_seconds={seconds:F1} render_seconds={render:F3} realtime_factor={seconds / render:F1} cpu_per_audio_second_ms={render / seconds * 1000:F2} setup_seconds={setup:F3} peak={Peak(pcm)}");
            if (options.TryGetValue("out", out var output)) WriteWav(output, pcm);
            if (options.TryGetValue("reference", out var referencePath))
            {
                byte[] raw = System.IO.File.ReadAllBytes(referencePath);
                var reference = new short[raw.Length / 2]; Buffer.BlockCopy(raw, 0, reference, 0, reference.Length * 2);
                int length = Math.Min(pcm.Count, reference.Length) & ~1;
                var (lag, correlation) = BestLag(pcm, reference, length);
                long exact = 0; int maxDiff = 0;
                for (int i = 0; i < length; i++)
                {
                    int j = i + lag * 2; if (j < 0 || j >= reference.Length) continue;
                    int d = Math.Abs(pcm[i] - reference[j]); if (d == 0) exact++; maxDiff = Math.Max(maxDiff, d);
                }
                GD.Print($"XENO_SOUND_COMPARE {what} samples={length} lag_frames={lag} correlation={correlation:F5} exact={exact} max_diff={maxDiff} reference_samples={reference.Length}");
                if (correlation < 0.98) throw new InvalidDataException($"Runtime {what} does not match the reference (correlation {correlation:F4}).");
            }
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }

    private static int Peak(List<short> pcm) { int peak = 0; foreach (short s in pcm) peak = Math.Max(peak, Math.Abs((int)s)); return peak; }

    private static (int, double) BestLag(List<short> a, short[] b, int length)
    {
        // Search a +-300 frame lag on a window starting at the first audible sample, then correlate everything at it.
        int onset = 0; while (onset < length && Math.Abs((int)a[onset]) < 64) onset++;
        int window = Math.Min(44100 * 2 * 3, length - onset), best = 0; double bestValue = double.MinValue;
        for (int lag = -300; lag <= 300; lag++)
        {
            double value = Correlate(a, b, onset, window, lag);
            if (value > bestValue) { bestValue = value; best = lag; }
        }
        return (best, Correlate(a, b, 0, length, best));
    }

    private static double Correlate(List<short> a, short[] b, int from, int count, int lag)
    {
        double ab = 0, aa = 0, bb = 0;
        for (int i = from; i < from + count; i++)
        {
            int j = i + lag * 2; if (j < 0 || j >= b.Length) continue;
            double x = a[i], y = b[j]; ab += x * y; aa += x * x; bb += y * y;
        }
        return aa == 0 || bb == 0 ? (aa == bb ? 1 : 0) : ab / Math.Sqrt(aa * bb);
    }

    private static void WriteWav(string path, List<short> pcm)
    {
        using var output = new BinaryWriter(System.IO.File.Create(path));
        output.Write("RIFF"u8); output.Write(36 + pcm.Count * 2); output.Write("WAVEfmt "u8); output.Write(16); output.Write((short)1); output.Write((short)2);
        output.Write(44100); output.Write(44100 * 4); output.Write((short)4); output.Write((short)16); output.Write("data"u8); output.Write(pcm.Count * 2);
        foreach (short s in pcm) output.Write(s);
    }
}
