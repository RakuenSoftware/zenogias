// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Audio;

namespace Xeno.Sound;

/// <summary>Backend-free replacement OGG music player backed by <see cref="IAudioHost"/>.</summary>
public sealed class PortableMusicReplacement : IMusicReplacement
{
    private const string ActiveId = "xeno_bgm_active", HeldId = "xeno_bgm_held";
    private readonly IAudioHost _audio;
    private readonly Func<int, string?> _sourcePath;
    private readonly Action<string>? _log;
    private bool _playing, _held;
    private float _volume = 1f, _fadeFrom = 1f, _fadeTo = 1f, _fadeDuration, _fadeElapsed;

    public PortableMusicReplacement(IAudioHost audio, Func<int, string?> sourcePath, Action<string>? log = null)
    {
        _audio = audio;
        _sourcePath = sourcePath;
        _log = log;
    }

    public bool Has(int music) => _sourcePath(music) != null;

    public void Start(int music, float volume)
    {
        Stop();
        string path = _sourcePath(music) ?? throw new InvalidOperationException($"Music {music} lost its replacement.");
        _volume = Math.Clamp(volume, 0f, 1f);
        _fadeDuration = 0f;
        _audio.PlayOgg(ActiveId, path, LinearToDb(_volume));
        _playing = true;
        _log?.Invoke($"XENO_MUSIC replaced music={music} by={path}");
    }

    public void Stop()
    {
        _fadeDuration = 0f;
        if (_playing) { _audio.Stop(ActiveId); _playing = false; }
    }

    public void Hold()
    {
        CloseHeld();
        _fadeDuration = 0f;
        if (_playing) { _audio.SetPaused(ActiveId, true); _held = true; _playing = false; }
    }

    public void Resume(float seconds)
    {
        if (!_held) return;
        _held = false;
        _playing = true;
        _volume = 0f;
        _audio.SetVolumeDb(ActiveId, LinearToDb(0f));
        _audio.SetPaused(ActiveId, false);
        Fade(1f, seconds);
    }

    public void CloseHeld()
    {
        if (_held) { _audio.Stop(ActiveId); _held = false; }
    }

    public void Fade(float volume, float seconds)
    {
        if (!_playing) return;
        float target = Math.Clamp(volume, 0f, 1f);
        if (seconds <= 0f)
        {
            _fadeDuration = 0f;
            _volume = target;
            _audio.SetVolumeDb(ActiveId, LinearToDb(_volume));
            return;
        }
        _fadeFrom = _volume;
        _fadeTo = target;
        _fadeDuration = seconds;
        _fadeElapsed = 0f;
    }

    public void Process(double delta)
    {
        if (!_playing || _fadeDuration <= 0f) return;
        _fadeElapsed += (float)delta;
        float t = Math.Clamp(_fadeElapsed / _fadeDuration, 0f, 1f);
        _volume = _fadeFrom + (_fadeTo - _fadeFrom) * t;
        _audio.SetVolumeDb(ActiveId, LinearToDb(_volume));
        if (t >= 1f) _fadeDuration = 0f;
    }

    private static float LinearToDb(float linear) =>
        linear <= 0.0001f ? -80f : 20f * MathF.Log10(linear);
}
