// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>A player with a queued answer reads the foreground text before pressing Circle. Give a newly stopped
/// page two neutral field frames: a9 can arm its choice before a confirm is held across the same native frame.</summary>
internal sealed class RouteDialogueReadPause
{
    private FieldDialogueWindow? _window;
    private TextCursor _message, _cursor;
    private int _stop;

    private FieldDialogueWindows? _closeOwner;
    private bool _hadOpenWindow;
    private int _drainUntil = -1;

    /// <summary>After the last window closes, let the script consume its close before a fresh Circle can
    /// finish it and start the same actor again in ActorFrame. Count actual field dialogue frames, not outer
    /// 60Hz polls; initial windowless button waits are unaffected.</summary>
    public bool ObserveClosed(FieldDialogueWindows owner, int nativeFrame)
    {
        if (!ReferenceEquals(_closeOwner, owner))
        {
            _closeOwner = owner;
            _hadOpenWindow = false;
            _drainUntil = -1;
        }
        bool open = false;
        foreach (var window in owner.Windows) if (window.Closing == 0) { open = true; break; }
        if (open) _hadOpenWindow = true;
        else if (_hadOpenWindow)
        {
            _hadOpenWindow = false;
            _drainUntil = nativeFrame + 2;
        }
        return !open && nativeFrame < _drainUntil;
    }

    /// <summary>A non-choice label does not take native movement control. Scheduled movement keeps
    /// its pad until arrival only when native A7 actually read player control this frame.
    /// Explicit interactions, script-owned stories and any live choice retain dialogue ownership.</summary>
    public static bool MovementOwnsInput(FieldDialogueWindows windows, bool scheduledMovement,
        bool nativeControl, bool interactionOwned, bool playerControlTicked) =>
        scheduledMovement && nativeControl && playerControlTicked && !interactionOwned && !windows.AnyChoosing();

    // 0: ordinary advancement; 1: still reading; 2: release and let the stopped page settle.
    public int Observe(FieldDialogueWindow? window)
    {
        if (window == null || window.Choice == 0)
        {
            _window = null;
            return 0;
        }
        int stop = window.Text.Stopped;
        if (window.Transition != 0 || stop == 0)
        {
            _window = null;
            return 1;
        }
        if (!ReferenceEquals(_window, window) || _message != window.Message || _cursor != window.Text.Cursor || _stop != stop)
        {
            _window = window; _message = window.Message; _cursor = window.Text.Cursor; _stop = stop;
            return 2;
        }
        return 0;
    }
}
