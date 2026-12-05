// SPDX-License-Identifier: AGPL-3.0-only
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
    /// 800ace90, called by the field main loop at 80078930 (L2 and R2 held, <see cref="FieldMenus.GearButton"/>): the
    /// snapshot words 8006be2c..8006be30 are cleared; when slot 0 is on foot (+0x22b1 == 0) every slot on foot whose
    /// character has a Gear (8001acf0 of 80062590 + 4*slot: campaign +0x30c + 0xa4*character != 0xff) is marked, when
    /// slot 0 rides every slot riding (+0x22b1 + slot == 1) whose character has a Gear; then 800ad978(1), the reverse
    /// swap: the marked members on foot board and the marked riders leave.
    /// <para>An empty slot (80062590 word 0xff) makes 8001acf0 read past the eleven character records; its mark is never
    /// read (an empty slot has no actor, 8005a444 = 0xff, which 800ad978 skips, and the menu rewrites the words when it
    /// opens, 80079e4c), so it is left clear here.</para>
    /// </summary>
    public void GearToggle()
    {
        var seats = Host.Menus.SeatsAtOpen;
        for (int slot = 0; slot < 3; slot++) seats[slot] = 0;                                          // 800acebc..800acecc
        bool riding = Host.PartySlotInGear(0);                                                          // 800aced0
        for (int slot = 0; slot < 3; slot++)
        {
            int character = Host.PartyCharacter(slot);
            if (character == 0xff || Host.PartySlotInGear(slot) != riding) continue;
            if (Host.CharacterGear(character) != 0xff) seats[slot] = 1;                                // 8001acf0
        }
        SwapRiders(1);                                                                                  // 800acfa4
    }

    /// <summary>
    /// 800ad978(mode): in a field with party Gear graphics (800b2268), each slot with an actor (8005a444 != 0xff) whose
    /// snapshot word (8006be2c + 2*slot) is 1: the running actor (800afd1c) becomes the slot's Gear actor (8006f990 + 4*slot,
    /// 800ad9f0); with mode 0 a member riding (+0x22b1 + slot != 0) boards it (800ad4d4, the same routine as fe 1f) and a
    /// member on foot leaves it (800acfd0, as fe 20); mode 1 does the reverse (800ad9fc..800ada14). The running actor
    /// stays the last Gear actor chosen.
    /// </summary>
    private void SwapRiders(int mode = 0)
    {
        if (!Host.PartyGearGraphics) return;                                                    // 800b2268
        var seats = Host.Menus.SeatsAtOpen;
        for (int slot = 0; slot < 3; slot++)
        {
            if (Host.PartyActor(slot) == 0xff || (short)seats[slot] != 1) continue;
            Target(GearActors[slot], "800ad978 (Gear actor 8006f990)");
            Select(GearActors[slot]);                                                           // 800ad9f0: 800afd1c
            if (Host.PartySlotInGear(slot) == (mode == 0)) BoardGear(slot); else LeaveGear(slot);
        }
    }
}
