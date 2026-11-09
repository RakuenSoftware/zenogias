using System;
using System.Text.Json;

namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>Serialize the actual campaign on the game thread. No save DTO or world snapshot is constructed.</summary>
    public void WriteSave(Utf8JsonWriter writer)
    {
        if (Battle!=null) throw new InvalidOperationException("A campaign save requires a retired encounter.");
        writer.WriteStartObject(); writer.WriteNumber("gold",Gold); writer.WriteNumber("random_seed",RandomSeed); writer.WriteNumber("party_frame_mask",PartyFrameMask);
        writer.WriteStartArray("variables"); foreach (ushort word in Variables.Words) writer.WriteNumberValue(word); writer.WriteEndArray();
        writer.WriteStartArray("geometry");
        writer.WriteNumberValue(GeometryRegisters.At21A0); writer.WriteNumberValue(GeometryRegisters.At21A4); writer.WriteNumberValue(GeometryRegisters.At21A2);
        writer.WriteNumberValue(GeometryRegisters.At21A6); writer.WriteNumberValue(GeometryRegisters.At21AA); writer.WriteNumberValue(GeometryRegisters.At21A8); writer.WriteEndArray();
        writer.WriteStartArray("active"); foreach (var member in Roster.Active) writer.WriteNumberValue(member.Id); writer.WriteEndArray();
        writer.WriteStartArray("characters"); foreach (var member in Roster.Active) member.WriteSave(writer); foreach (var member in Roster.Inactive) member.WriteSave(writer); writer.WriteEndArray();
        writer.WritePropertyName("inventory"); Inventory.WriteSave(writer); writer.WriteEndObject();
    }
    public static XenoWorld ReadSave(JsonElement source)
    {
        var world=new XenoWorld { Gold=source.GetProperty("gold").GetUInt32(),RandomSeed=source.GetProperty("random_seed").GetUInt32(),GeometryRegisters=FieldGeometryRegisters.Load(source.GetProperty("geometry")) };
        if(source.TryGetProperty("party_frame_mask",out var frameMask))world.PartyFrameMask=frameMask.GetUInt32();
        var variables=source.GetProperty("variables");
        if (variables.GetArrayLength()!=world.Variables.Words.Length) throw new ArgumentException("A save has the wrong campaign word count.");
        int address=0; foreach (var word in variables.EnumerateArray()) { world.Variables.Write(address,word.GetUInt16()); address+=2; }
        var characters=source.GetProperty("characters");
        if (characters.GetArrayLength()!=11) throw new ArgumentException("A Xenogears save requires eleven unique character records.");
        foreach (var character in characters.EnumerateArray()) world.Roster.AddInactive(CharacterState.ReadSave(character));
        var active=source.GetProperty("active");
        if (active.GetArrayLength() is <1 or >3) throw new ArgumentException("The saved active party has an invalid size.");
        Span<int> membership=stackalloc int[3]; int count=0; foreach (var member in active.EnumerateArray()) membership[count++]=member.GetInt32();
        world.Roster.SetActive(membership[..count]); world.Inventory.ReadSave(source.GetProperty("inventory")); return world;
    }
}

public sealed partial class CharacterState
{
    public void WriteSave(Utf8JsonWriter writer)
    {
        if (InEncounter) throw new InvalidOperationException("A character save requires persistent status.");
        writer.WriteStartObject(); writer.WriteNumber("Id",Id);
        writer.WriteNumber(nameof(Hp),Hp);
        writer.WriteNumber(nameof(MaxHp),MaxHp);
        writer.WriteNumber(nameof(Ep),Ep);
        writer.WriteNumber(nameof(MaxEp),MaxEp);
        writer.WriteNumber(nameof(Attack),Attack);
        writer.WriteNumber(nameof(Defence),Defence);
        writer.WriteNumber(nameof(Armour),Armour);
        writer.WriteNumber(nameof(Hit),Hit);
        writer.WriteNumber(nameof(Evade),Evade);
        writer.WriteNumber(nameof(SpecialAccuracy),SpecialAccuracy);
        writer.WriteNumber(nameof(Agility),Agility);
        writer.WriteNumber(nameof(Ether),Ether);
        writer.WriteNumber(nameof(EtherDefence),EtherDefence);
        writer.WriteNumber(nameof(WeaponId),WeaponId);
        writer.WriteNumber(nameof(PowerTrait0),PowerTrait0);writer.WriteNumber(nameof(PowerTrait1),PowerTrait1);writer.WriteNumber(nameof(PowerTrait2),PowerTrait2);writer.WriteNumber(nameof(PowerTrait3),PowerTrait3);
        writer.WriteNumber(nameof(WeightBase),WeightBase);
        writer.WriteNumber(nameof(WeightExtra),WeightExtra);
        writer.WriteNumber(nameof(Level),Level);
        writer.WriteNumber(nameof(EtherLevel),EtherLevel);
        writer.WriteNumber(nameof(Abilities0),Abilities0);
        writer.WriteNumber(nameof(Abilities1),Abilities1);
        writer.WriteNumber(nameof(Abilities2),Abilities2);
        writer.WriteNumber(nameof(Abilities3),Abilities3);
        writer.WriteNumber(nameof(PhysicalExpRemaining),PhysicalExpRemaining);
        writer.WriteNumber(nameof(EtherExpRemaining),EtherExpRemaining);
        writer.WriteNumber(nameof(EntityFlags),EntityFlags);
        writer.WriteNumber(nameof(CommandLoadout),CommandLoadout);
        writer.WriteNumber(nameof(CommandsDefault),CommandsDefault);
        writer.WriteNumber(nameof(KillTracker),KillTracker);
        writer.WriteNumber(nameof(StopTicks),StopTicks);
        writer.WriteNumber(nameof(ApPerTurn),ApPerTurn);
        writer.WriteNumber(nameof(ApStock),ApStock);
        writer.WriteNumber(nameof(LearningRate),LearningRate);
        writer.WriteNumber(nameof(LearningModifier),LearningModifier);
        writer.WriteNumber(nameof(PhysicalExp),PhysicalExp);
        writer.WriteNumber(nameof(EtherExp),EtherExp);
        writer.WriteNumber(nameof(Status32),Status32);
        writer.WriteNumber(nameof(Status34),Status34);
        writer.WriteNumber(nameof(Status36),Status36);
        writer.WriteNumber(nameof(Status38),Status38);
        writer.WriteNumber(nameof(Status7c),Status7c);
        writer.WriteNumber(nameof(Status7e),Status7e);
        writer.WriteNumber(nameof(Status80),Status80);
        writer.WriteNumber(nameof(Status82),Status82);
        writer.WriteNumber(nameof(Status84),Status84);
        writer.WriteNumber(nameof(Status86),Status86);
        writer.WriteNumber(nameof(Status88),Status88);
        writer.WriteNumber(nameof(Status8a),Status8a);
        writer.WriteNumber(nameof(Status8c),Status8c);
        writer.WriteNumber(nameof(Status8e),Status8e);
        writer.WriteNumber(nameof(CommandsEnabled),CommandsEnabled);
        writer.WriteBoolean(nameof(Mounted),Mounted);
        writer.WriteBoolean(nameof(Available),Available);
        writer.WriteBoolean(nameof(PartyLocked),PartyLocked);
        writer.WriteStartArray(nameof(Accessories)); foreach (int value in Accessories) writer.WriteNumberValue(value); writer.WriteEndArray();
        writer.WriteStartArray(nameof(Proficiency)); foreach (int value in Proficiency) writer.WriteNumberValue(value); writer.WriteEndArray();
        writer.WriteStartArray(nameof(StatusTimers)); foreach (int value in StatusTimers) writer.WriteNumberValue(value); writer.WriteEndArray();
        writer.WritePropertyName(nameof(Gear)); Gear.WriteSave(writer); writer.WriteEndObject();
    }
    public static CharacterState ReadSave(JsonElement source)
    {
        int id=source.GetProperty("Id").GetInt32(); if ((uint)id>=11) throw new ArgumentException("The saved character has an invalid source identity.");
        var character=new CharacterState(id)
        {
            Hp=source.GetProperty(nameof(Hp)).GetInt64(),
            MaxHp=source.GetProperty(nameof(MaxHp)).GetInt64(),
            Ep=source.GetProperty(nameof(Ep)).GetInt64(),
            MaxEp=source.GetProperty(nameof(MaxEp)).GetInt64(),
            Attack=source.GetProperty(nameof(Attack)).GetInt32(),
            Defence=source.GetProperty(nameof(Defence)).GetInt32(),
            Armour=source.GetProperty(nameof(Armour)).GetInt32(),
            Hit=source.GetProperty(nameof(Hit)).GetInt32(),
            Evade=source.GetProperty(nameof(Evade)).GetInt32(),
            SpecialAccuracy=source.GetProperty(nameof(SpecialAccuracy)).GetInt32(),
            Agility=source.GetProperty(nameof(Agility)).GetInt32(),
            Ether=source.GetProperty(nameof(Ether)).GetInt32(),
            EtherDefence=source.GetProperty(nameof(EtherDefence)).GetInt32(),
            WeaponId=source.GetProperty(nameof(WeaponId)).GetInt32(),
            PowerTrait0=source.GetProperty(nameof(PowerTrait0)).GetInt32(),PowerTrait1=source.GetProperty(nameof(PowerTrait1)).GetInt32(),PowerTrait2=source.GetProperty(nameof(PowerTrait2)).GetInt32(),PowerTrait3=source.GetProperty(nameof(PowerTrait3)).GetInt32(),
            WeightBase=source.GetProperty(nameof(WeightBase)).GetInt32(),
            WeightExtra=source.GetProperty(nameof(WeightExtra)).GetInt32(),
            Level=source.GetProperty(nameof(Level)).GetInt32(),
            EtherLevel=source.GetProperty(nameof(EtherLevel)).GetInt32(),
            Abilities0=source.GetProperty(nameof(Abilities0)).GetInt32(),
            Abilities1=source.GetProperty(nameof(Abilities1)).GetInt32(),
            Abilities2=source.GetProperty(nameof(Abilities2)).GetInt32(),
            Abilities3=source.GetProperty(nameof(Abilities3)).GetInt32(),
            PhysicalExpRemaining=source.GetProperty(nameof(PhysicalExpRemaining)).GetInt32(),
            EtherExpRemaining=source.GetProperty(nameof(EtherExpRemaining)).GetInt32(),
            EntityFlags=source.GetProperty(nameof(EntityFlags)).GetInt32(),
            CommandLoadout=source.GetProperty(nameof(CommandLoadout)).GetInt32(),
            CommandsDefault=source.GetProperty(nameof(CommandsDefault)).GetInt32(),
            KillTracker=source.GetProperty(nameof(KillTracker)).GetInt32(),
            StopTicks=source.GetProperty(nameof(StopTicks)).GetInt32(),
            ApPerTurn=source.GetProperty(nameof(ApPerTurn)).GetInt32(),
            ApStock=source.GetProperty(nameof(ApStock)).GetInt32(),
            LearningRate=source.GetProperty(nameof(LearningRate)).GetInt32(),
            LearningModifier=source.GetProperty(nameof(LearningModifier)).GetInt32(),
            PhysicalExp=source.GetProperty(nameof(PhysicalExp)).GetUInt32(),
            EtherExp=source.GetProperty(nameof(EtherExp)).GetUInt32(),
            Status32=source.GetProperty(nameof(Status32)).GetInt32(),
            Status34=source.GetProperty(nameof(Status34)).GetInt32(),
            Status36=source.GetProperty(nameof(Status36)).GetInt32(),
            Status38=source.GetProperty(nameof(Status38)).GetInt32(),
            Status7c=source.GetProperty(nameof(Status7c)).GetInt32(),
            Status7e=source.GetProperty(nameof(Status7e)).GetInt32(),
            Status80=source.GetProperty(nameof(Status80)).GetInt32(),
            Status82=source.GetProperty(nameof(Status82)).GetInt32(),
            Status84=source.GetProperty(nameof(Status84)).GetInt32(),
            Status86=source.GetProperty(nameof(Status86)).GetInt32(),
            Status88=source.GetProperty(nameof(Status88)).GetInt32(),
            Status8a=source.GetProperty(nameof(Status8a)).GetInt32(),
            Status8c=source.GetProperty(nameof(Status8c)).GetInt32(),
            Status8e=source.GetProperty(nameof(Status8e)).GetInt32(),
            CommandsEnabled=source.GetProperty(nameof(CommandsEnabled)).GetInt32(),
            Mounted=source.GetProperty(nameof(Mounted)).GetBoolean(),
            Available=source.GetProperty(nameof(Available)).GetBoolean(),
        };
        if(source.TryGetProperty(nameof(PartyLocked),out var partyLocked))character.PartyLocked=partyLocked.GetBoolean();
        if (character.Hp<0 || character.MaxHp<0 || character.Hp>character.MaxHp || character.Ep<0 || character.MaxEp<0 || character.Ep>character.MaxEp) throw new ArgumentException("The saved character has invalid HP or EP.");
        var accessories=source.GetProperty(nameof(Accessories));
        if (accessories.GetArrayLength()!=3) throw new ArgumentException("The saved Accessories bank has the wrong source size.");
        for (int index=0;index<3;index++) character.Accessories[index]=accessories[index].GetInt32();
        var proficiency=source.GetProperty(nameof(Proficiency));
        if (proficiency.GetArrayLength()!=7) throw new ArgumentException("The saved Proficiency bank has the wrong source size.");
        for (int index=0;index<7;index++) character.Proficiency[index]=proficiency[index].GetInt32();
        var statustimers=source.GetProperty(nameof(StatusTimers));
        if (statustimers.GetArrayLength()!=13) throw new ArgumentException("The saved StatusTimers bank has the wrong source size.");
        for (int index=0;index<13;index++) character.StatusTimers[index]=statustimers[index].GetInt32();
        character.Gear.ReadSave(source.GetProperty(nameof(Gear))); return character;
    }
}

public sealed partial class GearState
{
    public void WriteSave(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteNumber(nameof(Id),Id);
        writer.WriteNumber(nameof(Hp),Hp);
        writer.WriteNumber(nameof(MaxHp),MaxHp);
        writer.WriteNumber(nameof(Fuel),Fuel);
        writer.WriteNumber(nameof(MaxFuel),MaxFuel);
        writer.WriteNumber(nameof(Status7c),Status7c);
        writer.WriteNumber(nameof(Agility),Agility);
        writer.WriteNumber(nameof(EngineOutput),EngineOutput);
        writer.WriteNumber(nameof(PowerScale),PowerScale);
        writer.WriteNumber(nameof(Armour),Armour);
        writer.WriteNumber(nameof(PowerTrait0),PowerTrait0);
        writer.WriteNumber(nameof(PowerTrait1),PowerTrait1);
        writer.WriteNumber(nameof(PowerTrait2),PowerTrait2);
        writer.WriteNumber(nameof(Status80),Status80);
        writer.WriteNumber(nameof(Status82),Status82);
        writer.WriteNumber(nameof(Status84),Status84);
        writer.WriteNumber(nameof(Status86),Status86);
        writer.WriteEndObject();
    }
    public void ReadSave(JsonElement source)
    {
        Id=source.GetProperty(nameof(Id)).GetInt32();
        Hp=source.GetProperty(nameof(Hp)).GetInt64();
        MaxHp=source.GetProperty(nameof(MaxHp)).GetInt64();
        Fuel=source.GetProperty(nameof(Fuel)).GetInt64();
        MaxFuel=source.GetProperty(nameof(MaxFuel)).GetInt64();
        Status7c=source.GetProperty(nameof(Status7c)).GetInt32();
        Agility=source.GetProperty(nameof(Agility)).GetInt32();
        EngineOutput=source.TryGetProperty(nameof(EngineOutput),out var engine_output)?engine_output.GetInt32():0;
        PowerScale=source.TryGetProperty(nameof(PowerScale),out var power_scale)?power_scale.GetInt32():0;
        Armour=source.TryGetProperty(nameof(Armour),out var armour)?armour.GetInt32():0;
        PowerTrait0=source.TryGetProperty(nameof(PowerTrait0),out var power_trait0)?power_trait0.GetInt32():0;
        PowerTrait1=source.TryGetProperty(nameof(PowerTrait1),out var power_trait1)?power_trait1.GetInt32():0;
        PowerTrait2=source.TryGetProperty(nameof(PowerTrait2),out var power_trait2)?power_trait2.GetInt32():0;
        Status80=source.TryGetProperty(nameof(Status80),out var status80)?status80.GetInt32():0;
        Status82=source.TryGetProperty(nameof(Status82),out var status82)?status82.GetInt32():0;
        Status84=source.TryGetProperty(nameof(Status84),out var status84)?status84.GetInt32():0;
        Status86=source.TryGetProperty(nameof(Status86),out var status86)?status86.GetInt32():0;
        if (Hp<0 || MaxHp<0 || Hp>MaxHp || Fuel<0 || MaxFuel<0 || Fuel>MaxFuel) throw new ArgumentException("The saved Gear has invalid resources.");
    }
}

public sealed partial class InventoryState
{
    public void WriteSave(Utf8JsonWriter writer)
    {
        writer.WriteStartArray();
        foreach (var bank in Categories)
        {
            writer.WriteStartArray(); foreach (var slot in bank)
            {
                if (slot.Item==0) writer.WriteNullValue();
                else { writer.WriteStartArray(); writer.WriteNumberValue(slot.Item); writer.WriteNumberValue(slot.Quantity); writer.WriteEndArray(); }
            }
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }
    public void ReadSave(JsonElement source)
    {
        ReadOnlySpan<int> capacities=[150,100,200,100,150];
        if (source.GetArrayLength()!=capacities.Length) throw new ArgumentException("The saved inventory has the wrong source category count.");
        var categories=new ItemStack[capacities.Length][]; Span<bool> seen=stackalloc bool[256];
        for (int category=0;category<categories.Length;category++)
        {
            var bank=source[category]; if (bank.GetArrayLength()!=capacities[category]) throw new ArgumentException("The saved inventory has the wrong ordered slot capacity.");
            categories[category]=new ItemStack[bank.GetArrayLength()]; seen.Clear(); int index=0;
            foreach (var entry in bank.EnumerateArray())
            {
                if (entry.ValueKind!=JsonValueKind.Null)
                {
                    if (entry.GetArrayLength()!=2) throw new ArgumentException("The saved item stack has an invalid shape.");
                    int item=entry[0].GetInt32(),quantity=entry[1].GetInt32();
                    if (item is <1 or >255 || quantity is <0 or >99 || seen[item]) throw new ArgumentException("The saved inventory contains an invalid or repeated stack.");
                    seen[item]=true; categories[category][index]=new() { Item=item,Quantity=quantity };
                }
                index++;
            }
        }
        Categories=categories;
    }
}
