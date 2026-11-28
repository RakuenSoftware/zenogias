// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno;

/// <summary>RAM words outside the save record that more than one program reads and writes.</summary>
public sealed partial class XenoWorld
{
    /// <summary>
    /// 80059179, the executable's body byte (0 in the executable image, not saved). Its writers: the field's 800798bc
    /// (<see cref="Xeno.Field.FieldMenus.StoreVariant"/>: on L2 + R2 at 800788b8, when a menu is served at 80079e68, and on
    /// every main-loop exit at 80078abc, the battles' launch included); the world map's playable set-up (80072918 /
    /// 80072938) and its menu path (800758c0 saves it, sets 1 on terrain 4 at 80075954, restores it at 80075d28). Its
    /// readers: the field's L2 + R2 (80078920), the map's (800714cc), the main menu's Gear option (801e27f0) and the battle's
    /// Gear call (800827e0: nonzero keeps the field mount bytes as they are).
    /// </summary>
    public int GearBodyByte;

    /// <summary>A byte of the save record ([8005a39c] + <paramref name="offset"/>) that the battle's command table reads by a
    /// weapon's ammunition id (800802c0..800804e8): +0x2286 + id on foot (8006f8ba), +0x22b6 + id for a Gear's weapon
    /// (8006f8ea). +0x22b8..+0x2317 are the loaded-ammunition counters (<see cref="AmmunitionCounters"/>); +0x22b6 is the low
    /// byte of the record flags halfword (XenoSaveRecord.Flags22b6), of which the campaign holds no bit (0 in New Game's record). Any other byte is
    /// refused.</summary>
    public int AmmunitionByte(int offset)
    {
        int counter = offset - 0x22b8;   // XenoNewGame.AmmunitionCounters
        if ((uint)counter < (uint)AmmunitionCounters.Length) return AmmunitionCounters[counter] & 0xff;
        if (offset == 0x22b6) return 0;   // XenoSaveRecord.Flags22b6
        throw new System.NotSupportedException($"The command table would read save+0x{offset:x}, which is no loaded-ammunition counter.");
    }
}
