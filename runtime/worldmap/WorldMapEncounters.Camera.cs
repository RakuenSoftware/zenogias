using System;

namespace Xeno;

/// <summary>The playable map's camera tasks (slots 9 and 10) and the draw task's view (<see cref="WorldMapCamera"/>), run after
/// the movers each frame, following the party's place 8009d55c.</summary>
public sealed partial class WorldMapEncounters
{
    public WorldMapCamera? Camera { get; private set; }
    private readonly int[] _followed = new int[4];

    /// <summary>8009d55c..8009d568 as the party's mover leaves them: x and z the party's place, y its mover's +0x2c (the
    /// controlled ship's height, else the ground under the place, 80093978), the fourth word 0.</summary>
    private ReadOnlySpan<int> Followed()
    {
        _followed[0] = _partyX; _followed[2] = _partyZ; _followed[3] = 0;
        _followed[1] = Ship is { State: not 1 } ship ? ship.Y : Package.GroundHeight(_partyX, _partyZ);
        return _followed;
    }

    /// <summary>The set-up's inits 80091430 / 80091b54 for the travel mode, with the followed heading 8009d52c.</summary>
    public void StartCamera(int travelMode, int heading)
    {
        Camera = new WorldMapCamera(Package); Camera.Start(travelMode, Followed(), heading);
    }

    /// <summary>Slots 9 and 10 and the view for this frame (held pad 8009cd4c, the followed heading 8009d52c); slot 9's message
    /// 0xb goes to the Yggdrasil task (800917ac).</summary>
    public void CameraFrame(int held, int heading)
    {
        var camera = Camera ?? throw new InvalidOperationException("The camera tasks run before the set-up's 80091430 / 80091b54.");
        if (camera.Frame(held, Followed(), heading) == 0xb)
            (Ship ?? throw new NotSupportedException("Camera slot 9 sends message 0xb (800917ac) with no Yggdrasil task.")).Send(0xb);
    }
}
