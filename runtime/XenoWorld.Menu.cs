// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;

namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>
    /// The campaign's 20 Gear records (the kernel's Gear table, save record +0x978 + 0xa4 * id): the one owner. Character
    /// records name one by their +0xa0 byte and share it (<see cref="AssignGear"/>); fe a4, the menus' recalculation
    /// mirrors (801e3ecc: 0->1, 1->15, 2->10, 3->11, 4->12, 5->13, 6->14) and the battles reach the same records.
    /// </summary>
    public GearState[] Gears { get; } = NewGears();
    private static GearState[] NewGears() { var gears=new GearState[GearEquipmentCatalog.Gears];for(int id=0;id<gears.Length;id++)gears[id]=new GearState {Id=id};return gears; }
    private readonly bool[] _gearLoaded=new bool[GearEquipmentCatalog.Gears];

    /// <summary>
    /// Record +0xa0 = <paramref name="id"/>: the character uses Gear record <paramref name="id"/> (-1 / 0xff: none, a record
    /// of its own). A character whose Gear fields were loaded before its Gear was named (New Game's character records,
    /// saves) carries them in a record of its own: the first such character named for a record not yet loaded makes it the
    /// table's record; any later one shares the table's.
    /// </summary>
    public void AssignGear(CharacterState member,int id)
    {
        if(id<0){if(IsGearRecord(member.Gear))member.BindGear(new GearState());else member.Gear.Id=-1;return;}
        if(id>=Gears.Length)throw new ArgumentOutOfRangeException(nameof(id),$"Gear record {id} does not exist (20 records).");
        if(!IsGearRecord(member.Gear) && !_gearLoaded[id]){member.Gear.Id=id;Gears[id]=member.Gear;}
        else member.BindGear(Gears[id]);
        _gearLoaded[id]=true;
    }
    /// <summary>Gear record <paramref name="id"/>; one nothing has written yet starts from <paramref name="fresh"/>.</summary>
    public GearState GearRecord(int id,Action<GearState>? fresh=null)
    {
        if(!_gearLoaded[id]){fresh?.Invoke(Gears[id]);_gearLoaded[id]=true;}
        return Gears[id];
    }
    /// <summary>A saved record no character holds becomes the table's record of its Gear.</summary>
    public void RestoreGearRecord(GearState gear)
    {
        if((uint)gear.Id>=(uint)Gears.Length || _gearLoaded[gear.Id])throw new ArgumentException("A save has an invalid spare Gear record.");
        Gears[gear.Id]=gear;_gearLoaded[gear.Id]=true;
    }
    /// <summary>Whether Gear record <paramref name="id"/> has been written (loaded, named or initialised).</summary>
    public bool GearRecordLoaded(int id) => _gearLoaded[id];
    private bool IsGearRecord(GearState gear) => (uint)gear.Id<(uint)Gears.Length && ReferenceEquals(Gears[gear.Id],gear);
    /// <summary>Whether a roster character holds Gear record <paramref name="id"/>.</summary>
    public bool GearHeld(int id) { foreach(var member in Roster.Active)if(member.Gear.Id==id && ReferenceEquals(member.Gear,Gears[id]))return true; foreach(var member in Roster.Inactive)if(member.Gear.Id==id && ReferenceEquals(member.Gear,Gears[id]))return true; return false; }
    /// <summary>
    /// 80059488: the play-time counter in 1/60 s. The executable's vertical-blank callback (8003634c, installed at 80019618)
    /// adds one every frame whatever runs; the pause loops (80078184, 801c7db8) put back the value they found. It is word 0
    /// of the memory-card file (written by 801cbca0, restored by 801cb2b8), so it travels with the save, and it wraps at 2^32.
    /// </summary>
    public uint PlayTime;

    private void WriteMenuState(Utf8JsonWriter writer)
    {
        writer.WriteNumber("play_time",PlayTime);
        writer.WriteStartArray("spare_gears");
        for(int id=0;id<Gears.Length;id++)if(_gearLoaded[id] && !GearHeld(id))Gears[id].WriteSave(writer);
        writer.WriteEndArray();
    }
    /// <summary>A save made before these were typed starts at play time 0 and has no spare record.</summary>
    private void ReadMenuState(JsonElement source)
    {
        if(source.TryGetProperty("play_time",out var time))PlayTime=time.GetUInt32();
        if(!source.TryGetProperty("spare_gears",out var spares))return;
        foreach(var record in spares.EnumerateArray())
        {
            var gear=new GearState();gear.ReadSave(record);
            RestoreGearRecord(gear);
        }
    }
}
