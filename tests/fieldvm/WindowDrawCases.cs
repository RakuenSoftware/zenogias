// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// window-draw --scenarios=FILE --cases=FILE: the retail window-drawing oracle (retail_window_draw.py) against the runtime's
/// one path. Each scenario opens its windows (800807b4 + <see cref="FieldDialogueWindows.Open"/>) at the frames retail did and
/// runs the windows' frame with its drawing (<see cref="FieldDialogueWindows.Frame(int, int, IFieldTextSource, Action{int, byte}, int, FieldWindowPackets?, IFieldWindowSink?)"/>);
/// every frame's packets (GPU order, word for word) and strip loads are compared, and on the oracle's dump frames the VRAM
/// words each textured packet samples, from the runtime's own VRAM (shared field TIMs, text palette, portraits, strips).
/// </summary>
internal static class WindowDrawCases
{
    public static int Run(string image, string scenariosPath, string casesPath)
    {
        using var disc = XenoDisc.OpenImage(image);
        var overlay = XenoDisc.Unpack(disc.DirectoryFile(FieldVram.OverlayDirectory, FieldVram.OverlayFile));
        var packets = new FieldWindowPackets(overlay);
        var names = XenoNames.Load(disc);
        var source = new FieldTextSource(XenoFont.Load(disc), XenoDisc.Unpack(disc.DirectoryFile(1, 5)), slot => XenoText.Encode(names[slot]),
            code => throw new InvalidOperationException($"0f 05 {code + 0x80:x2}: the party name map is not part of the window scenarios."), FieldTextSource.ButtonMap(disc.Executable()), LabelRaster.Fallback(disc));
        var shared = new FieldSharedResources(disc);
        using var scenarios = JsonDocument.Parse(File.ReadAllText(scenariosPath));
        using var cases = JsonDocument.Parse(File.ReadAllText(casesPath));
        var results = cases.RootElement.GetProperty("cases").EnumerateArray().ToArray();
        int frames = 0, packetCount = 0, texelCount = 0, failures = 0, index = 0;
        foreach (var scenario in scenarios.RootElement.EnumerateArray())
        {
            var expected = results[index++]; string name = scenario.GetProperty("name").GetString()!;
            var archive = new FieldArchive(disc.Field(scenario.GetProperty("field").GetInt32()));
            var vram = shared.SharedVram.Clone();
            FieldWindowPackets.UploadTextPalette(vram, disc.Executable());
            var windows = new FieldDialogueWindows(); var sink = new FieldWindowFrame();
            var confirm = scenario.TryGetProperty("confirm", out var c) ? c.EnumerateArray().Select(e => e.GetInt32()).ToHashSet() : [];
            var down = scenario.TryGetProperty("down", out var d) ? d.EnumerateArray().Select(e => e.GetInt32()).ToHashSet() : [];
            var pad = scenario.TryGetProperty("pad", out var p) ? p.EnumerateArray().ToDictionary(e => e[0].GetInt32(), e => (e[1].GetInt32(), e[2].GetInt32())) : [];
            var opens = scenario.GetProperty("opens").EnumerateArray().ToArray();
            int transition = 8; string? failure = null;
            foreach (var frame in expected.GetProperty("frames").EnumerateArray())
            {
                int at = frame.GetProperty("frame").GetInt32();
                foreach (var open in opens.Where(o => o.GetProperty("frame").GetInt32() == at))
                {
                    int I(string key) => open.GetProperty(key).GetInt32();
                    var owner = new FieldScriptEntity { DialoguePortrait = (byte)I("portrait"), Flags12C = (uint)open.GetProperty("flags12c").GetInt64() };
                    if (owner.DialoguePortrait != 0xff)
                    {
                        int files = (int)(0x800ae1e0u - FieldVram.OverlayBase) + 2 * owner.DialoguePortrait;
                        FieldPortraits.Upload(vram, overlay, (int)(owner.Flags12C >> 2) & 7, DialoguePortraitPictures.File(disc, overlay[files]), DialoguePortraitPictures.File(disc, overlay[files + 1]));
                    }
                    transition = I("transition");
                    int window = windows.Allocate();
                    if (window != I("window")) { failure = $"frame {at}: 800807b4 gave window {window}, retail {I("window")}"; break; }
                    windows.OpenMask |= (ushort)(1 << window);
                    var point = open.GetProperty("point").EnumerateArray().Select(e => e.GetInt32()).ToArray();
                    var numbers = open.GetProperty("numbers").EnumerateArray().Select(e => e.GetInt32()).ToArray();
                    if (open.TryGetProperty("record", out var record)) windows[window].Flags = (ushort)record.GetInt32();   // 8009c5a8's +0x3f4
                    windows.Open(new FieldDialogueRequest(I("x"), I("y"), I("message"), window, I("width"), I("height"), I("owner"), I("anchor"), I("mode"), I("facing"), I("flags")),
                        owner, 0, () => (point[0], point[1]), transition, numbers, archive.Dialogue, packets);
                }
                if (failure != null) break;
                if (scenario.TryGetProperty("choices", out var choices))
                    foreach (var choice in choices.EnumerateArray().Where(o => o.GetProperty("frame").GetInt32() == at))
                    {
                        // a9's choice start (FieldInterpreter.Dialogue): +0x364 = 0, first / count / cursor, the lines' colour.
                        var window = windows[choice.GetProperty("window").GetInt32()]; int lines = choice.GetProperty("lines").GetInt32();
                        window.Choice = 0; window.ChoiceFirst = (short)(lines >> 4); window.ChoiceCount = (short)((lines & 0xf) - (lines >> 4) + 1); window.ChoiceCursor = 0;
                        window.Text.Colour(0xef, 0x1e, 0xf0);
                    }
                if (scenario.TryGetProperty("closes", out var closes))
                    foreach (var close in closes.EnumerateArray().Where(o => o.GetProperty("frame").GetInt32() == at)) windows[close.GetProperty("window").GetInt32()].State = 0;
                int pressed = confirm.Contains(at) ? 0x20 : 0, repeated = pressed | (down.Contains(at) ? 0x4000 : 0);
                if (pad.TryGetValue(at, out var word)) (pressed, repeated) = word;
                sink.Clear();
                windows.Frame(pressed, repeated, source, (_, _) => { }, transition, packets, sink);
                foreach (var (x, y, w, h, words) in sink.Uploads) vram.Write(x, y, w, h, words);
                var ours = sink.Drawn().Select(p => p.Words).ToArray();
                var theirs = frame.GetProperty("packets").EnumerateArray().Select(p => p.EnumerateArray().Select(e => (uint)e.GetInt64()).ToArray()).ToArray();
                frames++; packetCount += theirs.Length;
                if (ours.Length != theirs.Length || ours.Zip(theirs).Any(pair => !pair.First.SequenceEqual(pair.Second)))
                {
                    int first = Enumerable.Range(0, Math.Min(ours.Length, theirs.Length)).FirstOrDefault(i => !ours[i].SequenceEqual(theirs[i]), Math.Min(ours.Length, theirs.Length));
                    failure = $"frame {at}: packets differ at {first} of {theirs.Length} (ours {ours.Length}): retail {Hex(theirs.ElementAtOrDefault(first))}, ours {Hex(ours.ElementAtOrDefault(first))}";
                    break;
                }
                var loads = frame.GetProperty("loads").EnumerateArray().ToArray();
                if (loads.Length != sink.Uploads.Count) { failure = $"frame {at}: {sink.Uploads.Count} strip loads, retail {loads.Length}"; break; }
                for (int i = 0; i < loads.Length && failure == null; i++)
                {
                    var l = loads[i].EnumerateArray().ToArray(); var (x, y, w, h, words) = sink.Uploads[i];
                    string hex = string.Concat(words.Select(word => $"{word & 0xff:x2}{word >> 8:x2}"));
                    if ((l[0].GetInt32(), l[1].GetInt32(), l[2].GetInt32(), l[3].GetInt32()) != (x, y, w, h) || l[4].GetString() != hex)
                        failure = $"frame {at}: strip load {i} differs: retail ({l[0]},{l[1]}) {l[2]}x{l[3]}, ours ({x},{y}) {w}x{h}";
                }
                if (failure != null) break;
                if (frame.TryGetProperty("texels", out var texels))
                {
                    var sampled = Samples(vram, ours); int k = 0;
                    foreach (var packet in texels.EnumerateArray())
                    {
                        if (packet.ValueKind == JsonValueKind.Array)
                        {
                            var want = packet.EnumerateArray().Select(e => e.GetInt32()).ToArray();
                            if (sampled[k] is not { } have || !have.SequenceEqual(want)) { failure = $"frame {at}: packet {k} ({Hex(ours[k])}) samples other texels"; break; }
                            texelCount += want.Length;
                        }
                        k++;
                    }
                    if (failure != null) break;
                }
            }
            if (failure != null) { failures++; Console.WriteLine($"{name}: {failure}"); }
            else Console.WriteLine($"{name}: match");
        }
        Console.WriteLine($"retail window drawing: {index - failures} of {index} scenarios match ({frames} frames, {packetCount} packets, {texelCount} texels)");
        return failures == 0 ? 0 : 1;
    }

    private static string Hex(uint[]? words) => words == null ? "-" : string.Join(' ', words.Select(w => w.ToString("x8")));

    /// <summary>The VRAM words each textured packet samples (SPRT through the draw mode's page and window, POLY_FT4 through
    /// its own page), as the GPU addresses them; null for the others.</summary>
    private static int[]?[] Samples(PsxVram vram, uint[][] packets)
    {
        var result = new int[]?[packets.Length]; int mode = 0; uint window = 0;
        for (int index = 0; index < packets.Length; index++)
        {
            var w = packets[index]; int code = (int)(w[0] >> 24);
            if (code == 0xe1) { mode = (int)(w[0] & 0x7ff); window = w.Length > 1 && w[1] >> 24 == 0xe2 ? w[1] & 0xfffff : 0; }
            var points = new List<(int, int)>(); int page = mode, clut = 0; uint windowed = window;
            if (code is >= 0x64 and <= 0x67)
            {
                int u = (int)(w[2] & 0xff), v = (int)(w[2] >> 8 & 0xff); clut = (int)(w[2] >> 16);
                for (int j = 0; j < (int)(w[3] >> 16); j++) for (int i = 0; i < (int)(w[3] & 0xffff); i++) points.Add((u + i, v + j));
            }
            else if (code is >= 0x2c and <= 0x2f)
            {
                clut = (int)(w[2] >> 16); page = (int)(w[4] >> 16); windowed = 0;
                int[] us = [(int)(w[2] & 0xff), (int)(w[4] & 0xff), (int)(w[6] & 0xff), (int)(w[8] & 0xff)], vs = [(int)(w[2] >> 8 & 0xff), (int)(w[4] >> 8 & 0xff), (int)(w[6] >> 8 & 0xff), (int)(w[8] >> 8 & 0xff)];
                for (int v = vs.Min(); v <= vs.Max(); v++) for (int u = us.Min(); u <= us.Max(); u++) points.Add((u, v));
            }
            else continue;
            int mx = (int)(windowed & 0x1f) * 8, my = (int)(windowed >> 5 & 0x1f) * 8, ox = (int)(windowed >> 10 & 0x1f) * 8, oy = (int)(windowed >> 15 & 0x1f) * 8;
            int per = (page >> 7 & 3) switch { 0 => 4, 1 => 2, _ => 1 }, bits = 16 / per, px = (page & 0xf) * 64, py = (page >> 4 & 1) * 256, cx = (clut & 0x3f) * 16, cy = clut >> 6 & 0x1ff;
            result[index] = points.Select(p =>
            {
                int u = p.Item1 & 0xff, v = p.Item2 & 0xff; u = u & ~mx | ox & mx; v = v & ~my | oy & my;
                int word = vram[(px + u / per) & 0x3ff, (py + v) & 0x1ff];
                return per == 1 ? word : (int)vram[(cx + (word >> u % per * bits & (1 << bits) - 1)) & 0x3ff, cy];
            }).ToArray();
        }
        return result;
    }
}
