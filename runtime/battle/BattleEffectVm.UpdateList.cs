// SPDX-License-Identifier: AGPL-3.0-only
using System.Collections.Generic;

namespace Xeno.Battle;

/// <summary>
/// Kernel objects other than the interpreter's tasks that live in the same update list (8001c964): the battle's hit numbers
/// and the total's drifting copies (800bd3ac / 800be330 allocate them through 8001d1d8 -> 8001cc18, as the tasks are).
/// Each object has a serial from <see cref="BattleEffectVm.NextSerial"/>, so tasks and these objects take their retail places
/// in one pass.
/// </summary>
public interface IKernelUpdateObjects
{
    /// <summary>The serials of the objects in the list now (the pass runs those; objects made during it wait for the next).</summary>
    void Collect(List<long> serials);
    /// <summary>The object's update routine (its +8), if it is still in the list.</summary>
    void Update(long serial);
    /// <summary>After the pass: objects that ended leave.</summary>
    void EndPass();
    /// <summary>800d2d68 != 0: the list holds the one counted object 800bf720 lets remain (the hit display's total).</summary>
    bool HoldsAllowedTask => false;
}

public sealed partial class BattleEffectVm
{
    private long _serial;
    private readonly List<long> _otherSerials = new();

    /// <summary>The next place in the kernel's update list: 8001cc18 links every new object at the list's head (8001cc4c..
    /// 8001cca4: object +18 = the old head [gp+41c], [gp+41c] = object), and 8001c964 walks from the head (8001c99c..8001c9e0:
    /// next = +18 read before the object's +8 runs), so the newest object runs first.</summary>
    public long NextSerial() => ++_serial;

    /// <summary>The other objects of the update list (the battle's hit display); null = none.</summary>
    public IKernelUpdateObjects? Objects;

    /// <summary>One pass of the update list as 8001c964 runs it: the tasks and <see cref="Objects"/> present when it starts,
    /// newest first. A null task stands for one of <see cref="Objects"/>.</summary>
    private List<(BattleEffectTask? Task, long Serial)> PassOrder()
    {
        var pass = new List<(BattleEffectTask? Task, long Serial)>(Tasks.Count + 8);
        foreach (var task in Tasks) pass.Add((task, task.Serial));
        if (Objects != null)
        {
            _otherSerials.Clear(); Objects.Collect(_otherSerials);
            foreach (long serial in _otherSerials) pass.Add((null, serial));
        }
        pass.Sort(static (a, b) => b.Serial.CompareTo(a.Serial));
        return pass;
    }
}
