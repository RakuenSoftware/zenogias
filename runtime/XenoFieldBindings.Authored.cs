using System.Globalization;

namespace Xeno;

public partial class XenoFieldBindings<TPresentation> where TPresentation : struct
{
    /// <summary>Typed registers written by field fe b8 (battle entry) and fe d5/d6/d7 (campaign markers), and the
    /// Battling result read by fe c0.</summary>
    private void RegisterAuthoredRegisters()
    {
        var entry=Field.BattleEntry;
        Integer("battle_entry/encounter",_=>(long)entry.Encounter,(_,value)=>entry.Encounter=BattleEntryRegisters.Mode(value));
        Integer("battle_entry/scripted",_=>(long)entry.Scripted,(_,value)=>entry.Scripted=BattleEntryRegisters.Mode(value));
        Integer("battle_entry/selected",_=>(long)entry.Selected,(_,value)=>entry.Selected=BattleEntryRegisters.Mode(value));
        // Field fe c0 copies the Battling result byte (80050622); only the Battling owner writes it.
        var battling=Field.Battling;
        Integer("battling/result",_=>battling.Result,(_,_)=>throw new System.InvalidOperationException("The Battling result belongs to its program."));
        Boolean("advanced_deathblows",static world=>world.AdvancedDeathblows,static (world,value)=>world.AdvancedDeathblows=value);
        RegisterWorldMapTravel();
    }

    /// <summary>The named world-map cells field scripts store (fe ba, fe bc, fe d7) and load (fe b9, fe bb, fe d5, fe d6).</summary>
    private void RegisterWorldMapTravel()
    {
        Integer("world_map/yggdrasil/x",static world=>world.WorldMap.YggdrasilX,static (world,value)=>world.WorldMap.YggdrasilX=unchecked((ushort)value));
        Integer("world_map/yggdrasil/y",static world=>world.WorldMap.YggdrasilY,static (world,value)=>world.WorldMap.YggdrasilY=unchecked((ushort)value));
        Integer("world_map/yggdrasil/z",static world=>world.WorldMap.YggdrasilZ,static (world,value)=>world.WorldMap.YggdrasilZ=unchecked((ushort)value));
        Integer("world_map/yggdrasil/heading",static world=>world.WorldMap.YggdrasilHeading,static (world,value)=>world.WorldMap.YggdrasilHeading=unchecked((ushort)value));
        Integer("world_map/flags",static world=>world.WorldMap.Flags,static (world,value)=>world.WorldMap.Flags=unchecked((ushort)value));
        Integer("world_map/thames/x",static world=>world.WorldMap.ThamesX,static (world,value)=>world.WorldMap.ThamesX=unchecked((ushort)value));
        Integer("world_map/thames/z",static world=>world.WorldMap.ThamesZ,static (world,value)=>world.WorldMap.ThamesZ=unchecked((ushort)value));
        Integer("world_map/drift/x",static world=>world.WorldMap.DriftX,static (world,value)=>world.WorldMap.DriftX=unchecked((ushort)value));
        Integer("world_map/drift/low_z",static world=>world.WorldMap.DriftLowZ,static (world,value)=>world.WorldMap.DriftLowZ=unchecked((ushort)value));
        Integer("world_map/drift/z",static world=>world.WorldMap.DriftZ,static (world,value)=>world.WorldMap.DriftZ=unchecked((ushort)value));
        Integer("world_map/drift/placed",static world=>world.WorldMap.DriftPlaced,static (world,value)=>world.WorldMap.DriftPlaced=unchecked((ushort)value));
        Integer("world_map/drift/script_mark",static world=>world.WorldMap.DriftScriptMark,static (world,value)=>world.WorldMap.DriftScriptMark=unchecked((ushort)value));
    }
}
