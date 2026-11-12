using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Xeno.Tests.Domain;

internal static class SaveContracts
{
    private static bool SameTravel(WorldMapTravelState left,WorldMapTravelState right)
    {
        foreach (var field in typeof(WorldMapTravelState).GetFields(BindingFlags.Public|BindingFlags.Instance))
        {
            if (field.FieldType==typeof(ushort[])) { if (!((ushort[])field.GetValue(left)!).AsSpan().SequenceEqual((ushort[])field.GetValue(right)!)) return false; }
            else if (!Equals(field.GetValue(left),field.GetValue(right))) return false;
        }
        return true;
    }
    public static void Run()
    {
        // 80035e44's play-time bytes count the same vertical blanks as the play-time word and stop at 100 hours.
        foreach (var (ticks,hours,minutes,seconds) in new (uint,int,int,int)[] { (0,0,0,0),(59,0,0,0),(60,0,0,1),(3600*60-1,0,59,59),(3600*60,1,0,0),(((99*60+59)*60+59)*60+59,99,59,59),(360000*60,100,0,0),(uint.MaxValue,100,0,0) })
            if (new XenoWorld { PlayTime=ticks }.PlayClock()!=(hours,minutes,seconds)) throw new Exception($"Play clock of {ticks} ticks is {new XenoWorld { PlayTime=ticks }.PlayClock()}.");
        var original=new XenoWorld { Gold=12345,RandomSeed=0xfedcba98,PartyFrameMask=0xfffd,GeometryRegisters=new(-1,2,-3,4,-5,6) };
        var masked=new XenoWorld { PartyFrameMask=1 };
        var member0=new CharacterState(0);var member2=new CharacterState(2);
        masked.Roster.AddInactive(member0);masked.Roster.AddInactive(member2);masked.Roster.SetActive(new[]{0,2});foreach(var fielded in masked.Roster.Active)fielded.Available=true;
        var maskedBattle=masked.BeginBattle();
        if(!ReferenceEquals(maskedBattle[0].Character,member0) || maskedBattle[1].Filled || masked.Roster.Active.Count!=2 || member2.InEncounter)throw new Exception("Battle frame mask detached or entered the excluded roster member.");
        masked.EndBattle();
        // 801e53dc: the available word masks a party slot like the frame word, and survivors pack in slot order.
        member0.Available=false;masked.PartyFrameMask=65535;member0.Mounted=true;member2.Mounted=false;
        var packed=masked.BeginBattle();
        if(!ReferenceEquals(packed[0].Character,member2) || packed[1].Filled || member0.InEncounter)throw new Exception("An unavailable party member entered the encounter or kept its battle slot.");
        // 801e40e0: battle slot n takes the mount byte of party slot n, here the unavailable member's; the fighter's own byte is untouched.
        if(!packed[0].Mounted || member2.Mounted)throw new Exception("Battle slot 0 did not take party slot 0's mount byte.");
        masked.EndBattle();member0.Available=true;member0.Mounted=false;
        var unmasked=masked.BeginBattle();
        if(!ReferenceEquals(unmasked[0].Character,member0) || !ReferenceEquals(unmasked[1].Character,member2) || unmasked[0].Mounted || unmasked[1].Mounted)throw new Exception("An unmasked party did not enter in slot order with its own bodies.");
        masked.EndBattle();
        for (int address=0;address<0x400;address+=2) original.Variables.Write(address,address*73+0x8000);
        int[] capacities=[150,100,200,100,150]; original.Inventory.Categories=new ItemStack[5][];
        for (int category=0;category<5;category++) original.Inventory.Categories[category]=new ItemStack[capacities[category]];
        original.Inventory.Add(0,61,3); original.Inventory.Add(1,255,99); original.Inventory.SetSlot(2,77,2*256+20); // Preserve an ordered zero-quantity slot.
        for (int id=0;id<11;id++)
        {
            var character=new CharacterState(id); int value=100+id*100;
            foreach (var field in typeof(CharacterState).GetFields(BindingFlags.Public|BindingFlags.Instance))
            {
                if (field.FieldType==typeof(int)) field.SetValue(character,value++);
                else if (field.FieldType==typeof(uint)) field.SetValue(character,(uint)value++);
                else if (field.FieldType==typeof(long)) field.SetValue(character,(long)value++);
                else if (field.FieldType==typeof(bool)) field.SetValue(character,(value++&1)!=0);
                else throw new Exception("An untested persistent character field was introduced: "+field.Name);
            }
            character.Hp=7; character.Ep=3;
            foreach (var property in typeof(CharacterState).GetProperties(BindingFlags.Public|BindingFlags.Instance))
            {
                if (property.PropertyType==typeof(int[]) && property.GetValue(character) is int[] words) for (int index=0;index<words.Length;index++) words[index]=value++;
                else if (property.PropertyType==typeof(int) && property.SetMethod?.IsPublic==true) property.SetValue(character,value++);
            }
            foreach (var field in typeof(GearState).GetFields(BindingFlags.Public|BindingFlags.Instance))
            {
                if (field.FieldType==typeof(int)) field.SetValue(character.Gear,value++);
                else if (field.FieldType==typeof(long)) field.SetValue(character.Gear,(long)value++);
                else throw new Exception("An untested persistent Gear field was introduced: "+field.Name);
            }
            foreach(var property in typeof(GearState).GetProperties(BindingFlags.Public|BindingFlags.Instance))if(property.PropertyType==typeof(int) && property.SetMethod?.IsPublic==true)property.SetValue(character.Gear,value++);
            character.Gear.Hp=10; character.Gear.Fuel=20; original.Roster.AddInactive(character);
        }
        original.Roster.SetActive(new[] {2,0,10});foreach(var fielded in original.Roster.Active)fielded.Available=true;
        var travel=original.WorldMap; ushort cell=0x8001;
        foreach (var field in typeof(WorldMapTravelState).GetFields(BindingFlags.Public|BindingFlags.Instance))
        {
            if (field.FieldType==typeof(ushort[])) { var words=(ushort[])field.GetValue(travel)!; for (int index=0;index<words.Length;index++) { words[index]=cell; cell+=0x0111; } continue; }
            if (field.FieldType!=typeof(ushort)) throw new Exception("An untested world-map travel field was introduced: "+field.Name); field.SetValue(travel,cell); cell+=0x0111;
        }
        for (int counter=0;counter<original.AmmunitionCounters.Length;counter++) original.AmmunitionCounters[counter]=counter*2;
        using var bytes=new MemoryStream(); using (var writer=new Utf8JsonWriter(bytes)) original.WriteSave(writer);
        using var json=JsonDocument.Parse(bytes.GetBuffer().AsMemory(0,(int)bytes.Length));
        var restored=XenoWorld.ReadSave(json.RootElement);
        if (restored.Roster.Active.Count!=3 || restored.Roster.Active[0].Id!=2 || restored.Roster.Active[1].Id!=0 || restored.Roster.Active[2].Id!=10 || restored.Roster.Inactive.Count!=8 || restored.Battle!=null) throw new Exception("Save restoration lost roster order or revived an encounter.");
        if (restored.PartyFrameMask!=original.PartyFrameMask || restored.Gold!=original.Gold || restored.RandomSeed!=original.RandomSeed || restored.GeometryRegisters!=original.GeometryRegisters || !SameTravel(restored.WorldMap,original.WorldMap) || !restored.Variables.Words.SequenceEqual(original.Variables.Words)) throw new Exception("Save restoration lost campaign scalars or source words.");
        foreach (var member in restored.Roster.Active)
        {
            if (!ReferenceEquals(member,restored.Roster.Get(member.Id))) throw new Exception("The restored active roster has a shadow record.");
        }
        for (int id=0;id<11;id++)
        {
            var before=original.Roster.Get(id); var after=restored.Roster.Get(id);
            foreach (var field in typeof(CharacterState).GetFields(BindingFlags.Public|BindingFlags.Instance)) if (!Equals(field.GetValue(before),field.GetValue(after))) throw new Exception("Save omitted persistent character field: "+field.Name);
            foreach (var property in typeof(CharacterState).GetProperties(BindingFlags.Public|BindingFlags.Instance))
            {
                if (property.PropertyType==typeof(int[]))
                {
                    if (!((int[])property.GetValue(before)!).AsSpan().SequenceEqual((int[])property.GetValue(after)!)) throw new Exception("Save omitted persistent character bank: "+property.Name);
                }
                else if (property.PropertyType!=typeof(GearState) && !Equals(property.GetValue(before),property.GetValue(after))) throw new Exception("Save omitted persistent character property: "+property.Name);
            }
            foreach (var field in typeof(GearState).GetFields(BindingFlags.Public|BindingFlags.Instance)) if (!Equals(field.GetValue(before.Gear),field.GetValue(after.Gear))) throw new Exception("Save omitted persistent Gear field: "+field.Name);
            foreach(var property in typeof(GearState).GetProperties(BindingFlags.Public|BindingFlags.Instance))if(property.PropertyType==typeof(int) && !Equals(property.GetValue(before.Gear),property.GetValue(after.Gear)))throw new Exception("Save omitted persistent Gear condition: "+property.Name);
        }
        for (int category=0;category<5;category++) for (int slot=0;slot<capacities[category];slot++)
        {
            var before=original.Inventory.Categories[category][slot]; var after=restored.Inventory.Categories[category][slot];
            if (before.Item!=after.Item || before.Quantity!=after.Quantity) throw new Exception("Save changed ordered inventory slots.");
        }
        var damaged=JsonNode.Parse(json.RootElement.GetRawText())!;
        damaged["active"]![1]=2;
        bool duplicateRejected=false; try { using var malformed=JsonDocument.Parse(damaged.ToJsonString()); XenoWorld.ReadSave(malformed.RootElement); } catch (ArgumentException) { duplicateRejected=true; }
        if (!duplicateRejected || original.Roster.Active[1].Id!=0 || original.Roster.Get(0).Hp!=7) throw new Exception("Invalid roster save changed the live campaign or accepted repeated membership.");
        if (!restored.AmmunitionCounters.AsSpan().SequenceEqual(original.AmmunitionCounters)) throw new Exception("Save restoration lost the ammunition counters.");
        var older=JsonNode.Parse(json.RootElement.GetRawText())!.AsObject(); older.Remove("world_map"); older.Remove("ammunition_counters");
        using (var olderSave=JsonDocument.Parse(older.ToJsonString())) if (XenoWorld.ReadSave(olderSave.RootElement).AmmunitionCounters.AsSpan().ContainsAnyExcept(100)) throw new Exception("A save without ammunition counters did not keep their New Game value.");
        using (var olderSave=JsonDocument.Parse(older.ToJsonString())) if (!SameTravel(XenoWorld.ReadSave(olderSave.RootElement).WorldMap,new())) throw new Exception("A save without world-map travel state did not start it cleared.");
        // Saves written before the cells were named carried them as two register arrays.
        older["script_registers"]=new JsonArray(0x5600,0xff00,0x3200,0x0400,0x6001); older["marker_registers"]=new JsonArray(11,12,13,14,15,16,17);
        using (var olderSave=JsonDocument.Parse(older.ToJsonString()))
        {
            var legacy=XenoWorld.ReadSave(olderSave.RootElement).WorldMap;
            if (legacy.YggdrasilX!=0x5600 || legacy.YggdrasilY!=0xff00 || legacy.YggdrasilZ!=0x3200 || legacy.YggdrasilHeading!=0x0400 || legacy.Flags!=0x6001 || legacy.YggdrasilType!=1 || !legacy.Aboard || !legacy.ArrivesAtSavedPosition
                || legacy.ThamesX!=11 || legacy.ThamesZ!=12 || legacy.DriftX!=13 || legacy.DriftLowZ!=14 || legacy.DriftZ!=15 || legacy.DriftPlaced!=16 || legacy.DriftScriptMark!=17 || legacy.ThamesRoute!=0 || legacy.ThamesPlaced!=0 || legacy.DriftLowX!=0) throw new Exception("An older save's register arrays did not reach the named world-map cells.");
        }
        damaged=JsonNode.Parse(older.ToJsonString())!; damaged["script_registers"]=new JsonArray(1,2,3);
        bool registersRejected=false; try { using var malformed=JsonDocument.Parse(damaged.ToJsonString()); XenoWorld.ReadSave(malformed.RootElement); } catch (ArgumentException) { registersRejected=true; }
        if (!registersRejected) throw new Exception("A save with the wrong script register count was accepted.");
        damaged=JsonNode.Parse(json.RootElement.GetRawText())!; damaged["world_map"]!["drift"]=new JsonArray(1,2,3);
        registersRejected=false; try { using var malformed=JsonDocument.Parse(damaged.ToJsonString()); XenoWorld.ReadSave(malformed.RootElement); } catch (ArgumentException) { registersRejected=true; }
        if (!registersRejected) throw new Exception("A save with the wrong world-map word count was accepted.");
        damaged=JsonNode.Parse(json.RootElement.GetRawText())!; damaged["script_registers"]=new JsonArray(1,2,3,4,5);
        registersRejected=false; try { using var malformed=JsonDocument.Parse(damaged.ToJsonString()); XenoWorld.ReadSave(malformed.RootElement); } catch (ArgumentException) { registersRejected=true; }
        if (!registersRejected) throw new Exception("A save naming its world-map travel state twice was accepted.");
        damaged=JsonNode.Parse(json.RootElement.GetRawText())!; damaged["inventory"]![0]![1]=new JsonArray(61,4);
        bool inventoryRejected=false; try { using var malformed=JsonDocument.Parse(damaged.ToJsonString()); XenoWorld.ReadSave(malformed.RootElement); } catch (ArgumentException) { inventoryRejected=true; }
        if (!inventoryRejected || original.Inventory.Quantity(61)!=3) throw new Exception("A duplicate saved stack was accepted or changed the live inventory.");
        using (var checkpointSource=JsonDocument.Parse("""{"position":[1.25,2.5,-3.75],"layer":0,"heading":1.234,"camera_sector":2.75}"""))
        using (var program=JsonDocument.Parse("""{"source":{"variable_signed":{}},"world":{"vars":{},"entities":{},"checkpoint":{"pending":false,"position":{"x":0,"y":0,"z":0},"layer":0,"heading":0,"camera_sector":0}}}"""))
        {
            var checkpoint=FieldCheckpointState.ReadSave(checkpointSource.RootElement);
            var bindings=new XenoFieldBindings<int>(program.RootElement,checkpoint:checkpoint);
            if (!ReferenceEquals(bindings.Field.Checkpoint,checkpoint) || !checkpoint.Pending || checkpoint.Heading!=1.234 || checkpoint.CameraSector!=2.75) throw new Exception("The restored pose was copied into another owner or truncated to integer angles.");
        }
        var battle=restored.BeginBattle();
        if (!ReferenceEquals(battle[1].Character,restored.Roster.Get(0))) throw new Exception("A restored encounter did not refer to the active roster.");
        bool encounterRejected=false; try { using var stream=new MemoryStream(); using var writer=new Utf8JsonWriter(stream); restored.WriteSave(writer); } catch (InvalidOperationException) { encounterRejected=true; }
        if (!encounterRejected) throw new Exception("An in-progress encounter was serialized as persistent campaign state.");
        restored.EndBattle();
        Console.WriteLine("XENO_TYPED_SAVE_PASS characters=11 all_public_fields=1 status=1 gear=1 equipment=1 learning=1 ordered_inventory=1 source_words=1 world_map_travel=1 legacy_registers=1 active_order=1 canonical_restored_encounter=1 malformed_preserves_live_state=1 no_save_dto=1");
    }
}
