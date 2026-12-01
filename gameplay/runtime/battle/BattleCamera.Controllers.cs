// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battle;

/// <summary>
/// The camera's effect controllers: effect tasks of drawing types 10 (eye) and 11 (target) that the battle effect
/// interpreter spawns (kernel 80024730 types 0a..0d call 800bc158). While any runs the camera is in mode 2 and its goals
/// are the controllers' positions (8006f99c / 8006f9ac), which each controller publishes every frame (800bc018). Registers:
/// the running eye / target controller 800c3680 / 800c3684, the count of controllers 800c3cc4, the goals saved when a
/// controller took over 800c3ccc / 800c3cd4.
/// </summary>
public sealed partial class BattleCamera
{
    /// <summary>800c3680 / 800c3684: the controller effect that drives the eye / the target, null = none.</summary>
    public BattleEffectTask? EyeTask, TargetTask;
    /// <summary>800c3cc4: controllers started and not yet ended (a byte).</summary>
    public int ControllerCount;
    private BattlePoint _savedEyeGoal, _savedTargetGoal;
    /// <summary>The effect interpreter's release of an ended controller task (800bbee0: 8001ce74, 8001cd94, 8001cb48,
    /// 800320e8); set by the interpreter that owns the tasks.</summary>
    public Action<BattleEffectTask>? ReleaseController;

    /// <summary>The drawing type (+40 bits 13..16) of a controller: 10 the eye, 11 the target.</summary>
    public const int EyeType = 0xa, TargetType = 0xb;
    private static bool IsEye(BattleEffectTask task) => ((task.U32(0x40) >> 13) & 0xf) == EyeType;

    /// <summary>800bc158: a controller task starts. Without a running controller of its kind it takes over and the goal
    /// (eye 800d30a0 / target 800d30a8) is saved; with one, a new task whose frame counter (+34) is 1 replaces it (its end
    /// callback runs) unless the running one also has 1, else the new task stops at once (wait 0, cursor 0). Then the count
    /// grows, the heading +32 is 800h when mirrored (+ac bit 2) else 0, and the camera enters mode 2.</summary>
    public void AttachController(BattleEffectTask task)
    {
        bool eye = IsEye(task);
        var running = eye ? EyeTask : TargetTask;
        if (running == null)
        {
            if (eye) { EyeTask = task; _savedEyeGoal = EyeGoal; } else { TargetTask = task; _savedTargetGoal = TargetGoal; }
        }
        else if (running.U16(0x34) != 1 && task.U16(0x34) == 1)
        {
            EndController(running);
            if (eye) EyeTask = task; else TargetTask = task;
        }
        else { task.Wait = 0; task.Cursor = -1; }
        ControllerCount = (ControllerCount + 1) & 0xff;
        task.Set16(0x32, (task.SpeedWord & 4) != 0 ? 0x800 : 0);
        SetMode(2);
    }

    /// <summary>800bc018 after the task's countdown and motion: the controller's position becomes the eye or target
    /// controller position.</summary>
    public void PublishController(BattleEffectTask task)
    {
        var position = (task.S32(0), task.S32(4), task.S32(8));
        if (IsEye(task)) EyeController = position; else TargetController = position;
    }

    /// <summary>800bbee0, a controller's end: the registered controller of its kind gives up its place (the register is cleared
    /// in the branch's delay slot, 800bbf30 / 800bbf74, so also while the camera is locked) and, unless the camera is locked
    /// (800c37c8), the goal saved when it took over returns; the task is released; when the last controller ended the camera
    /// returns to the restore mode 800c367c.</summary>
    public void EndController(BattleEffectTask task)
    {
        if (IsEye(task)) { if (ReferenceEquals(EyeTask, task)) { EyeTask = null; if (!Locked) EyeGoal = _savedEyeGoal; } }
        else if (ReferenceEquals(TargetTask, task)) { TargetTask = null; if (!Locked) TargetGoal = _savedTargetGoal; }
        ReleaseController?.Invoke(task);
        ControllerCount = (ControllerCount - 1) & 0xff;
        if (ControllerCount == 0) SetMode(RestoreMode);
    }

    /// <summary>800bc398..800bc3e0: the running eye and target controllers end and their registers clear.</summary>
    private void RetireControllers()
    {
        if (EyeTask is { } eye) { EndController(eye); EyeTask = null; }
        if (TargetTask is { } target) { EndController(target); TargetTask = null; }
    }
}
