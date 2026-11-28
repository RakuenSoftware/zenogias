// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Xeno;

public enum AudioLoopMode : byte { Default, None, Samples }
public readonly record struct AssetAudioSettings(AudioLoopMode Mode, double StartSample, double SampleRate)
{
    public static AssetAudioSettings Load(JsonElement source)
    {
        if (!source.TryGetProperty("loop_start", out var start)) return default;
        if (start.ValueKind == JsonValueKind.Null) return new(AudioLoopMode.None, 0, 44100);
        double sample = start.GetDouble(), rate = source.TryGetProperty("sample_rate", out var supplied) ? supplied.GetDouble() : 44100;
        if (!double.IsFinite(sample) || sample < 0 || !double.IsFinite(rate) || rate <= 0) throw new FormatException("Invalid audio loop metadata.");
        return new(AudioLoopMode.Samples, sample, rate);
    }
}
public readonly record struct ContentOverride(string Path, AssetAudioSettings Audio);
public sealed record ContentPack(string Id, string Name, IReadOnlyDictionary<string, ContentOverride> Assets);
