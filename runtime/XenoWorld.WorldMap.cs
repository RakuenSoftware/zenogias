// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;

namespace Xeno;

/// <summary>Campaign cells at [8005a39c] (0x8006d634) that field scripts and the world-map program (private FAT
/// file 37, loaded at 0x8006faf0) both read and write. Each field is one retail halfword, kept raw.</summary>
public sealed class WorldMapTravelState
{
    /// <summary>+0x1820..+0x182a: the saved place on foot or in Gears. +0x1820 x and +0x1822 z in map units, +0x1824 the
    /// leader's heading: the player task stores them on its init (8008a4e0..8008a514) and on its update (8008b240..8008b270);
    /// +0x1826..+0x182a are the Gear headings of the player Gear and party Gears (Noah worldmapPlayerGear/PartyGear). The
    /// arrival reads +0x1820..+0x1824 when <see cref="Resume"/> is set (800733d8..8007340c). No field instruction touches them.</summary>
    public readonly ushort[] Saved = new ushort[6];
    /// <summary>+0x1836: the next arrival resumes at the saved place of the travel mode (800723d4 -> 80073398, which
    /// clears it). The program sets it only in its debug default (80070e50, +0x2320 == 0) and clears it on its menu return
    /// (80075d20); otherwise it comes from the saved record.</summary>
    public ushort Resume;
    /// <summary>+0x182c, +0x182e, +0x1830: saved Yggdrasil position in map units. Field fe ba stores and fe b9 loads
    /// them; the map loads them at 8008dff4 and stores them at 8008e034 (the ship task's init 8008e458 and every update's
    /// 80090620: its place +0x28..+0x30 shifted down by 12, the height +0x2c being <see cref="WorldMapShip.Y"/>).</summary>
    public ushort YggdrasilX, YggdrasilY, YggdrasilZ;
    /// <summary>+0x1832: saved Yggdrasil heading (map readers 8007342c, 80073480, 8008e1cc).</summary>
    public ushort YggdrasilHeading;
    /// <summary>+0x1834, field fe bc/fe bb. The map reads it at 80073300 (travel mode), 80073448 (arrival) and
    /// 80075248 (encounter period).</summary>
    public ushort Flags;
    /// <summary>+0x1844, +0x1846: Thames position in map units, stored by the map at 800884ec/80088500 and loaded
    /// by field fe d5 and by the map at 80087dc8/80087ddc.</summary>
    public ushort ThamesX, ThamesZ;
    /// <summary>+0x1848: Thames route index (80088510 store, 80087db8 load); +0x184a: set once the map has
    /// placed the Thames (80087d6c..80087d80). No field instruction touches either.</summary>
    public ushort ThamesRoute, ThamesPlaced;
    /// <summary>+0x184c..+0x1852: the second drifting map object. The map stores the low word of its 20.12 x and
    /// x in map units, then the same pair for z (80088640..80088674), and rebuilds the position as
    /// (units &lt;&lt; 12) + low word (800885e4..8008861c). Field fe d6 loads X and Z; fe d7 stores them and clears LowZ.</summary>
    public ushort DriftLowX, DriftX, DriftLowZ, DriftZ;
    /// <summary>+0x1854: set by the map once it has placed the object (80088594..800885c8), cleared by fe d7.</summary>
    public ushort DriftPlaced;
    /// <summary>+0x1856: set to 1 by fe d7 (80087b3c). No reader was found in the world-map program.</summary>
    public ushort DriftScriptMark;

    /// <summary>+0x183c, +0x183e, +0x1840: the in-Gear bytes of party slots 0..2 as they were before the map's last L2+R2
    /// (80071594..800715b8 copy +0x22b1..+0x22b3 here; 80075d4c compares the two). No field instruction touches them.</summary>
    public readonly ushort[] GearCopy = new ushort[3];
    /// <summary>+0x22b1 + slot for a party slot with no roster record (empty, id 0xff, or the field guest's, id 11): a roster
    /// member's in-Gear byte is its record's <see cref="CharacterState.Mounted"/>. The map's L2+R2 seats such a slot too
    /// (800715dc reads character 0xff's record +0xa0 inside the map program, <see cref="WorldMapProgram.VacantSlotSeated"/>,
    /// and the guest's at +0xa18, byte +0xa0 of Gear record 0, <see cref="XenoWorld.CampaignByte"/>) and clears it on the way out (800715cc..800715d8).</summary>
    public readonly ushort[] VacantInGear = new ushort[3];

    /// <summary>+0x1842: the minimap is drawn while this word is 0 (80071b6c -> 800740b8). Select toggles it in the
    /// map loop (8007186c..8007188c); no field instruction touches it.</summary>
    public ushort Minimap;
    public bool MinimapHidden => Minimap != 0;
    /// <summary>8007186c: the select press edge (pad bit 0x100) flips the word's low bit.</summary>
    public void ToggleMinimap(int pressed) { if ((pressed & 0x100) != 0) Minimap ^= 1; }

    /// <summary>Low 13 bits of the travel word: Yggdrasil form 0..4 (80073314).</summary>
    public int YggdrasilType => Flags & 0x1fff;
    /// <summary>Bit 0x2000: the next arrival uses the saved Yggdrasil position and clears the bit (80073460).</summary>
    public bool ArrivesAtSavedPosition => (Flags & 0x2000) != 0;
    /// <summary>Bit 0x4000: the party is aboard the Yggdrasil (8007330c, 80075258).</summary>
    public bool Aboard => (Flags & 0x4000) != 0;
    /// <summary>80073300..80073344 (travel mode, 8009be10): not aboard -> 1 on foot or 2 when a party member is in
    /// a Gear; aboard -> Yggdrasil type 1 -> 4, type 2 -> 5, types 3 and 4 -> 7. Mover rows 4..7 of the passability
    /// table 8009bac8 belong to the ship.</summary>
    /// <summary>80073300 as the map's entry runs it (80070f5c) with 8009be10 still zero from the program's cleared bss:
    /// an aboard form outside 1..4 leaves the mode unset (0).</summary>
    public int EntryTravelMode(bool mounted) => Aboard && YggdrasilType is < 1 or > 4 ? 0 : TravelMode(mounted);
    public int TravelMode(bool mounted) => !Aboard ? (mounted ? 2 : 1) : YggdrasilType switch { 1 => 4, 2 => 5, 3 or 4 => 7, _ => throw new InvalidOperationException($"Travel flags {Flags:x4} name no Yggdrasil form.") };

    internal void WriteSave(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("yggdrasil"); writer.WriteNumberValue(YggdrasilX); writer.WriteNumberValue(YggdrasilY); writer.WriteNumberValue(YggdrasilZ); writer.WriteNumberValue(YggdrasilHeading); writer.WriteEndArray();
        writer.WriteNumber("flags",Flags);
        if (Minimap != 0) writer.WriteNumber("minimap",Minimap);
        if (Resume != 0) writer.WriteNumber("resume",Resume);
        if (Array.Exists(Saved, word => word != 0)) { writer.WriteStartArray("saved"); foreach (ushort word in Saved) writer.WriteNumberValue(word); writer.WriteEndArray(); }
        if (Array.Exists(GearCopy, word => word != 0)) { writer.WriteStartArray("gear_copy"); foreach (ushort word in GearCopy) writer.WriteNumberValue(word); writer.WriteEndArray(); }
        if (Array.Exists(VacantInGear, word => word != 0)) { writer.WriteStartArray("vacant_in_gear"); foreach (ushort word in VacantInGear) writer.WriteNumberValue(word); writer.WriteEndArray(); }
        writer.WriteStartArray("thames"); writer.WriteNumberValue(ThamesX); writer.WriteNumberValue(ThamesZ); writer.WriteNumberValue(ThamesRoute); writer.WriteNumberValue(ThamesPlaced); writer.WriteEndArray();
        writer.WriteStartArray("drift"); writer.WriteNumberValue(DriftLowX); writer.WriteNumberValue(DriftX); writer.WriteNumberValue(DriftLowZ); writer.WriteNumberValue(DriftZ); writer.WriteNumberValue(DriftPlaced); writer.WriteNumberValue(DriftScriptMark); writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void Words(JsonElement source,string name,Span<ushort> words)
    {
        var values=source.GetProperty(name);
        if (values.GetArrayLength()!=words.Length) throw new ArgumentException("A save has the wrong world-map "+name+" word count.");
        int index=0; foreach (var value in values.EnumerateArray()) words[index++]=value.GetUInt16();
    }

    internal void ReadSave(JsonElement source)
    {
        Span<ushort> words=stackalloc ushort[6];
        Words(source,"yggdrasil",words[..4]); (YggdrasilX,YggdrasilY,YggdrasilZ,YggdrasilHeading)=(words[0],words[1],words[2],words[3]);
        Flags=source.GetProperty("flags").GetUInt16();
        Minimap=source.TryGetProperty("minimap",out var minimap)?minimap.GetUInt16():(ushort)0;
        Resume=source.TryGetProperty("resume",out var resume)?resume.GetUInt16():(ushort)0;
        if (source.TryGetProperty("saved",out _)) Words(source,"saved",Saved); else Array.Clear(Saved);
        if (source.TryGetProperty("gear_copy",out _)) Words(source,"gear_copy",GearCopy); else Array.Clear(GearCopy);
        if (source.TryGetProperty("vacant_in_gear",out _)) Words(source,"vacant_in_gear",VacantInGear); else Array.Clear(VacantInGear);
        Words(source,"thames",words[..4]); (ThamesX,ThamesZ,ThamesRoute,ThamesPlaced)=(words[0],words[1],words[2],words[3]);
        Words(source,"drift",words); (DriftLowX,DriftX,DriftLowZ,DriftZ,DriftPlaced,DriftScriptMark)=(words[0],words[1],words[2],words[3],words[4],words[5]);
    }

    /// <summary>Saves written before these cells were named: five words at +0x182c..+0x1834.</summary>
    internal void ReadLegacyScriptRegisters(JsonElement registers)
    {
        if (registers.GetArrayLength()!=5) throw new ArgumentException("A save has the wrong script register count.");
        Span<ushort> words=stackalloc ushort[5]; int index=0; foreach (var value in registers.EnumerateArray()) words[index++]=value.GetUInt16();
        (YggdrasilX,YggdrasilY,YggdrasilZ,YggdrasilHeading,Flags)=(words[0],words[1],words[2],words[3],words[4]);
    }

    /// <summary>Saves written before these cells were named: +0x1844, +0x1846, +0x184e, +0x1850, +0x1852, +0x1854, +0x1856.</summary>
    internal void ReadLegacyMarkerRegisters(JsonElement markers)
    {
        if (markers.GetArrayLength()!=7) throw new ArgumentException("A save has the wrong marker register count.");
        Span<ushort> words=stackalloc ushort[7]; int index=0; foreach (var value in markers.EnumerateArray()) words[index++]=value.GetUInt16();
        (ThamesX,ThamesZ,DriftX,DriftLowZ,DriftZ,DriftPlaced,DriftScriptMark)=(words[0],words[1],words[2],words[3],words[4],words[5],words[6]);
    }
}

public sealed partial class XenoWorld
{
    /// <summary>Travel state shared by field scripts (fe b9..bc, fe d5..d7) and the world map.</summary>
    public WorldMapTravelState WorldMap { get; } = new();
    /// <summary>The scratch half-word 1f8000aa (the y of the scratch place 1f8000a8) as the last module left it, or null while
    /// unknown (boot, a load: the modules before the first field were not traced). The field's model-surface collision writes it
    /// (8004a564, IFieldHost.SurfaceScratch); the map's draw task writes 0 every frame (800983a0) and its object tasks after it
    /// leave it unknown; the runner, loader, decompressor and a battle write none. Not saved.</summary>
    public int? ScratchPlaceY;
}
