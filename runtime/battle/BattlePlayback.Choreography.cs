// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace Xeno.Battle;

/// <summary>
/// A battle event's choreography (event opcodes 35 / 2a / 36 / 40): a task of the battle effect interpreter running a sprite
/// bank from the event resource whose programs are camera/effect controllers.
/// </summary>
public sealed partial class BattlePlayback
{
    private readonly Dictionary<int, BattleEffectTask> _choreographies = new();
    private int _nextChoreography = 1;

    /// <summary>
    /// 801e7914: 80032e88 unpacks asset <paramref name="asset"/> of the event resource (<see cref="BattleEffectBanks.Choreography"/>);
    /// 801e9978 allocates a task with the battle sprite tick 800bac50 (8001d1d8), initialises its record (80023804, 800239a0),
    /// +40 = (+40 &amp; fffe1fff) | 8000, +48 = the bank, +3c &amp;= ~3 (no drawing of its own), attaches the bank (800222bc), its
    /// place from the caller's vector, +b0 = 0, heading +32 = 0, scale 2000h (80022000), +82 = 2000h, +9e = 0; then the
    /// camera's restore mode 0 (800bc3f8), mode 0 (800bc2f0) and the lock 800c37c8 = 1. Returns (resource, handle).
    /// </summary>
    /// <remarks>801e7914 hands 801e9978 the stack vector sp+10h, which it never writes: the place is whatever the
    /// previous call at that depth left. The controllers the programs spawn place themselves (bc), so the record's place is
    /// taken as the origin.</remarks>
    public (int Resource, int Handle) BindChoreography(int participant, int asset)
    {
        var bank = BattleEffectBanks.Choreography(_disc, asset);
        var task = new BattleEffectTask { Name = $"choreography {asset}", Primary = bank, Alternate = bank, Ticker = BattleEffectTicker.Sprite };
        task.Initialize();
        task.Travel = new byte[BattleEffectTask.TravelSize];   // 800239a0: the record +7c (task + f4h)
        task.Animations = animation => animation >= 0 ? (bank.Data, bank.AnimationHeader(animation)) : throw new BattleEffectException($"Battle event choreography {asset}: clip {animation} names the alternate set, which 801e9978 does not give (+4c).");
        task.AliasTable = bank.AnimationTable + (bank.AnimationCount + 1) * 2;
        task.Set32(0x40, (int)((task.U32(0x40) & 0xfffe1fffu) | 0x8000u));
        task.Set32(0x3c, (int)(task.U32(0x3c) & ~3u));
        task.Set8(0xb0, 0); task.Set16(0x32, 0);
        Vm.SetScale(task, 0x2000);
        task.Set16(0x82, 0x2000); task.Wait = 0;
        Vm.Add(task);
        Camera.RestoreMode = 0; Camera.SetMode(0); Camera.Locked = true;
        int handle = _nextChoreography++;
        _choreographies[handle] = task;
        return (asset, handle);
    }

    /// <summary>801e9958(handle, clip): 800245d8 on the choreography task: its animation <paramref name="clip"/> starts.</summary>
    public void PlayChoreography(int handle, int clip) => Vm.StartAnimation(Choreography(handle, "801e9958"), clip);

    /// <summary>801e9ad4(handle): the task's children are released (8001ce74, their end callbacks run), the task leaves the
    /// list (8001cb48, 8001cd94) and the bank is freed (800320e8); then restore mode 1 (800bc3f8), camera mode 1 (800bc2f0)
    /// and the camera lock 800c37c8 = 0.</summary>
    public void RemoveChoreography(int handle)
    {
        var task = Choreography(handle, "801e9ad4");
        Vm.ReleaseChildren(task); Vm.Release(task); _choreographies.Remove(handle);
        Camera.RestoreMode = 1; Camera.SetMode(1); Camera.Locked = false;
    }

    private BattleEffectTask Choreography(int handle, string routine) =>
        _choreographies.TryGetValue(handle, out var task) ? task : throw new BattleEffectException($"Battle event choreography routine {routine}: handle {handle} names no bound choreography.");
}
