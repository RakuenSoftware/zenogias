using System;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.Domain;

/// <summary>Original FE99/FE55 callers and native File ownership. Source phases are method inputs;
/// this does not play a timed bout, visit the waterway, or write a campaign save.</summary>
internal static class FieldMenuOwnershipContracts
{
    public static void Run(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        // The actual original callers raise equipment menus without enabling Save. A pending save route
        // used to treat each as the save point, then fail because File selected Copy instead of Save.
        EquipmentCase(disc, 130, 0, 0x00e2, -1);
        EquipmentCase(disc, 130, 13, 0x0e21, -1);
        EquipmentCase(disc, 147, 40, 0x0ff9, 0x10b4);

        var vm = Interpreter(disc, 147);
        Execute(vm, 41, 0x10b4, 0x199); // Save point's normal main: FE99(1) means mode0.
        Check(vm.Host.Menus.Mode == 0, "Source save-point main did not disable Save.");
        Execute(vm, 41, 0x10b8, 0x199); // Its actual Talk: FE99(0) means mode1.
        Execute(vm, 41, 0x10bb, 0x155);
        var menu = Open(vm);
        var file = new FileScreenState(); Check(file.Open(menu), "File did not open.");
        Check(file.Option == FileOption.Save && RouteFieldInteraction.ShouldSaveMenu(true, menu.RequestMode),
            "The actual native save-point menu was rejected.");
        Check(!RouteFieldInteraction.ShouldSaveMenu(false, menu.RequestMode), "An unsolicited save was requested.");
        Check(!RouteFieldInteraction.ShouldSaveMenu(true, 0x100) && RouteFieldInteraction.ShouldSaveMenu(true, 3),
            "The native copied low-byte/nonzero rule was narrowed or widened.");
        Check(file.Press(5) == FileScreenResult.Closed, "Native File Cancel did not close the positive probe.");
        menu.Press(MainMenuInput.Cancel); FieldMenuDispatch.End(vm);
        Check(vm.Host.Menus.Pending == 0 && vm.Host.Menus.Request == FieldMenus.None, "Menu service did not finish.");
        Console.WriteLine("FIELD_MENU_OWNERSHIP_PASS original_equipment_callers=3 original_save_caller=1 route_intent_cannot_enable_save=1 no_card_write=1 source_phase_method_only=1");
    }

    private static void EquipmentCase(XenoDisc disc, int field, int actor, int pc, int resetPc)
    {
        var vm = Interpreter(disc, field);
        if (resetPc >= 0) Execute(vm, 41, resetPc, 0x199);
        Execute(vm, actor, pc, 0x155);
        var menu = Open(vm);
        var file = new FileScreenState(); Check(file.Open(menu), "Equipment File entry did not open.");
        Check(menu.RequestMode == 0 && file.Option == FileOption.Copy && file.Count == 2,
            "The original equipment caller unexpectedly offered Save.");
        const bool routeRequestsSave = true; // The pending route goal does not change native menu capability.
        Check(routeRequestsSave && file.Option != FileOption.Save,
            "Old route-intent-only failure was not reproduced.");
        Check(!RouteFieldInteraction.ShouldSaveMenu(routeRequestsSave, menu.RequestMode),
            "The route still takes ownership of an unrelated non-save menu.");
        Check(file.Press(5) == FileScreenResult.Closed, "Native File Cancel did not close the old-policy probe.");
        Check(menu.Press(MainMenuInput.Cancel) == MainMenuResult.Closed && !menu.IsOpen,
            "Normal Cancel did not close the equipment menu.");
        FieldMenuDispatch.End(vm);
        Check(vm.Host.Menus.Pending == 0 && vm.Host.Menus.Request == FieldMenus.None,
            "Equipment menu did not release native FE87.");
        Check(FieldOpcodes.At(vm.Code, vm.Entity.Pc).Code == 0x187, "Caller did not retain original FE87.");
        int waitPc = vm.Entity.Pc; vm.Step();
        Check(vm.Entity.Pc == waitPc + 2, "Original FE87 did not resume after normal menu cancellation.");
        Console.WriteLine($"FIELD_MENU_EQUIPMENT_CASE field={field} actor={actor} source_pc={pc:x4} request_mode={menu.RequestMode} file=Copy route_save=false cancelled=1");
    }

    private static FieldInterpreter Interpreter(XenoDisc disc, int field)
    {
        var script = new FieldScript(FieldArchive.Load(disc, field).Script);
        var host = new UnboundFieldHost();
        return new FieldInterpreter(script, new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
    }

    private static void Execute(FieldInterpreter vm, int actor, int pc, int opcode)
    {
        vm.Select(actor); vm.Entity.CurrentSlot = 0;
        vm.Entity.Current.Script = 2; vm.Entity.Current.Priority = 3;
        vm.Entity.Pc = (ushort)pc; // Explicit original handler method boundary, not campaign execution.
        Check(FieldOpcodes.At(vm.Code, pc).Code == opcode, "Original source opcode changed.");
        vm.Step();
    }

    private static MainMenuState Open(FieldInterpreter vm)
    {
        Check(vm.Host.Menus.Request == FieldMenus.ScriptedMainMenu && vm.Host.Menus.Pending == 1,
            "Original FE55 did not raise its native request.");
        Check(FieldMenuDispatch.Begin(vm), "Native menu service refused the original request.");
        var world = new XenoWorld();
        world.Roster.AddInactive(new CharacterState(0) { Available = true });
        world.Roster.SetActive([0]);
        var menu = new MainMenuState();
        Check(menu.Open(world, vm.Host.Menus.Parameter & 0xff), "The native copied parameter did not open the menu.");
        return menu;
    }

    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
