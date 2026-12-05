// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// Follow-camera opcodes beside a0 (heading sectors, pitch moves, the eye clamp switch, orbit points), each writing the
/// <see cref="FieldCamera"/> registers its retail handler writes:
/// b5 (8009b8e4), c7 (8009b824), a4 (8009a490), a2 (8009a58c), b7 / b8 (8009addc / 8009ae0c), ec (80091318),
/// ee (80091720).
/// </summary>
public sealed partial class FieldInterpreter
{
    /// <summary>Overlay table 800aea64: 8 x 8 s16, the signed sector count from the current sector (row) to a goal sector
    /// (column) that 8009b708 turns through.</summary>
    private const int SectorTurns = unchecked((int)0x800aea64);

    private void RegisterCameraOrbit()
    {
        // b5 sector frames (8009b8e4; operands +1 and +3 through 800acdec): in the startup run (800adb1c clear) the heading
        // 800af9e6 and its goal 800afa0c become ((sector + 4) &amp; 7) &lt;&lt; 9 at once; later the camera turns there over the
        // frames (8009b708) once no turn is running (800af9f6 == 0; else it waits, PC kept). Either way the frame ends; 5 bytes.
        Register(0xb5, static vm =>
        {
            var camera = vm.Host.Camera;
            int sector = vm.ImmediateOrVariable(1), frames = vm.ImmediateOrVariable(3);
            vm.Yielded = true;
            if (!vm.Started) { camera.Heading = (short)(((sector + 4) & 7) << 9); camera.HeadingGoal = ((sector + 4) & 7) << 9; vm.Advance(5); return; }
            if ((short)camera.RotationFrames != 0) return;
            vm.TurnToSector(sector, frames);
            vm.Advance(5);
        });
        // c7 frames (8009b824): once no turn is running (800af9f6 == 0; else it waits), one sector further (8009b7a8(0, n):
        // step 0x2000000 / n, goal 800afa0c + 0x200, 0 frames become 1 with 800b21d8 + 2). The frame ends; 3 bytes.
        Register(0xc7, static vm =>
        {
            var camera = vm.Host.Camera;
            vm.Yielded = true;
            if ((short)camera.RotationFrames != 0) return;
            int frames = vm.ImmediateOrVariable(1);
            if (frames == 0) { camera.Release += 2; frames = 1; }
            camera.RotationStep = Divide(0x2000000, frames); camera.HeadingGoal += 0x200; camera.RotationFrames = (short)frames;
            vm.Advance(3);
        });
        // a4 pitch flags (8009a490): 8009a420(pitch, flags &amp; 0x7f): the pitch 800af9fc moves to the goal (s16 at +1 when
        // flags &amp; 0x80, else that variable) over the frames: 800afa00 = frames, 800afa04 = pitch &lt;&lt; 16, 800afa08 =
        // -((pitch - goal) &lt;&lt; 16) / frames, follow flag 8; 0 frames become 1 with 800b21d8 = 2. 4 bytes.
        Register(0xa4, static vm =>
        {
            var camera = vm.Host.Camera;
            int goal = vm.Operand(1, vm.U8(3), 0x80), frames = vm.U8(3) & 0x7f;
            if (frames == 0) { camera.Release = 2; frames = 1; }
            int pitch = (short)camera.Pitch;
            camera.PitchTicks = frames; camera.PitchFixed = pitch << 16;
            camera.PitchStep = Divide(unchecked(-((pitch - goal) << 16)), frames);
            camera.FollowFlags |= 8;
            vm.Advance(4);
        });
        // a2 bits (8009a58c): waits (PC kept, the frame ends) while the follow flags 800af9d8 have any of the operand byte's
        // bits (1 zoom, 8 pitch, 0x10 distance moves); else 2 bytes.
        Register(0xa2, static vm =>
        {
            if ((vm.Host.Camera.FollowFlags & vm.U8(1)) != 0) { vm.Yielded = true; return; }
            vm.Advance(2);
        });
        // b7 / b8 (8009addc / 8009ae0c): follow flag 0x4000 set / cleared (the eye height clamp 8007b1c4 is skipped while it
        // is set); 1 byte.
        Register(0xb7, static vm => { vm.Host.Camera.FollowFlags |= 0x4000; vm.Advance(1); });
        Register(0xb8, static vm => { vm.Host.Camera.FollowFlags &= 0xbfff; vm.Advance(1); });
        // b6 distance frames (8009b6ac; operands +1 and +3 through 800acdec): 8009ae3c(distance, frames): with frames the
        // distance 800af9f8 moves to the goal: 800afa10 = frames, 800afa14 = distance &lt;&lt; 16, 800afa18 =
        // -((distance - goal) &lt;&lt; 16) / frames, follow flag 0x10; with none it becomes the goal at once (800afa10 = 0,
        // 800b21d8 + 2). Either way the follow flags keep their low 16 bits less 0x2000. 5 bytes.
        Register(0xb6, static vm =>
        {
            var camera = vm.Host.Camera;
            int goal = vm.ImmediateOrVariable(1), frames = vm.ImmediateOrVariable(3);
            if (frames != 0)
            {
                camera.DistanceStep = Divide(unchecked(-((camera.Distance - goal) << 16)), frames);
                camera.FollowFlags |= 0x10;
                camera.DistanceTicks = (short)frames;
                camera.DistanceFixed = camera.Distance << 16;
            }
            else { camera.Distance = goal; camera.DistanceTicks = 0; camera.Release += 2; }
            camera.FollowFlags &= 0xdfff;
            vm.Advance(5);
        });
        // fe 48 x z y flags (8008b518): the view's roll angles 800af9d0 (8009cf78, 0x80), 800af9d4 (8009cfbc, 0x40), 800af9d2
        // (8009d000, 0x20); 9 bytes.
        Register(0x148, static vm =>
        {
            var camera = vm.Host.Camera; int flags = vm.U8(8);
            camera.RollX = (short)vm.Operand(2, flags, 0x80);
            camera.RollZ = (short)vm.Operand(4, flags, 0x40);
            camera.RollY = (short)vm.Operand(6, flags, 0x20);
            vm.Advance(9);
        });
        // fe 22 var (8009b664): the variable at +1 (800acdb8, 800a3074) takes the camera distance 800af9f8; 4 bytes.
        Register(0x122, static vm => { vm.Set(vm.U16(2), vm.Host.Camera.Distance); vm.Advance(4); });
        // a5 var (8009a534): the variable at +1 (800acdb8, 800a3074) takes the camera's octant (8009a514); 3 bytes.
        Register(0xa5, static vm => { vm.Set(vm.U16(1), vm.CameraOctant()); vm.Advance(3); });
        // ee from to (80091720): camera track point "to" = point "from" (0 target start 800af8f0, 1 target end 800af900,
        // 2 eye start 800af910, 3 eye end 800af920); 800afc7c + 1; 3 bytes.
        Register(0xee, static vm =>
        {
            var camera = vm.Host.Camera;
            int from = vm.U8(1), to = vm.U8(2);
            if (from > 3 || to > 3) throw vm.Error($"ee: track point {(from > 3 ? from : to)} does not exist (retail copies uninitialised stack words)");
            vm.SetTrackPoint(to, vm.TrackPoint(from));
            vm.Budget++; vm.Advance(3);
        });
        // eb x z y heading pitch distance flags x z y (800910c0): ec's point from a point of its own: x +1 (flags +13 bit 0x80),
        // z +3 (0x40), y +5 (0x20), heading +7 (0x10), pitch +9 (8), distance +0xb (4), s16 literals or variables; the integer
        // x, z and y go to the variables at +0xe, +0x10 and +0x12. 800afc7c + 1; 20 bytes.
        Register(0xeb, static vm =>
        {
            var camera = vm.Host.Camera; int flags = vm.U8(13);
            var origin = new Fixed3(vm.Operand(1, flags, 0x80) << 16, vm.Operand(5, flags, 0x20) << 16, vm.Operand(3, flags, 0x40) << 16);
            int heading = vm.Operand(7, flags, 0x10), pitch = vm.Operand(9, flags, 0x08), distance = vm.Operand(11, flags, 0x04);
            var point = FieldCamera.Orbit(origin, pitch, distance, (short)camera.SnapshotScale, 0, (short)heading, 0);
            vm.Set(vm.U16(14), (short)(point.X >> 16)); vm.Set(vm.U16(16), (short)(point.Z >> 16)); vm.Set(vm.U16(18), (short)(point.Y >> 16));
            vm.Budget++; vm.Advance(20);
        });
        // ec origin heading pitch distance flags x z y (80091318): the point at the distance (times 800af93a) from track
        // point "origin" along the pitch, turned by the heading (FieldCamera.Orbit with 80091008); its integer x, z and y
        // go to the variables at +9, +0xb and +0xd (800a3074). Heading +2 (flags 0x80), pitch +4 (0x40), distance +6
        // (0x20): s16 literals or variables. 800afc7c + 1; 15 bytes.
        Register(0xec, static vm =>
        {
            var camera = vm.Host.Camera;
            int origin = vm.U8(1), flags = vm.U8(8);
            if (origin > 3) throw vm.Error($"ec: track point {origin} does not exist (retail reads uninitialised stack words)");
            int heading = vm.Operand(2, flags, 0x80), pitch = vm.Operand(4, flags, 0x40), distance = vm.Operand(6, flags, 0x20);
            var point = FieldCamera.Orbit(vm.TrackPoint(origin), pitch, distance, (short)camera.SnapshotScale, 0, (short)heading, 0);
            vm.Set(vm.U16(9), (short)(point.X >> 16)); vm.Set(vm.U16(11), (short)(point.Z >> 16)); vm.Set(vm.U16(13), (short)(point.Y >> 16));
            vm.Budget++; vm.Advance(15);
        });
    }

    /// <summary>The four camera track points ee / ec select: target start, target end, eye start, eye end.</summary>
    private Fixed3 TrackPoint(int index) => index switch
    {
        0 => Host.Camera.TargetStart, 1 => Host.Camera.TargetEnd, 2 => Host.Camera.EyeStart, _ => Host.Camera.EyeEnd,
    };

    private void SetTrackPoint(int index, Fixed3 value)
    {
        var camera = Host.Camera;
        switch (index) { case 0: camera.TargetStart = value; break; case 1: camera.TargetEnd = value; break; case 2: camera.EyeStart = value; break; default: camera.EyeEnd = value; break; }
    }

    /// <summary>8009b708(sector, frames): the turn from the camera's sector (8009a514) to ((sector + 4) &amp; 7) &lt;&lt; 9:
    /// step = (table 800aea64[current * 8 + sector] &lt;&lt; 25) / frames into 800af9ec, 800af9f6 = frames, goal 800afa0c;
    /// 0 frames become 1 with 800b21d8 + 2.</summary>
    private void TurnToSector(int sector, int frames)
    {
        var camera = Host.Camera;
        int current = CameraOctant();
        if (frames == 0) { camera.Release += 2; frames = 1; }
        int turns = (short)Host.OverlayHalf(SectorTurns + 2 * (current * 8 + sector));
        camera.RotationStep = Divide(unchecked(turns << 25), frames);
        camera.RotationFrames = (short)frames;
        camera.HeadingGoal = ((sector + 4) & 7) << 9;
    }

    /// <summary>8009a514: the camera's octant from the view heading 800af98c: (7 - ((heading - 0x100) &gt;&gt; 9)) &amp; 7.</summary>
    private int CameraOctant() => (7 - (((short)Host.Camera.ViewHeading - 0x100) >> 9)) & 7;
}
