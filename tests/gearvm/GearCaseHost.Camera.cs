// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Battle;

namespace Xeno.Tests.GearVm;

/// <summary>The battle camera of a retail case (retail_setups_camera.py): the registers 800c3b84.., the track table
/// 800c3bac (pointers into the case's pool), the drawn eye / target 800d3354 / 800d335c, the lock 800c37c8, 800c3df8 and
/// the mode registers 800c3cbc / 800c3cc0 become one <see cref="BattleCamera"/>; afterwards each is compared with what
/// retail wrote.</summary>
internal sealed partial class GearCaseHost
{
    private BattleCamera? _camera;
    public BattleCamera Camera => _camera ?? throw new GearProgramException("case: no camera seeded");

    private static BattlePoint Point(Func<uint, int, int> read, uint at) => new((short)read(at, 2), (short)read(at + 2, 2), (short)read(at + 4, 2));

    partial void PrepareCamera(GearController controller, Xeno.Battle.GearVm vm)
    {
        if (Block("memory", 0x800c3bac, 36, out _) == null) return;
        var camera = new BattleCamera
        {
            Locked = Read(0x800c37c8, 1) != 0, Smoothing = Read(0x800c3cbc, 4), Mode = Read(0x800c3cc0, 4),
            TrackWait = Read(0x800c3b84, 1), TrackState = Read(0x800c3b88, 1), TrackCut = Read(0x800c3b8c, 1), TracksRunning = Read(0x800c3df8, 1) != 0,
            Eye = Point(Read, 0x800d3354), Target = Point(Read, 0x800d335c),
            GroundHint = -1, GroundHeight = 0x7d00, GroundBuffer = -1,
        };
        for (int track = 0; track < 7; track++) camera.TrackValues[track] = (short)Read(BattleCamera.ValueAddress(track), 2);
        for (int slot = 0; slot < BattleCamera.CameraTracks; slot++)
        {
            uint pointer = (uint)Read((uint)(0x800c3bac + slot * 4), 4);
            camera.Tracks[slot] = pointer == 0 ? null : vm.TrackPool.Tracks[(pointer - _poolBase) / GearTrack.RecordSize];
        }
        _camera = camera;
    }

    partial void CompareCamera(GearController controller, Xeno.Battle.GearVm vm, List<string> differences)
    {
        if (_camera is not { } c) return;
        void Check(string what, int mine, int retail) { if (mine != retail) differences.Add($"{what} {mine:x}!={retail:x}"); }
        Check("800c37c8", c.Locked ? 1 : 0, Read(0x800c37c8, 1));
        Check("smoothing 800c3cbc", c.Smoothing, Written(0x800c3cbc, 4)); Check("mode 800c3cc0", c.Mode, Written(0x800c3cc0, 4));
        Check("wait 800c3b84", c.TrackWait & 0xff, Written(0x800c3b84, 1)); Check("state 800c3b88", c.TrackState & 0xff, Written(0x800c3b88, 1));
        Check("cut 800c3b8c", c.TrackCut & 0xff, Written(0x800c3b8c, 1)); Check("800c3df8", c.TracksRunning ? 1 : 0, Written(0x800c3df8, 1));
        for (int track = 0; track < 7; track++) Check($"value {BattleCamera.ValueAddress(track):x8}", c.TrackValues[track] & 0xffff, Written(BattleCamera.ValueAddress(track), 2));
        for (int axis = 0; axis < 3; axis++)
        {
            Check($"eye {axis}", (axis == 0 ? c.Eye.X : axis == 1 ? c.Eye.Y : c.Eye.Z) & 0xffff, Written((uint)(0x800d3354 + axis * 2), 2));
            Check($"target {axis}", (axis == 0 ? c.Target.X : axis == 1 ? c.Target.Y : c.Target.Z) & 0xffff, Written((uint)(0x800d335c + axis * 2), 2));
        }
        for (int slot = 0; slot < BattleCamera.CameraTracks; slot++)
        {
            uint mine = c.Tracks[slot] is { } t ? _poolBase + (uint)(t.Index * GearTrack.RecordSize) : 0;
            Check($"table 800c3bac[{slot}]", (int)mine, Written((uint)(0x800c3bac + slot * 4), 4));
        }
    }
}
