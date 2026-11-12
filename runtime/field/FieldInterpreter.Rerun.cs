namespace Xeno.Field;

public sealed partial class FieldInterpreter
{
    /// <summary>
    /// 800a2488, run when the main menu closes (8007a3ec): 800adb8c is set (<see cref="FieldPictures.ScriptRerun"/>: da sets
    /// up no strips, fe 96 starts nothing) while 800a22ac(3) runs actor 0's entry 3 again: actor 0's script record is saved
    /// (800a2300), its eight slots reset (800a2364), its PC set to entry 3 (800a3090) and the script run synchronously
    /// (800a1ec8(0xffff) with 800afd1c and 800adb1c clear, as at field start); then the record is put back (800a242c), so
    /// only what the script changed elsewhere stays. 800ace24 (<see cref="RidingFlags"/>) runs after that restore, then 800adb8c is
    /// cleared (800a24b0).
    /// </summary>
    public void Rerun()
    {
        var pictures = Host.Pictures;
        int actor = Actor;
        Select(0);
        var saved = new FieldScriptEntity(); saved.CopyFrom(Entity);
        pictures.ScriptRerun = true;
        bool restored = false;
        try
        {
            foreach (var slot in Entity.Slots) slot.Reset();
            Entity.Pc = (ushort)Script.Entry(0, 3);
            SlotEnded = false; Started = false;   // 800a23e4
            Run(Unlimited);
            Started = true;                         // 800a2424
            Entities[0].CopyFrom(saved); restored = true;   // 800a242c: the record goes back before 800ace24 runs
            RidingFlags();                                                   // 800ace24 (800a24a4)
        }
        finally
        {
            Started = true;
            pictures.ScriptRerun = false;           // 800a24b0
            if (!restored) Entities[0].CopyFrom(saved);
            Select(actor);
        }
    }

    /// <summary>
    /// 800ace24: each party slot's in-Gear byte (campaign +0x22b1 + slot) against the menu's snapshot (8006be2c, taken when
    /// the menu opened): the snapshot becomes 1 where it changed, 0 where not; then 800ad978(0).
    /// </summary>
    internal void RidingFlags()
    {
        var seats = Host.Menus.SeatsAtOpen;
        for (int slot = 0; slot < 3; slot++) seats[slot] = seats[slot] != (Host.PartySlotInGear(slot) ? 1 : 0) ? 1 : 0;
        SwapRiders();
    }

    /// <summary>
    /// 800ad978(0): in a field with party Gear graphics (800b2268), each slot with an actor (8005a444 != 0xff) whose
    /// snapshot word (8006be2c + 2*slot) is 1: the running actor (800afd1c) becomes the slot's Gear actor (8006f990 + 4*slot,
    /// 800ad9f0), then a member now riding (+0x22b1 + slot != 0) boards it (800ad4d4, the same routine as fe 1f) and a member
    /// now on foot leaves it (800acfd0, as fe 20). The running actor stays the last Gear actor chosen.
    /// </summary>
    private void SwapRiders()
    {
        if (!Host.PartyGearGraphics) return;                                                    // 800b2268
        var seats = Host.Menus.SeatsAtOpen;
        for (int slot = 0; slot < 3; slot++)
        {
            if (Host.PartyActor(slot) == 0xff || (short)seats[slot] != 1) continue;
            Target(GearActors[slot], "800ad978 (Gear actor 8006f990)");
            Select(GearActors[slot]);                                                           // 800ad9f0: 800afd1c
            if (Host.PartySlotInGear(slot)) BoardGear(slot); else LeaveGear(slot);
        }
    }
}
