// SPDX-License-Identifier: AGPL-3.0-only
using System.Collections.Generic;

namespace Xeno.Field;

/// <summary>
/// The field opcodes' view of the one sound service (runtime: <c>Xeno.Sound.XenoSound</c>). Each member is one retail
/// routine the handlers call; channels named "driver channel" are the driver's numbering (field channel * 2).
/// </summary>
public interface IFieldSound
{
    /// <summary>800855c8: stops field channel <paramref name="channel"/> &amp; 7 and plays the sound there.</summary>
    void PlaySound(int sound, int volume, int pan, int channel);
    /// <summary>80085634: sound 0 stops field channel <paramref name="channel"/> &amp; 7; otherwise records the sound
    /// (800b21b8) and plays it there at 0x7f / 0x40.</summary>
    void PlayOrStopSound(int sound, int channel);
    /// <summary>8003a20c: stops the sound of a driver channel.</summary>
    void StopChannel(int driverChannel);
    /// <summary>80039f9c: plays a sound on a driver channel at the volume and pan.</summary>
    void PlayOnChannel(int sound, int driverChannel, int volume, int pan);
    /// <summary>8003a450: volume ramp of a driver channel.</summary>
    void FadeChannel(int driverChannel, int volume, int ticks);
    /// <summary>8003a344: sets a driver channel's volume at once (track +0x76 = value &lt;&lt; 8, the word 8003a450 ramps).</summary>
    void SetChannelVolume(int driverChannel, int volume);
    /// <summary>8003a55c: pan of a driver channel (track +0x74 = pan &lt;&lt; 8).</summary>
    void PanChannel(int driverChannel, int pan);
    /// <summary>8003a5d0(-1): bit per driver track that is playing.</summary>
    int PlayingTracks();
    /// <summary>8004f36c: the field's music piece has been started (80085ed0).</summary>
    bool MusicActive { get; }
    /// <summary>8004f324: the field music requested by scripts (0xff = none).</summary>
    int RequestedMusic { get; set; }
    /// <summary>8004f308: -1 while the per-frame music step (80078b5c -> 80085c90) has work left.</summary>
    int PendingMusic { get; set; }
    /// <summary>8004f354 == 1: the requested piece's bank is still streaming.</summary>
    bool MusicBankLoading { get; }
    /// <summary>8004f340: 0 = the next start is silent (72), -1 = full volume (75).</summary>
    int MusicStartVolume { get; set; }
    /// <summary>80085eec: closes a held piece (8004f2fc).</summary>
    void CloseHeldMusic();
    /// <summary>8001b66c: stops and releases the started piece and its bank.</summary>
    void ReleaseMusic();
    /// <summary>80085b20(music, 0): the field-change music request (bank stream, sequence read, step armed).</summary>
    void RequestMusic(int music);
    /// <summary>8003a89c(80062528, ...): music volume ramp.</summary>
    void FadeMusic(int volume, int ticks);
    /// <summary>8003a948(80062528, ...): music pitch ramp in semitones.</summary>
    void ShiftMusic(int semitones, int ticks);
    /// <summary>8003a838(80062528, ...): music tempo ramp, 0x100 the piece's own (0 means 0x100).</summary>
    void ScaleMusicTempo(int scale, int ticks);
    /// <summary>fe b0 phase 0 (8008ab9c): frees field slot <paramref name="slot"/>'s bank (80038310) and reads bank
    /// resource <paramref name="resource"/> (800afd0c) for phase 1.</summary>
    void BeginBankChange(int slot, int resource);
    /// <summary>fe b0 phase 1 (8008ab10): loads the read bank (80037fd8) into the slot named in phase 0.</summary>
    void FinishBankChange();
    /// <summary>80085788: the movie's cue list (fe a0) is loaded and its cursor placed (the movie loop, cue list != 0xff).</summary>
    void StartMovieCues(int list);
    /// <summary>80085678: plays the cues the shown frame (800b06a0) has reached, counted from the first frame (800c3a2c).</summary>
    void StepMovieCues(int firstFrame, int frame);
    /// <summary>80085738: stops the sounds and releases the cue set when the movie loop ends.</summary>
    void EndMovieCues();
    /// <summary>80038d18: the CD-input volume (XA audio) to <paramref name="volume"/> (0..0x7fff) over
    /// <paramref name="ticks"/> driver ticks (0: at once).</summary>
    void RampCdVolume(int volume, int ticks);
}

/// <summary>Records every call (for retail cases and scripts run without a sound service).</summary>
public sealed class RecordingFieldSound : IFieldSound
{
    public readonly List<string> Calls = new();
    public int Tracks;
    public bool MusicActive { get; set; }
    public int RequestedMusic { get; set; } = 0xff;
    public int PendingMusic { get; set; }
    public bool MusicBankLoading { get; set; }
    public int MusicStartVolume { get; set; }
    public void CloseHeldMusic() => Calls.Add("close-held");
    public void ReleaseMusic() => Calls.Add("release");
    public void RequestMusic(int music) => Calls.Add($"request {music}");
    public void PlaySound(int sound, int volume, int pan, int channel) => Calls.Add($"sound {sound} {volume} {pan} {channel}");
    public void PlayOrStopSound(int sound, int channel) => Calls.Add($"sound-or-stop {sound} {channel}");
    public void StopChannel(int driverChannel) => Calls.Add($"stop-channel {driverChannel}");
    public void PlayOnChannel(int sound, int driverChannel, int volume, int pan) => Calls.Add($"play-channel {sound} {driverChannel} {volume} {pan}");
    public void FadeChannel(int driverChannel, int volume, int ticks) => Calls.Add($"fade-channel {driverChannel} {volume} {ticks}");
    public void SetChannelVolume(int driverChannel, int volume) => Calls.Add($"channel-volume {driverChannel} {volume}");
    public void PanChannel(int driverChannel, int pan) => Calls.Add($"pan-channel {driverChannel} {pan}");
    public int PlayingTracks() { Calls.Add("playing"); return Tracks; }
    public void FadeMusic(int volume, int ticks) => Calls.Add($"fade-music {volume} {ticks}");
    public void ShiftMusic(int semitones, int ticks) => Calls.Add($"shift-music {semitones} {ticks}");
    public void ScaleMusicTempo(int scale, int ticks) => Calls.Add($"tempo-music {scale} {ticks}");
    public void BeginBankChange(int slot, int resource) => Calls.Add($"bank-begin {slot} {resource}");
    public void FinishBankChange() => Calls.Add("bank-finish");
    public void StartMovieCues(int list) => Calls.Add($"cues-start {list}");
    public void StepMovieCues(int firstFrame, int frame) => Calls.Add($"cues {firstFrame} {frame}");
    public void EndMovieCues() => Calls.Add("cues-end");
    public void RampCdVolume(int volume, int ticks) => Calls.Add($"cd-volume {volume} {ticks}");
}
