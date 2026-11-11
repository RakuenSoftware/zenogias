namespace Xeno.Field;

/// <summary>
/// Scene and control opcodes: the menu / compass switches and the control lock (fe 4f..fe 54). Each writes the retail
/// words of <see cref="FieldControl"/> or the host's switches, as the handler in its comment does.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterControl()
    {
        Register(0x14f, static vm => { vm.Host.MenuDisabled = false; vm.Advance(2); });    // fe 4f, 80093bb0
        Register(0x150, static vm => { vm.Host.MenuDisabled = true; vm.Advance(2); });     // fe 50, 80093bd4
        Register(0x151, static vm => { vm.Host.CompassHidden = false; vm.Advance(2); });   // fe 51, 80093bfc
        Register(0x152, static vm => { vm.Host.CompassHidden = true; vm.Advance(2); });    // fe 52, 80093c20
        Register(0x153, static vm =>                                                        // fe 53, 80093ac8
        {
            vm.Host.Control.PlayerHold = 0; vm.Host.MenuDisabled = false; vm.Host.CompassHidden = false;
            vm.Host.Camera.FollowFlags &= 0x3fff;
            vm.Host.CameraChanged(CameraChange.Mode);
            vm.Advance(2);
        });
        Register(0x154, static vm => vm.LockControl());                                     // fe 54, 80093b10
    }

    /// <summary>fe 54 (80093b10): holds the player (800b2176 = -1), disables the menu and hides the compass, sets 0xc000
    /// in the camera follow flags; then waits (yielding, PC kept) until the field runs (800adbdc and 800adbe4 set).</summary>
    private void LockControl()
    {
        var control = Host.Control;
        control.PlayerHold = -1; Host.MenuDisabled = true; Host.CompassHidden = true;
        Host.Camera.FollowFlags |= 0xc000;
        Host.CameraChanged(CameraChange.Mode);
        if (control.Running != 0 && control.Ready != 0) Advance(2);
        else Yielded = true;
    }
}
