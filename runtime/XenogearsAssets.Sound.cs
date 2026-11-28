// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using Xeno.Disc;
using Xeno.Sound;

namespace Xeno;

public partial class XenogearsAssets
{
    private XenoSound? _sound;
    private XenoSoundPlayer? _soundPlayer;

    /// <summary>
    /// The game's one sound service: the original driver from the installed disc, booted once and streamed live by a
    /// <see cref="XenoSoundPlayer"/> under this node. Field scripts, battles, menus and the world map all call it.
    /// </summary>
    public XenoSound Sound(XenoDisc disc)
    {
        if (_sound == null)
        {
            _sound = XenoSound.Open(disc);
            _soundPlayer = new XenoSoundPlayer { Name = "XenoSound", Sound = _sound };
            AddChild(_soundPlayer);
            // Enabled packs replace numbered music pieces (music/N) as the driver opens them.
            var replacement = new XenoMusicReplacement(MusicReplacement); AddChild(replacement); _sound.Replacement = replacement;
            GD.Print($"XENO_SOUND_SERVICE disc={disc.Identifier} driver={XenoSoundDriver.DriverSha256[..16]} live=1");
        }
        _sound.Disc = disc; // the active disc's files (8004xxxx state and loaded banks stay, as on the console)
        return _sound;
    }
}
