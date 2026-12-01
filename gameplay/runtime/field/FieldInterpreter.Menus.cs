// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The menu opcodes (field overlay 80093740..80093a64, fe 87 800936e4, fe 99 8008848c, fe b7 80087e5c). Each request
/// opcode writes the menu words (<see cref="FieldMenus"/>), ends the actor's frame (800b00c0 = 1) and advances; the field
/// main loop serves the request after the frame. In the fe table the retail handler sees the PC on the second byte, so
/// its operand offsets and advances are one less than here.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterMenus()
    {
        Register(0x155, static vm =>                                                 // fe 55, 80093740: the main menu (request 0)
        {
            var menus = vm.Host.Menus;
            menus.Parameter = menus.Mode & 0xff;                                     // 80059171 = (byte)800b236c
            vm.RaiseMenu(FieldMenus.ScriptedMainMenu, 2);
        });
        Register(0x1da, static vm =>                                                 // fe da, 80093790: the save prompt (request 6)
        {
            vm.Host.Menus.Parameter = 1;
            vm.RaiseMenu(FieldMenus.SavePrompt, 2);
        });
        Register(0x157, static vm => vm.RaiseMenu(FieldMenus.Load, 2));            // fe 57, 800937e0: the load screen (request 2)
        Register(0x158, static vm =>                                                 // fe 58, 80093824: name entry for slot operand 2
        {
            vm.Host.Menus.Parameter = vm.ImmediateOrVariable(2) & 0xff;
            vm.RaiseMenu(FieldMenus.NameEntry, 4);
        });
        Register(0x159, static vm =>                                                 // fe 59, 800939a0: merchant operand 2
        {
            vm.Host.Menus.Parameter = vm.ImmediateOrVariable(2) & 0xff;
            vm.RaiseMenu(FieldMenus.Shop, 4);
        });
        Register(0x15a, static vm =>                                                 // fe 5a, 80093a04: Gear merchant operand 2
        {
            vm.Host.Menus.Parameter = vm.ImmediateOrVariable(2) & 0xff;
            vm.RaiseMenu(FieldMenus.GearShop, 4);
        });
        Register(0x156, static vm =>                                                 // fe 56, 80093930: party organisation, re-enter at entry operand 2
        {
            int entry = vm.ImmediateOrVariable(2);
            // [8005a39c]+0x1932 (variable 2) and +0x2320 (the resume entry); 800c3a6a is written too, and nothing in the
            // field overlay or the executable reads it.
            vm.Set(2, entry); vm.RecordEntryCopy = entry & 0xffff; vm.Host.Menus.ResumeEntry = entry & 0xffff;
            vm.RaiseMenu(FieldMenus.PartyOrganization, 4);
        });
        Register(0x1cf, static vm =>                                                 // fe cf, 80093888: party organisation, then field operand 2 entry 4
        {
            var control = vm.Host.Control;
            control.PlayerHold = -1;                                                 // 800b2176
            int entry = vm.ImmediateOrVariable(4), field = vm.ImmediateOrVariable(2);
            vm.FieldChangeBookkeeping();                                             // 80092f44
            vm.Set(2, entry);                                                        // 800a3074(2, entry)
            control.Field = field;                                                   // 8004f34c (800931f8 does nothing)
            vm.RaiseMenu(FieldMenus.PartyOrganization, 6);
        });
        Register(0x187, static vm =>                                                 // fe 87, 800936e4: wait for the menus to end
        {
            if (vm.Host.Menus.Pending == 0) vm.Advance(2);                            // else the PC stays (pc - 1 on the second byte)
            vm.Yielded = true;
        });
        Register(0x186, static vm => { vm.Host.Menus.ReturnFade = vm.U8(2); vm.Advance(3); });          // fe 86, 80089f94: 800afe84 = byte
        Register(0x1e0, static vm => { vm.Host.Control.PauseDisabled = vm.U8(2); vm.Advance(3); });     // fe e0, 80086de0: 800b2358 = byte
        Register(0x1cd, static vm =>                                                 // fe cd, 800a0dfc: variable operand 2 = directory word 60 (80028530: [8004fdf4]+0x78, the disc number)
        {
            vm.Set(vm.U16(2), vm.Host.DirectoryWord(60));
            vm.Advance(4);
        });
        Register(0x183, static vm =>                                                 // fe 83, 80092fb4: leave the field mode for game mode operand 2
        {
            var control = vm.Host.Control;
            if (control.ModuleExit != 0)
            {
                control.PlayerHold = -1;                                             // 800b2176
                control.ModuleExit = 0;                                              // 800adbd8
                control.NextMode = vm.ImmediateOrVariable(2);                        // 800b0064 (800acdec, sign-extended halfword)
            }
            vm.Advance(4);
        });
        Register(0x199, static vm => { vm.Host.Menus.Mode = vm.U8(2) ^ 1; vm.Advance(3); });             // fe 99, 8008848c
        Register(0x1b7, static vm => { vm.Host.Menus.Override = vm.ImmediateOrVariable(2) & 0xffff; vm.Advance(4); }); // fe b7, 80087e5c
    }

    private void RaiseMenu(int request, int length)
    {
        Host.Menus.Raise(request);
        Yielded = true;
        Advance(length);
    }
}
