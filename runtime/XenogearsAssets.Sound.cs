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
        }
        return _sound;
    }
}
