using Xeno.Field;

namespace Xeno.Tests;

/// <summary>A player with a queued answer reads the foreground text before pressing Circle. Give a newly stopped
/// page two neutral field frames: a9 can arm its choice before a confirm is held across the same native frame.</summary>
internal sealed class RouteDialogueReadPause
{
    private FieldDialogueWindow? _window;
    private TextCursor _message, _cursor;
    private int _stop;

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
