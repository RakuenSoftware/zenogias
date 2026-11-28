// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Xeno.Disc;
using Xeno.Media;

// Movie decoder contracts against an independent reference decode of the same STR bytes.
//   mdec <disc.bin> <movie file number> <reference.yuv (yuvj420p frames)> <frames> [<str sha256>]
//   xa   <disc.bin> <movie file number> <reference.pcm (s16le stereo)> [<str sha256>]
//   bench <disc.bin> <movie file number>
//   dump <disc.bin> <movie file number> <out.str>
static int Fail(string message) { Console.Error.WriteLine("XENO_MEDIA_FAIL " + message); return 1; }

try
{
    string command = args[0];
    using var disc = XenoDisc.OpenImage(args[1]);
    int movie = int.Parse(args[2]);
    byte[] raw = disc.Movie(movie);
    string digest = Convert.ToHexStringLower(SHA256.HashData(raw));
    switch (command)
    {
        case "channels":
        {
            // XA audio sectors per (file, channel) byte pair (sector +16 / +17).
            var seen = new SortedDictionary<int, int>();
            for (int at = 0; at < raw.Length; at += 2352) if ((raw[at + 18] & 0x0e) == 0x04) { int key = raw[at + 16] << 8 | raw[at + 17]; seen[key] = seen.GetValueOrDefault(key) + 1; }
            Console.WriteLine($"movie {movie} sectors={raw.Length / 2352} xa: " + string.Join(" ", System.Linq.Enumerable.Select(seen, kv => $"file{kv.Key >> 8}/ch{kv.Key & 0xff}={kv.Value}")));
            return 0;
        }
        case "dump":
            File.WriteAllBytes(args[3], raw); Console.WriteLine($"dumped movie {movie} sectors={raw.Length / 2352} sha256={digest}"); return 0;
        case "mdec":
        {
            if (args.Length > 5 && args[5] != digest) return Fail("reference was made from different STR bytes");
            byte[] reference = File.ReadAllBytes(args[3]); int frames = int.Parse(args[4]);
            var stream = new StrStream(raw); var audio = new List<short>();
            long exact = 0, total = 0; int maxDiff = 0, checkedFrames = 0, at = 0;
            while (checkedFrames < frames && stream.Next(audio) is { } frame)
            {
                int w = frame.Width, h = frame.Height, size = w * h * 3 / 2;
                var planes = new byte[size];
                Mdec.Decode(frame.Bitstream, w, h, planes.AsSpan(0, w * h), planes.AsSpan(w * h, w * h / 4), planes.AsSpan(w * h * 5 / 4, w * h / 4));
                if (at + size > reference.Length) return Fail("reference has fewer frames");
                for (int i = 0; i < size; i++)
                {
                    int d = Math.Abs(planes[i] - reference[at + i]); if (d == 0) exact++; maxDiff = Math.Max(maxDiff, d); total++;
                }
                at += size; checkedFrames++;
            }
            if (checkedFrames != frames) return Fail("stream ended early");
            Console.WriteLine($"XENO_MDEC_CONTRACT movie={movie} frames={checkedFrames} samples={total} exact={exact} max_diff={maxDiff} str_sha256={digest}");
            return exact == total ? 0 : Fail("MDEC output differs from the reference decode");
        }
        case "xa":
        {
            if (args.Length > 4 && args[4] != digest) return Fail("reference was made from different STR bytes");
            byte[] reference = File.ReadAllBytes(args[3]);
            var stream = new StrStream(raw); var audio = new List<short>();
            while (stream.Next(audio) is not null) { }
            int count = Math.Min(audio.Count, reference.Length / 2), exact = 0, maxDiff = 0;
            for (int i = 0; i < count; i++)
            {
                int d = Math.Abs(audio[i] - BitConverter.ToInt16(reference, i * 2)); if (d == 0) exact++; maxDiff = Math.Max(maxDiff, d);
            }
            Console.WriteLine($"XENO_XA_CONTRACT movie={movie} rate={stream.AudioRate} stereo={stream.AudioStereo} samples={audio.Count} reference={reference.Length / 2} exact={exact} max_diff={maxDiff}");
            return audio.Count == reference.Length / 2 && maxDiff <= 1 ? 0 : Fail("XA output differs from the reference decode");
        }
        case "bench":
        {
            var watch = Stopwatch.StartNew(); var stream = new StrStream(raw); var audio = new List<short>(); int frames = 0; double last = 0;
            byte[] planes = new byte[320 * 224 * 3 / 2], rgb = new byte[320 * 224 * 3];
            while (stream.Next(audio) is { } frame)
            {
                int w = frame.Width, h = frame.Height;
                if (planes.Length < w * h * 3 / 2) { planes = new byte[w * h * 3 / 2]; rgb = new byte[w * h * 3]; }
                Mdec.Decode(frame.Bitstream, w, h, planes.AsSpan(0, w * h), planes.AsSpan(w * h, w * h / 4), planes.AsSpan(w * h * 5 / 4, w * h / 4));
                Mdec.ToRgb(planes.AsSpan(0, w * h), planes.AsSpan(w * h, w * h / 4), planes.AsSpan(w * h * 5 / 4, w * h / 4), w, h, rgb);
                frames++; last = frame.Time;
            }
            double seconds = (double)raw.Length / 2352 / StrStream.SectorsPerSecond;
            Console.WriteLine($"XENO_MOVIE_BENCH movie={movie} frames={frames} movie_seconds={seconds:F2} decode_seconds={watch.Elapsed.TotalSeconds:F3} realtime_factor={seconds / watch.Elapsed.TotalSeconds:F1} fps={frames / seconds:F2} audio_samples={audio.Count / 2}");
            return 0;
        }
        default: return Fail("unknown command " + command);
    }
}
catch (Exception error) { return Fail(error.ToString()); }
