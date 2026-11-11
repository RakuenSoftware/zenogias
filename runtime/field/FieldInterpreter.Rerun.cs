using System;
namespace Xeno.Field;

public sealed partial class FieldInterpreter
{
    /// <summary>
    /// 800a2488, run when the main menu closes (8007a3ec): 800adb8c is set (<see cref="FieldPictures.ScriptRerun"/>: da sets
    /// up no strips, fe 96 starts nothing) while 800a22ac(3) runs actor 0's entry 3 again: actor 0's script record is saved
    /// (800a2300), its eight slots reset (800a2364), its PC set to entry 3 (800a3090) and the script run synchronously
    /// (800a1ec8(0xffff) with 800afd1c and 800adb1c clear, as at field start); then the record is put back (800a242c), so
    /// only what the script changed elsewhere stays. 800ace24 (<see cref="RidingFlags"/>) runs next, then 800adb8c is
    /// cleared (800a24b0).
    /// </summary>
    public void Rerun()
    {
        var pictures = Host.Pictures;
        int actor = Actor;
        Select(0);
        var saved = new FieldScriptEntity(); saved.CopyFrom(Entity);
        pictures.ScriptRerun = true;
        try
        {
            foreach (var slot in Entity.Slots) slot.Reset();
            Entity.Pc = (ushort)Script.Entry(0, 3);
            SlotEnded = false; Started = false;   // 800a23e4
            Run(Unlimited);
            RidingFlags();                                                   // 800ace24 (800a24a4)
        }
        finally
        {
            Started = true;                         // 800a2424
            pictures.ScriptRerun = false;
            Entities[0].CopyFrom(saved);
            Select(actor);
        }
    }

    /// <summary>
    /// 800ace24: each party slot's in-Gear byte (campaign +0x22b1 + slot) against the menu's snapshot (8006be2c, taken when
    /// the menu opened): the snapshot becomes 1 where it changed, 0 where not; then 800ad978(0): in a field with party Gear
    /// graphics (800b2268) a slot with an actor (8005a444) whose byte changed has its actor swapped to its Gear (800ad4d4)
    /// or back on foot (800acfd0).
    /// </summary>
    private void RidingFlags()
    {
        var seats = Host.Menus.SeatsAtOpen;
        for (int slot = 0; slot < 3; slot++) seats[slot] = seats[slot] != (Host.PartySlotInGear(slot) ? 1 : 0) ? 1 : 0;
        if (!Host.PartyGearGraphics) return;                                                    // 800ad978: 800b2268
        for (int slot = 0; slot < 3; slot++)
            if (Host.PartyActor(slot) != 0xff && seats[slot] == 1)
                throw new NotSupportedException($"800ad978: party slot {slot} (actor {Host.PartyActor(slot)}) {(Host.PartySlotInGear(slot) ? "boarded its Gear (800ad4d4)" : "left its Gear (800acfd0)")} in the menu; the field swap of its actor is not implemented.");
    }
}
