// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>The playable map's camera tasks (slots 9 and 10) and the draw task's view (<see cref="WorldMapCamera"/>), run after
/// the movers each frame, following the party's place 8009d55c.</summary>
public sealed partial class WorldMapEncounters
{
    public WorldMapCamera? Camera { get; private set; }
    /// <summary>Task slot 8, the spin of the Yggdrasil's instances 2 and 3.</summary>
    public WorldMapShipParts? ShipParts { get; private set; }
    /// <summary>Task slot 11, the screen centre y 8009be0c.</summary>
    public WorldMapScreenOffset? ScreenOffset { get; private set; }
    private readonly int[] _followed = new int[4];
    /// <summary>8009d560 as the party's mover last wrote it: the leader Gear's +0x2c (<see cref="WorldMapGear.Y"/>: 8008c614 its
    /// init, 8008cc68 / 8008cebc each frame it drives or walks in), the Yggdrasil's (8008e7e0 the boarding, 800905e8 / 8008ecf4 /
    /// 8008f9c4 its frames); null on foot, where the ground under the place is taken.</summary>
    private int? _partyY;

    /// <summary>8009d55c..8009d568 as the party's mover leaves them: x and z the party's place, y its mover's +0x2c (the
    /// controlled ship's height, the leader Gear's, else the ground under the place, 80093978), the fourth word 0.</summary>
    private ReadOnlySpan<int> Followed()
    {
        _followed[0] = _partyX; _followed[2] = _partyZ; _followed[3] = 0;
        _followed[1] = _partyY ?? Package.GroundHeight(_partyX, _partyZ);
        // 800905e8: the scripted departure writes its place (with its height +0x2c) every frame.
        if (Departure is { Y: int high } departure) { _followed[0] = departure.X; _followed[1] = high; _followed[2] = departure.Z; }
        return _followed;
    }

    /// <summary>8009d55c as a party task on foot writes it (8008ab24 / 8008adc0): the place, its height the ground under it, for a
    /// caller that walks the party itself (the playable effects contract).</summary>
    public void Follow(int x, int z) { _partyX = x; _partyZ = z; _partyY = null; }

    /// <summary>The set-up's inits 80091430 / 80091b54 for the travel mode, with the followed heading 8009d52c.</summary>
    public void StartCamera(int travelMode, int heading)
    {
        // 800906e0: slot 8, the Yggdrasil's turning parts, before the camera tasks.
        ShipParts = new WorldMapShipParts(Package.Program, travelMode);
        Camera = new WorldMapCamera(Package); Camera.Start(travelMode, Followed(), heading);
        // 80092234: slot 11 over the cleared bss (8009be0c = 0).
        ScreenOffset = new WorldMapScreenOffset(Package.Program, travelMode);
        if (Ship != null) Ship.Camera = Camera;
    }

    /// <summary>Slots 9 and 10 and the view for this frame (held pad 8009cd4c, the followed heading 8009d52c: the arrival's, or the
    /// Yggdrasil's while it is the mover); slot 9's message 0xb goes to the Yggdrasil task (800917ac).</summary>
    /// <summary>This frame's last object-task write to the scratch 1f8000a0 (<see cref="WorldMapSeaObjectSet.ScratchAngles"/>).</summary>
    private (short P, short H, short R)? _objectAngles;

    /// <summary>After the object pass: its write to 1f8000a0 (if any) is the newest the ship's next frame can read.</summary>
    private void ObjectAngles()
    {
        _objectAngles = SeaObjects?.ScratchAngles;
        if (_objectAngles is { } written) Ship?.ObjectAngles(written);
    }

    public void CameraFrame(int held, int heading)
    {
        var camera = Camera ?? throw new InvalidOperationException("The camera tasks run before the set-up's 80091430 / 80091b54.");
        // Slot 8 first (800907f4; on the return from a battle its resume 800907c4).
        if (_partsResume) { _partsResume = false; ShipParts?.Resume(); }
        else if (ShipParts is { } spun)
        {
            spun.Frame();
            // 800909b4..800909ec: slot 8's update leaves its angles at 1f8000a0 (its resume 800907c4 does not).
            Ship?.PartsAngles(spun.AngleTwo, Package.Placements[2].RotationZ);
        }
        // 8009d52c: the Yggdrasil under control writes its heading there (8008e830, 8008ed2c, 80090614).
        if (Gear == null && Ship is { State: not 1 } mover) heading = mover.Heading;
        else if (Departure is { } departure) heading = departure.Heading;
        int looks = camera.Looks;
        int answer = camera.Frame(held, Followed(), heading);
        if (camera.Looks != looks) Ship?.LookAngles(Package.Program);
        // The object tasks (slots 15..) run after slots 8..11 and the draw task: their write is the last (the owner ran them
        // earlier in its frame).
        if (_objectAngles is { } written) Ship?.ObjectAngles(written);
        if (answer == 0xb)
            (Ship ?? throw new NotSupportedException("Camera slot 9 sends message 0xb (800917ac) with no Yggdrasil task.")).Send(0xb);
        // Slot 11 (800922ac) after the camera; it has no battle-return resume (80072784..80072840), so it runs its update.
        ScreenOffset?.Frame();
    }
}
