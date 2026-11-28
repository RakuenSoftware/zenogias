// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battle;

/// <summary>
/// The action's task count (kernel 800591ac / 80059464): while <see cref="CountTasks"/> is set, every task the kernel
/// allocates (8001cc18 at 8001cc94..8001ccd4) is marked (+14 bit 31, <see cref="BattleEffectTask.Counted"/>) and counted;
/// freeing a marked task (8001ce04..8001ce28, and the battle's own frees 800b3aac / 800bcd10 / 800bd104) counts it down.
/// The battle's action driver opens the window (800bed4c at 800bedc4: count 0, flag 1) and closes it (800bede8, and
/// 800b8854, 800ba4e0, 800be664: both 0); an event Gear action opens it too (800aa3d4..800aa3e0) and its 02/03 close it
/// (800ab1d8). 800bf6f8 (the Gear's 02/03 with +35, 2f, 3a) and the driver's state 0ah (800ba2d4) wait on it: pending =
/// 80059464 - (800d2d68 != 0), the hit display's task being the one counted task that may stay.
/// A counted object's mark survives closing/reopening the driver. Its later free decrements the current counter,
/// including wrapping below zero after a reset (8001ce04..8001ce28); window numbers are diagnostic metadata only.
/// </summary>
public sealed partial class BattleEffectVm
{
    /// <summary>800591ac: tasks allocated now are counted.</summary>
    public bool CountTasks;
    /// <summary>80059464: counted tasks allocated and not yet freed.</summary>
    public int CountedTasks;
    /// <summary>800bf720: only the total object may remain in the raw kernel count.</summary>
    public int PendingTasks => unchecked(CountedTasks - (Objects is { HoldsAllowedTask: true } ? 1 : 0));
    private int _countWindow;
    /// <summary>The open count window's number (0 while closed), for other kernel objects the window counts (the hit display's).</summary>
    public int CountWindow => CountTasks ? _countWindow : 0;

    /// <summary>800bedc4 / 800aa3d4: the window opens with a zero count.</summary>
    public void OpenTaskCount() { CountedTasks = 0; CountTasks = true; _countWindow++; }
    /// <summary>800bede8 / 800ab1d8: the window closes, the count is zero.</summary>
    public void CloseTaskCount() { CountedTasks = 0; CountTasks = false; _countWindow++; }

    /// <summary>8001cc18: the task joins the task list (at the head of the kernel's update list: <see cref="BattleEffectTask.Serial"/>),
    /// marked and counted while the window is open.</summary>
    public void Add(BattleEffectTask task)
    {
        if (CountTasks) { task.Counted = true; task.CountWindow = _countWindow; CountedTasks = unchecked(CountedTasks + 1); }
        task.Serial = NextSerial();
        Tasks.Add(task);
    }

    /// <summary>8001ce04: a marked task's free counts its window down.</summary>
    private void Uncount(BattleEffectTask task)
    {
        if (!task.Counted) return;
        task.Counted = false;
        CountedTasks = unchecked(CountedTasks - 1);
    }
}
