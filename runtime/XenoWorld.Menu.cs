using System;
using System.Text.Json;

namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>
    /// Original Gear records that no character record holds. Each record here names its retail Gear id; it exists once the
    /// main menu's recalculation has mirrored a Gear into it (801e3ecc: 0->1, 1->15, 2->10, 3->11, 4->12, 5->13, 6->14).
    /// </summary>
    public GearState?[] SpareGears { get; } = new GearState?[GearEquipmentCatalog.Gears];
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
        foreach(var gear in SpareGears)if(gear!=null)gear.WriteSave(writer);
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
            if((uint)gear.Id>=(uint)SpareGears.Length || SpareGears[gear.Id]!=null)throw new ArgumentException("A save has an invalid spare Gear record.");
            SpareGears[gear.Id]=gear;
        }
    }
}
