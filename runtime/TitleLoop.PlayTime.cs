// SPDX-License-Identifier: AGPL-3.0-only
using Godot;

namespace Xeno;

public partial class TitleLoop
{
    private double _playTimeFraction;
    /// <summary>
    /// 8003634c (the vertical-blank callback) adds one to the play-time counter 80059488 every 1/60 s, whatever runs: field,
    /// battle, movie or menu. The campaign's counter advances the same way while a campaign exists.
    /// </summary>
    private void AdvancePlayTime(double delta)
    {
        if (Campaign==null || Failure!="") { _playTimeFraction=0; return; }
        _playTimeFraction+=delta*60; int whole=(int)_playTimeFraction;
        if (whole<=0) return;
        _playTimeFraction-=whole; Campaign.PlayTime=unchecked(Campaign.PlayTime+(uint)whole);
    }
}
