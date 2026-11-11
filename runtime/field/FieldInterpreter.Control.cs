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
        Register(0x13f, static vm =>                                                        // fe 3f, 8008b0e8: low bytes of three 800acdec operands
        {
            var lighting = vm.Host.Lighting;
            lighting.AmbientRed = (byte)vm.ImmediateOrVariable(2); lighting.AmbientGreen = (byte)vm.ImmediateOrVariable(4); lighting.AmbientBlue = (byte)vm.ImmediateOrVariable(6);
            vm.Host.LightingChanged(fog: false);
            vm.Advance(8);
        });
        Register(0xe5, static vm =>                                                         // 80091944
        {
            var lighting = vm.Host.Lighting;
            lighting.CueRed = (byte)vm.ImmediateOrVariable(1); lighting.CueGreen = (byte)vm.ImmediateOrVariable(3); lighting.CueBlue = (byte)vm.ImmediateOrVariable(5);
            lighting.FogRed = (byte)vm.ImmediateOrVariable(7); lighting.FogGreen = (byte)vm.ImmediateOrVariable(9); lighting.FogBlue = (byte)vm.ImmediateOrVariable(11);
            lighting.FogNear = (short)vm.ImmediateOrVariable(13); lighting.FogFar = (short)vm.ImmediateOrVariable(15);
            lighting.Fog = 1;
            vm.Host.LightingChanged(fog: true);   // 80073e38: every model draws depth-cued
            vm.Advance(17);
        });
        Register(0x125, static vm =>                                                        // fe 25, 8008d5c8
        {
            vm.Host.Camera.TrackHeight = vm.U8(2);
            vm.Host.CameraChanged(CameraChange.TrackHeight);
            vm.Advance(3);
        });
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
