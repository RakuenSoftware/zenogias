using Godot;
using System;
using Xeno.Disc;

namespace Xeno;

public partial class XenogearsAssets
{
    /// <summary>Where Startup copies the discs (<c>disc1/</c>, <c>disc2/</c>).</summary>
    public string DiscRoot = "user://xenogears/";
    private XenoDiscSet? _discs;
    private readonly WorldMapProgram?[] _worldMapPrograms = new WorldMapProgram?[XenoDiscSet.DiscCount];

    /// <summary>The installed Disc 1 and Disc 2, opened once (sizes verified) and shared by every decoder.</summary>
    public XenoDiscSet Discs
    {
        get
        {
            if (_discs != null) return _discs;
            string root = ProjectSettings.GlobalizePath(DiscRoot);
            if (!XenoDiscSet.IsInstalled(root)) throw new InvalidOperationException($"The Xenogears discs are not installed at {root} (disc1/ and disc2/ with disc.json).");
            return _discs = XenoDiscSet.Open(root);
        }
    }

    /// <summary>The world-map program of an installed disc, read once.</summary>
    public WorldMapProgram WorldMapProgram(int disc) => _worldMapPrograms[disc - 1] ??= Xeno.WorldMapProgram.Load(Discs.Disc(disc));

    /// <summary>A world-map configuration decoded from the installed disc.</summary>
    public WorldMapPackage WorldMap(int disc, int configuration) => WorldMapPackage.Load(Discs, disc, configuration, WorldMapProgram(disc));
}
