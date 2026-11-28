// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Field;

/// <summary>
/// The field main loop's menu service (800789b8 -> 800799d4) around the menu module, which the runtime runs as its typed
/// screen: <see cref="Begin"/> is the part before the module (80079a14 the dropped button, 8007ffe8 the dialogue windows,
/// 80079e4c the in-Gear snapshot), <see cref="End"/> the part after it (80079ea8..8007a414): the load screen's result, then
/// either the party reload of party organisation or the rerun of actor 0's entry 3 (800a2488 with 800ace24), and the words
/// cleared.
/// </summary>
public static class FieldMenuDispatch
{
    /// <summary>800799d4 up to the module: false when the button's request is dropped because fe 50 disabled the menu
    /// (80079a14 -> 8007a418; the caller still clears 800adb64, 80078a38).</summary>
    public static bool Begin(FieldInterpreter vm)
    {
        var host = vm.Host; var menus = host.Menus;
        if (!menus.Serves(host.MenuDisabled)) { menus.Request = FieldMenus.None; return false; }
        // 8007ffe8: every dialogue window in use (+0x3f6 == 0) is freed (8007f6f8).
        for (int window = 0; window < FieldDialogueWindows.Count; window++) if (host.DialogueWindows[window].Closing == 0) host.DialogueWindows.Free(window);
        // 80079e30..80079e64: 800594d0 = 0, 8006be2c[slot] = campaign +0x22b1 + slot.
        host.ResultByte = 0;
        for (int slot = 0; slot < 3; slot++) menus.SeatsAtOpen[slot] = host.PartySlotInGear(slot) ? 1 : 0;
        return true;
    }

    /// <summary>
    /// 80079ea8..8007a414 after the module returned. Load screen (request 2): result 0 (New Game) sets variable 0x46 = 0,
    /// variable 4 = 4, 8004f34c = 4 and the resume words (+0x231a = 4, +0x2320 = variable 2 = 0); result 2 (a save was
    /// loaded) variable 0x46 = 2, variable 4 = the saved field (+0x231a &amp; 0x3fff) and, below 0x400, +0x2320 = variable 0x54
    /// (+0x1984). Party organisation (request 1) reloads the party and leaves the field for 8004f34c (800adbec = 0; fe 56's
    /// field is the current one, fe cf's its operand). Every other request reruns actor 0's entry 3 (<see cref="FieldInterpreter.Rerun"/>).
    /// Then 800adb64 = 0xff and 8004f350 = 0.
    /// </summary>
    public static void End(FieldInterpreter vm)
    {
        var host = vm.Host; var menus = host.Menus; int request = menus.Request & 0x7f;
        if (request == FieldMenus.Load && host.ResultByte == 0)                                     // 80079ec4
        {
            host.Control.RecordFrozen = true;                                                          // 800b02c8 = 1
            vm.Set(0x46, 0); vm.Set(4, 4); host.Control.Field = 4;
            menus.ResumeEntry = 0; vm.Set(2, 0); menus.ResumeField = 4;
        }
        if (host.ResultByte == 2)                                                                     // 80079f20
        {
            host.Control.RecordFrozen = true;                                                          // 800b02c8 = 1
            vm.Set(0x46, 2); vm.Set(4, menus.ResumeField & 0x3fff);
            // 80079f88: +0x2320 = the record's +0x1984 (variable 0x54 of the loaded save).
            if ((menus.ResumeField & 0x3fff) < 0x400) menus.ResumeEntry = (menus.RecordVariable?.Invoke(0x54) ?? host.RecordVariables.Read(0x54, false)) & 0xffff;
        }
        host.RestorePartySpriteBanks(request == FieldMenus.PartyOrganization); // menu modules overwrite the native buffers; this also retires raw alias writes
        if (request == FieldMenus.PartyOrganization)                                                    // 8007a308
        {
            // 8001b044 / 8001b3a8 reload the party's banks (drawings are decoded per field here); 800adbec = 0 leaves for
            // 8004f34c, 800adb05 = 1 holds the field's drawing until it goes.
            host.Control.Exit = 0; host.Control.DrawHeld = true;                                       // 800adbec = 0, 800adb05 = 1
            host.FieldChangeRequested();
        }
        else
        {
            // 8007a370: the three party slots' sprite files (8006fabc[slot] + 5) are read back into their buffers
            // (8005a414[slot], 80032eb4): RestorePartySpriteBanks above restores those original asset bytes.
            vm.Rerun();                                                                                 // 8007a3ec
        }
        menus.Served();                                                                                 // 8007a400..8007a414
    }
}
