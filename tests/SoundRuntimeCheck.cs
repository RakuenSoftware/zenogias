// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Xeno.Disc;
using Xeno.Sound;

namespace Xeno.Tests;

/// <summary>
/// Renders through the runtime sound service (the original driver and banks/sequences from the disc) and compares
/// with reference PCM (s16le 44.1 kHz stereo, e.g. installed OGGs decoded by ffmpeg into --references=DIR as
/// music-N.raw / sound-N.raw). Each item gets a fresh driver.
///   --disc=&lt;image or installed folder&gt; --items=music:20,isolated:20,sound:63,fieldsound:63:2,switch:20:4:5 --seconds=S
///   [--references=DIR] [--out=DIR] [--whole-banks]
/// Items: music:N (retail layout: boot banks, field entered, PlayMusic), isolated:N (the old installer's layout: the
/// piece's bank and bank 0 only), sound:ID (80039f18 at 0x7f/0x40, as installed), fieldsound:ID:CHANNEL (field script
/// helper), switch:A:B:T (music A, then B after T seconds: release and bank rules).
/// Each music item reports its tracks' bank resolution: requested bank (track +0x25) / the bank the driver bound.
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
            int failures = 0;
            foreach (string item in options["items"].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var part = item.Split(':');
                var watch = Stopwatch.StartNew();
                var sound = XenoSound.Open(disc);
                sound.EnterField(); sound.StreamMusicBanks = !options.ContainsKey("whole-banks");
                double setup = watch.Elapsed.TotalSeconds;
                uint handle = 0; string reference = ""; long switchTick = -1;
                switch (part[0])
                {
                    case "music": sound.PlayMusic(int.Parse(part[1])); reference = "music-" + part[1]; break;
                    case "switch": sound.PlayMusic(int.Parse(part[1])); switchTick = (long)(double.Parse(part[3], System.Globalization.CultureInfo.InvariantCulture) * XenoSoundDriver.TickRate); break;
                    case "isolated":
                    {
                        sound.Driver.Dispose();
                        var driver = new XenoSoundDriver(disc.Executable()); int n = int.Parse(part[1]);
                        driver.LoadBank(disc.File(disc.Directories[0x1c] + sound.MusicBank(n).Bank * 2 + 0x11));
                        driver.LoadBank(disc.File(disc.Directories[1]));
                        var (h, _) = driver.OpenMusic(disc.File(disc.Directories[0x1c] + n * 2 + 0x12)); driver.StartMusic(h, 127, 0); handle = (uint)h;
                        sound = new XenoSound(disc, driver); reference = "music-" + n; break;
                    }
                    case "sound": sound.Driver.PlaySound(int.Parse(part[1]), 0x7f, 0x40); reference = "sound-" + part[1]; break;
                    case "fieldsound": sound.PlaySound(int.Parse(part[1]), int.Parse(part[2])); reference = "sound-" + part[1]; break;
                    default: throw new ArgumentException("Unknown item " + item);
                }
                var pcm = new List<short>((int)(seconds * 44100 * 2) + 1000);
                long ticks = (long)(seconds * XenoSoundDriver.TickRate);
                var requested = new SortedSet<string>(); int unresolved = 0;
                watch.Restart(); double sampling = 0;
                for (long tick = 0; tick < ticks; tick++)
                {
                    if (tick == switchTick) sound.PlayMusic(int.Parse(part[2]));
                    sound.Driver.Step(pcm);
                    if (tick % 240 == 120)
                    {
                        long s = Stopwatch.GetTimestamp();
                        uint music = handle != 0 ? handle : (uint)sound.MusicHandle;
                        if (music != 0) foreach (var (want, bound) in Tracks(sound.Driver, music)) { requested.Add(want + "/" + bound); if (want != bound) unresolved++; }
                        sampling += Stopwatch.GetElapsedTime(s).TotalSeconds;
                    }
                }
                double render = watch.Elapsed.TotalSeconds - sampling;
                GD.Print($"XENO_SOUND_RENDER {item} audio_seconds={seconds:F1} render_seconds={render:F3} realtime_factor={seconds / render:F1} cpu_ms_per_audio_second={render / seconds * 1000:F2} setup_seconds={setup:F3} peak={pcm.Max(s => Math.Abs((int)s))} track_banks={string.Join(' ', requested)} unresolved_track_samples={unresolved}");
                if (options.TryGetValue("out", out var outDir)) WriteWav(Path.Combine(outDir, item.Replace(':', '-') + ".wav"), pcm);
                if (part[0] != "isolated" && unresolved != 0) { failures++; GD.PushError($"{item}: tracks play from a bank other than the one they select."); }
                if (reference.Length != 0 && options.TryGetValue("references", out var refDir) && System.IO.File.Exists(Path.Combine(refDir, reference + ".raw")))
                {
                    byte[] raw = System.IO.File.ReadAllBytes(Path.Combine(refDir, reference + ".raw"));
                    var expected = new short[raw.Length / 2]; Buffer.BlockCopy(raw, 0, expected, 0, expected.Length * 2);
                    int length = Math.Min(pcm.Count, expected.Length) & ~1;
                    double correlation = Correlate(pcm, expected, length);
                    long exact = 0; int maxDiff = 0;
                    for (int i = 0; i < length; i++) { int d = Math.Abs(pcm[i] - expected[i]); if (d == 0) exact++; maxDiff = Math.Max(maxDiff, d); }
                    GD.Print($"XENO_SOUND_COMPARE {item} reference={reference}.ogg samples={length} correlation={correlation:F5} exact={exact} max_diff={maxDiff}");
                }
                sound.Driver.Dispose();
            }
            GetTree().Quit(failures == 0 ? 0 : 1);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }

    /// <summary>Active tracks of a music handle: (requested bank +0x25, id of the bank the track is bound to, +0x2c -> +0x20).</summary>
    private static List<(int, int)> Tracks(XenoSoundDriver driver, uint handle)
    {
        var result = new List<(int, int)>();
        int count = driver.ReadMemory(driver.ReadWord(handle + 8) + 20, 1)[0];
        byte[] state = driver.ReadMemory(handle + 0x94, count * 0x158);
        for (int track = 0; track < count; track++)
        {
            int at = track * 0x158; if ((state[at] & 1) == 0) continue;
            uint bank = BinaryPrimitives.ReadUInt32LittleEndian(state.AsSpan(at + 0x2c));
            result.Add((state[at + 0x25], bank == 0 ? -1 : BinaryPrimitives.ReadUInt16LittleEndian(driver.ReadMemory(bank + 0x20, 2))));
        }
        return result;
    }

    private static double Correlate(List<short> a, short[] b, int length)
    {
        double ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < length; i++) { double x = a[i], y = b[i]; ab += x * y; aa += x * x; bb += y * y; }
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
