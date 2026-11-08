using System;
using System.Globalization;
using System.Text.Json;

namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>Read the former on-disk roster/reference format at the save boundary only.</summary>
    public static XenoWorld ReadLegacySave(JsonElement source,JsonElement fieldProgram,bool equipmentVersion)
    {
        var bindings=new XenoFieldBindings<int>(fieldProgram); var world=new XenoWorld();
        if(source.TryGetProperty("party_frame_mask",out var frameMask))world.PartyFrameMask=checked((uint)frameMask.GetDouble());
        var party=source.GetProperty("party"); if (party.GetArrayLength() is <1 or >3) throw new ArgumentException("The legacy save has an invalid party size.");
        Span<int> membership=stackalloc int[3]; int count=0;
        foreach (var member in party.EnumerateArray())
        {
            double value=member.GetDouble(); if (!double.IsFinite(value) || value!=Math.Truncate(value) || value is <0 or >10) throw new ArgumentException("The legacy party has an invalid identity.");
            membership[count++]=(int)value;
        }
        var templates=fieldProgram.GetProperty("world").GetProperty("character_stats"); var actors=source.GetProperty("actors");
        for (int id=0;id<11;id++)
        {
            string name=id.ToString(CultureInfo.InvariantCulture); var character=new CharacterState(id); world.Roster.AddInactive(character);
            var record=actors.GetProperty(name); bool active=membership[..count].IndexOf(id)>=0;
            if (record.TryGetProperty("$ref",out var reference))
            {
                if (reference.GetArrayLength()!=3 || reference[0].GetString()!="roster" || reference[1].GetString()!=(active?"active":"inactive") || reference[2].GetString()!=name) throw new ArgumentException("A legacy character reference names the wrong roster owner.");
                record=source.GetProperty("roster").GetProperty(reference[1].GetString()!).GetProperty(name);
                if (record.TryGetProperty("$ref",out _)) throw new ArgumentException("A legacy roster entry must own its character record.");
            }
            foreach (var stat in templates.GetProperty(name).EnumerateObject())
            {
                if (!record.TryGetProperty(stat.Name,out var value))
                {
                    if (equipmentVersion || stat.Name is not ("weapon_id" or "accessory_0" or "accessory_1" or "accessory_2")) throw new ArgumentException("The legacy save is missing character stat "+stat.Name+".");
                    value=stat.Value;
                }
                bindings.LoadValue(world,"character_stats/"+name+"/"+stat.Name,value);
            }
            foreach (string family in new[] {"mounted","assigned_gears"})
            {
                var value=source.GetProperty(family).GetProperty(name); string property=family=="mounted"?"mounted":"assigned_gear";
                if (value.ValueKind==JsonValueKind.Object)
                {
                    var address=value.GetProperty("$ref");
                    bool characterAlias=address.GetArrayLength()==3 && (address[0].GetString() is "actors" or "character_stats") && address[1].GetString()==name && address[2].GetString()==property;
                    bool rosterAlias=address.GetArrayLength()==4 && address[0].GetString()=="roster" && address[1].GetString()==(active?"active":"inactive") && address[2].GetString()==name && address[3].GetString()==property;
                    if (!characterAlias && !rosterAlias) throw new ArgumentException("A legacy scalar reference names the wrong character owner.");
                    value=record.GetProperty(property);
                }
                bindings.LoadValue(world,family+"/"+name,value);
            }
            if (character.Hp<0 || character.Hp>character.MaxHp || character.Ep<0 || character.Ep>character.MaxEp) throw new ArgumentException("A legacy character has invalid HP or EP.");
        }
        world.Roster.SetActive(membership[..count]);
        int availableMask=0;
        foreach (var available in source.GetProperty("available_party").EnumerateArray())
        {
            double value=available.GetDouble(); if (!double.IsFinite(value) || value!=Math.Truncate(value) || value is <0 or >10 || (availableMask&(1<<(int)value))!=0) throw new ArgumentException("The legacy availability list is invalid.");
            availableMask|=1<<(int)value; world.Roster.Get((int)value).Available=true;
        }
        bindings.LoadValue(world,"gold",source.GetProperty("gold")); bindings.LoadValue(world,"random_seed",source.GetProperty("random_seed"));
        foreach (var variable in source.GetProperty("vars").EnumerateObject())
        {
            int address=int.Parse(variable.Name,NumberStyles.None,CultureInfo.InvariantCulture); double value=variable.Value.GetDouble();
            if ((uint)address>=0x400 || (address&1)!=0 || !double.IsFinite(value) || value!=Math.Truncate(value) || value is <-32768 or >65535) throw new ArgumentException("The legacy persistent word bank is invalid.");
            world.Variables.Write(address,(int)value);
        }
        ReadOnlySpan<int> capacities=[150,100,200,100,150]; var slots=source.GetProperty("inventory_slots"); var quantities=source.GetProperty("inventory");
        world.Inventory.Categories=new ItemStack[5][];
        for (int category=0;category<5;category++)
        {
            var bank=slots.GetProperty(category.ToString(CultureInfo.InvariantCulture));
            if (bank.GetArrayLength()!=capacities[category]) throw new ArgumentException("The legacy inventory has the wrong ordered capacity.");
            world.Inventory.Categories[category]=new ItemStack[bank.GetArrayLength()]; int index=0;
            foreach (var slot in bank.EnumerateArray())
            {
                double encoded=slot.GetDouble();
                if (!double.IsFinite(encoded) || encoded!=Math.Truncate(encoded) || encoded is <-1 or >=1280 || encoded>=0 && ((int)encoded>>8)!=category) throw new ArgumentException("The legacy inventory slot is invalid.");
                if (encoded>=0)
                {
                    world.Inventory.SetSlot(category,index,(int)encoded);
                    double quantity=quantities.GetProperty(((int)encoded).ToString(CultureInfo.InvariantCulture)).GetDouble();
                    if (!double.IsFinite(quantity) || quantity!=Math.Truncate(quantity) || quantity is <0 or >99) throw new ArgumentException("The legacy item quantity is invalid.");
                    world.Inventory.SetQuantity((int)encoded,(int)quantity);
                }
                index++;
            }
        }
        foreach (var quantity in quantities.EnumerateObject())
        {
            int item=int.Parse(quantity.Name,NumberStyles.None,CultureInfo.InvariantCulture); double value=quantity.Value.GetDouble();
            if ((uint)item>=1280 || !double.IsFinite(value) || value!=Math.Truncate(value) || value is <0 or >99 || world.Inventory.Quantity(item)!=(int)value) throw new ArgumentException("The legacy inventory counter has no matching ordered slot.");
        }
        return world;
    }
}
