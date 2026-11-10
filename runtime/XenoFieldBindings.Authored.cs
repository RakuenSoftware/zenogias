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
        IntegerSequence("marker_registers",world=>world.MarkerRegisters.Length,(world,index)=>world.MarkerRegisters[index],(world,index,value)=>world.MarkerRegisters[index]=unchecked((ushort)value));
        for(int register=0;register<7;register++)IntegerElement("marker_registers/"+register.ToString(CultureInfo.InvariantCulture),"marker_registers",register);
        Boolean("advanced_deathblows",static world=>world.AdvancedDeathblows,static (world,value)=>world.AdvancedDeathblows=value);
    }
}
