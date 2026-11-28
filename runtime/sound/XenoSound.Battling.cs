// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Sound;

/// <summary>The Battling program's driver calls (<see cref="Xeno.Battling.BattlingSound"/>) on the one sound service.</summary>
public sealed partial class XenoSound : Xeno.Battling.IBattlingSoundOutput
{
    /// <summary>8003a5d0(sound): the mask of the driver channels playing the sound.</summary>
    public int SoundChannels(int sound) => Driver.SoundChannels(sound);
}
