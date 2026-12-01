// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Sound;

/// <summary>A community pack's stand-in for numbered music pieces (content key <c>music/N</c>, N the driver's piece number).</summary>
public interface IMusicReplacement
{
    /// <summary>Whether piece <paramref name="music"/> has a replacement.</summary>
    bool Has(int music);
    /// <summary>Starts the replacement of <paramref name="music"/> at <paramref name="volume"/> (0..1), dropping the playing one.</summary>
    void Start(int music, float volume);
    /// <summary>Stops the playing replacement.</summary>
    void Stop();
    /// <summary>Keeps the playing replacement paused at its position (the piece is held, 8004f348).</summary>
    void Hold();
    /// <summary>Resumes the held replacement from its position, rising from silence over <paramref name="seconds"/>.</summary>
    void Resume(float seconds);
    /// <summary>Stops the held replacement.</summary>
    void CloseHeld();
    /// <summary>Ramps the playing replacement to <paramref name="volume"/> (0..1) over <paramref name="seconds"/>.</summary>
    void Fade(float volume, float seconds);
}

public sealed partial class XenoSound
{
    /// <summary>The enabled packs' music (<see cref="IMusicReplacement"/>); null plays every piece from the disc. A replaced
    /// piece is still opened and run by the driver, silent, so every script word that follows the music keeps its retail
    /// value; its volume commands move the replacement instead.</summary>
    public IMusicReplacement? Replacement { get; set; }
    private bool _replaced, _heldReplaced;

    /// <summary>The held piece resumes over 0xf0 ticks (80039b68): a replaced one through its replacement, the driver silent.</summary>
    private void ResumeHeld()
    {
        if (_heldReplaced) { Driver.ResumeMusic(_music, 0, 0); Replacement!.Resume(0xf0 / 240f); _replaced = true; _heldReplaced = false; return; }
        _replaced = false;
        Driver.ResumeMusic(_music, 0x7f, 0xf0);
    }

    /// <summary>The release (8001b5e8) of a replaced piece: held with it, or stopped.</summary>
    private void ReleaseReplacement(bool hold)
    {
        if (hold) { if (_heldReplaced && !_replaced) Replacement!.CloseHeld(); if (_replaced) Replacement!.Hold(); _heldReplaced = _replaced; }
        else if (_replaced) Replacement!.Stop();
        _replaced = false;
    }
}
