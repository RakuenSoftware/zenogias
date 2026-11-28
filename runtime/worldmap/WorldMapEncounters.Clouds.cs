// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace Xeno;

public sealed partial class WorldMapEncounters
{
    /// <summary>The clouds (800863e0 at the playable set-up's 80072488; the hook 8009cd40 = 80086700 at 80072374). A battle
    /// keeps them: its return (80075968 / 80075ce0) only frees and rebuilds the primitive templates (800866c8 / 800865a0).</summary>
    public WorldMapClouds? Clouds { get; private set; }
    /// <summary>The quads the last <see cref="DrawClouds"/> linked, in the GPU's order.</summary>
    public readonly List<WorldMapQuad> CloudQuads = new();

    /// <summary>800863e0 from the playable set-up, drawing from the campaign's one generator (8003fa38).</summary>
    public void StartClouds(Func<int> random) => Clouds = WorldMapClouds.Start(Package.Program, random);

    /// <summary>80086798 at the end of the draw task (80071b60), with the camera tasks' view and words.</summary>
    public void DrawClouds(int centreY)
    {
        var clouds = Clouds ?? throw new InvalidOperationException("The draw task draws the clouds (80086798) before the set-up's 800863e0.");
        var camera = Camera ?? throw new InvalidOperationException("The clouds are drawn before the camera tasks start.");
        int h = Package.Program.Projection;
        CloudQuads.Clear();
        clouds.Draw(Package.Program, WorldMapClouds.MoverAddress, camera.View, camera.Camera, camera.Pitch, camera.Yaw, camera.Target[0], camera.Target[2], h, centreY, WorldMapTrees.Cue(Package), CloudQuads);
        WorldMapQuadOrder.DrawOrder(CloudQuads);
    }
}
