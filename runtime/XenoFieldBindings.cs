using System;
using System.Globalization;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno;

/// <summary>Binds imported field references to the campaign's actual records while the program loads.</summary>
public partial class XenoFieldBindings<TPresentation> : FlowStateSchema<XenoWorld, TPresentation> where TPresentation : struct
{
    public XenoFieldState Field { get; }
    public XenoFieldBindings(JsonElement program, Action<XenoWorld, int>? changed = null,FieldCheckpointState? checkpoint=null) : this(program, new XenoFieldState(program,checkpoint), changed) { }
    private XenoFieldBindings(JsonElement program, XenoFieldState field, Action<XenoWorld, int>? changed) : base(changed ?? field.PublishChange)
    {
        Field = field; RegisterFieldState(program);
        RegisterCinematicState(program);RegisterEffectState(program);
        Action<XenoWorld,long>? clockWord=null;
        if (program.GetProperty("world").TryGetProperty("vars",out var authored)) foreach (var variable in authored.EnumerateObject())
        {
            int address = int.Parse(variable.Name, NumberStyles.None, CultureInfo.InvariantCulture);
            if ((uint)address >= ScriptVariables.ByteLength || (address & 1) != 0) throw new ArgumentException("Unaligned or out-of-range source variable.");
            bool signedWord = program.GetProperty("source").GetProperty("variable_signed").GetProperty(variable.Name).GetBoolean();
            if (address<0x400)
            {
                var write=Integer("vars/" + variable.Name, world => world.Variables.Read(address, signedWord), (world, value) => world.Variables.Write(address, value));
                if (address==10) clockWord=write;
                ReadOnlyInteger("unsigned_vars/" + variable.Name, world => world.Variables.Read(address, false));
            }
            else
            {
                var locals=field.Variables;
                Integer("vars/"+variable.Name,_=>locals.Read(address,signedWord),(_,value)=>locals.Write(address,value));
                ReadOnlyInteger("unsigned_vars/"+variable.Name,_=>locals.Read(address,false));
            }
            ReadDependency("unsigned_vars/" + variable.Name, "vars/" + variable.Name);
        }
        // The retail field loop (80078acc) steps the clock once per frame; battles and the world map
        // run other overlays. A program that never names variable 10 has no observer to notify.
        var origin=program.GetProperty("source");
        bool fieldLoop=origin.TryGetProperty("field",out _) && !origin.TryGetProperty("battle",out _) && !origin.TryGetProperty("worldmap",out _);
        AdvanceClock=world=>
        {
            if (!fieldLoop || !world.StepClock(out int word)) return;
            if (clockWord!=null) clockWord(world,word); else world.Variables.Write(10,word);
        };
        Integer("random_seed", static world => world.RandomSeed, static (world, value) => world.RandomSeed = unchecked((uint)value));
        Integer("gold", static world => world.Gold, static (world, value) => { if (value is < 0 or > uint.MaxValue) throw new InvalidOperationException("Gold exceeds its source range."); world.Gold = (uint)value; });
        IntegerSequence("inventory", static world => world.Inventory.Categories.Length * 256, static (world, encoded) => world.Inventory.Quantity(encoded), static (world, encoded, value) => world.Inventory.SetQuantity(encoded, value));
        if (program.GetProperty("world").TryGetProperty("inventory_slots", out var inventorySlots))
            foreach (var category in inventorySlots.EnumerateObject())
            {
                int id = int.Parse(category.Name, CultureInfo.InvariantCulture); string address = "inventory_slots/" + category.Name;
                IntegerSequence(address, world => world.Inventory.Categories[id].Length, (world, index) => world.Inventory.Slot(id, index), (world, index, value) => world.Inventory.SetSlot(id, index, checked((int)value)));
                ReadDependency("inventory", address);
            }
        if (program.GetProperty("world").TryGetProperty("inventory", out var inventory))
            foreach (var entry in inventory.EnumerateObject()) IntegerElement("inventory/" + entry.Name, "inventory", int.Parse(entry.Name, CultureInfo.InvariantCulture));
        // Party slots 80062590..: the active roster records and, in her slot, the field guest (identity 11).
        IntegerSequence("party", static world => world.PartyCount, static (world, index) => world.PartyIdentity(index));
        IntegerMembership("party", static (world, id) => world.JoinParty(checked((int)id)), static (world, id) => world.LeaveParty(checked((int)id)));
        // The party organisation screen moves roster records outside a flow effect and then advances this revision.
        ReadDependency("party","party_revision");
        for (int slot = 0; slot < 3; slot++)
        {
            int selected = slot; string address = "party/" + slot;
            ReadOnlyInteger(address, world => world.PartyIdentity(selected));
            ReadDependency(address, "party");
            string mounted="party_state/"+slot+"/mounted";
            Boolean(mounted,world=>world.PartyRecord(selected) is { Mounted: true },
                (world,value)=>
                {
                    if (world.PartyRecord(selected) is { } member) member.Mounted=value;
                    else if (value && world.PartyIdentity(selected)==XenoWorld.FieldGuest) throw new InvalidOperationException("The field guest has no Gear to mount.");
                });
            ReadDependency(mounted,"party");
        }
        // Recruited bits [8005a39c]+0x1d30: the eleven roster records and bit 11, the field guest.
        IntegerSequence("available_party", static world =>
        {
            int count = world.GuestRecruited ? 1 : 0; var active = world.Roster.Active; var inactive = world.Roster.Inactive;
            for (int index = 0; index < active.Count; index++) if (active[index].Available) count++;
            for (int index = 0; index < inactive.Count; index++) if (inactive[index].Available) count++; return count;
        }, static (world, index) =>
        {
            for (int id = 0; id < 11; id++) if (world.Roster.TryGet(id, out var member) && member.Available && index-- == 0) return id;
            if (world.GuestRecruited && index == 0) return XenoWorld.FieldGuest;
            throw new ArgumentOutOfRangeException(nameof(index));
        });
        IntegerMembership("available_party", static (world, id) =>
        {
            if (id == XenoWorld.FieldGuest) { bool joined = !world.GuestRecruited; world.GuestRecruited = true; return joined; }
            var member = world.Roster.Get(checked((int)id)); bool changed = !member.Available; member.Available = true; return changed;
        }, static (world, id) =>
        {
            if (id == XenoWorld.FieldGuest) { bool left = world.GuestRecruited; world.GuestRecruited = false; return left; }
            var member = world.Roster.Get(checked((int)id)); bool changed = member.Available; member.Available = false; return changed;
        });
        if (program.GetProperty("world").TryGetProperty("script_tables",out var scriptTables))
            foreach (var table in scriptTables.EnumerateObject())
            {
                // Constant original script data for opcode 49; bound once as an immutable typed sequence.
                var words=new ushort[table.Value.GetArrayLength()];int offset=0;foreach(var word in table.Value.EnumerateArray())words[offset++]=word.GetUInt16();
                IntegerSequence("script_tables/"+table.Name,_=>words.Length,(_,index)=>words[index]);
            }
        if (program.GetProperty("world").TryGetProperty("angle_table",out var angleTable))
        {
            // The owned executable's ratan2 octant, bound once as an immutable typed sequence.
            var octant=new short[angleTable.GetArrayLength()];int entry=0;foreach(var value in angleTable.EnumerateArray())octant[entry++]=value.GetInt16();
            IntegerSequence("angle_table",_=>octant.Length,(_,index)=>octant[index]);
        }
        if (program.GetProperty("world").TryGetProperty("assigned_gears",out var gearAssignments))
            foreach (var assignment in gearAssignments.EnumerateObject())
            {
                int id=int.Parse(assignment.Name,NumberStyles.None,CultureInfo.InvariantCulture);
                Integer("assigned_gears/"+assignment.Name,world=>world.Roster.Get(id).Gear.Id,(world,value)=>world.AssignGear(world.Roster.Get(id),checked((int)value)));
            }
        if (program.GetProperty("world").TryGetProperty("mounted",out var mountedCharacters))
            foreach (var mounted in mountedCharacters.EnumerateObject())
            {
                int id=int.Parse(mounted.Name,NumberStyles.None,CultureInfo.InvariantCulture);
                Boolean("mounted/"+mounted.Name,world=>world.Roster.Get(id).Mounted,(world,value)=>world.Roster.Get(id).Mounted=value);
            }
        if (program.GetProperty("world").TryGetProperty("character_stats", out var characters))
            foreach (var entry in characters.EnumerateObject())
            {
                int id = int.Parse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture);
                // All aliases resolve the roster at execution time. Party changes move records; these bindings never capture a stat copy.
                string prefix = "character_stats/" + entry.Name + "/";
                CharacterState.BindDiscFields(this,prefix,entry.Value,world=>world.Roster.Get(id));
            }
    }
    public Action<XenoWorld,bool> WriteMenuOpen { get; private set; } = null!;
    /// <summary>Advances the campaign's game clock by one field frame through the observed variable binding.</summary>
    public Action<XenoWorld> AdvanceClock { get; private set; } = null!;
    public Action<XenoWorld,long> WritePartyRevision { get; private set; } = null!;
    public Action<XenoWorld,int> InputButtons { get; private set; } = null!;
    public Action<XenoWorld> ClearInputEdges { get; private set; } = null!;

    public XenoWorld CreateCampaign(JsonElement program)
    {
        var source = program.GetProperty("world"); var world = new XenoWorld();
        if(source.TryGetProperty("ammunition_counters",out var counters))
        {
            if(counters.GetArrayLength()!=world.AmmunitionCounters.Length)throw new ArgumentException("Invalid original ammunition counter count.");
            int counter=0;foreach(var value in counters.EnumerateArray())world.AmmunitionCounters[counter++]=value.GetByte();
        }
        if(source.TryGetProperty("party_frame_mask",out var frameMask))world.PartyFrameMask=frameMask.GetUInt32();
        foreach (var character in source.GetProperty("character_stats").EnumerateObject())
        {
            int id = int.Parse(character.Name, NumberStyles.None, CultureInfo.InvariantCulture);
            world.Roster.AddInactive(new(id));
            foreach (var stat in character.Value.EnumerateObject()) LoadValue(world, "character_stats/" + character.Name + "/" + stat.Name, stat.Value);
        }
        foreach (var member in source.GetProperty("available_party").EnumerateArray())
            if (member.GetInt32() == XenoWorld.FieldGuest) world.GuestRecruited = true; else world.Roster.Get(member.GetInt32()).Available = true;
        foreach (var assignment in source.GetProperty("assigned_gears").EnumerateObject()) world.AssignGear(world.Roster.Get(int.Parse(assignment.Name, CultureInfo.InvariantCulture)), assignment.Value.GetInt32());
        foreach (var mounted in source.GetProperty("mounted").EnumerateObject()) world.Roster.Get(int.Parse(mounted.Name, CultureInfo.InvariantCulture)).Mounted = mounted.Value.GetBoolean();
        // The ordered party slots; identity 11 is the field guest's slot, not a roster record.
        var party = source.GetProperty("party"); Span<int> active = stackalloc int[3]; int index = 0, guest = -1;
        if (party.GetArrayLength() > 3) throw new ArgumentException("The party exceeds its three slots.");
        foreach (var member in party.EnumerateArray())
            if (member.GetInt32() != XenoWorld.FieldGuest) active[index++] = member.GetInt32();
            else if (guest >= 0) throw new ArgumentException("A party cannot contain the field guest twice."); else guest = index;
        world.Roster.SetActive(active[..index]); world.RestoreGuest(world.GuestRecruited, guest);
        LoadValue(world, "gold", source.GetProperty("gold")); LoadValue(world, "random_seed", source.GetProperty("random_seed"));
        foreach (var variable in source.GetProperty("vars").EnumerateObject()) LoadValue(world, "vars/" + variable.Name, variable.Value);
        var categories = source.GetProperty("inventory_slots"); int count = 0;
        foreach (var category in categories.EnumerateObject()) count = Math.Max(count, int.Parse(category.Name, CultureInfo.InvariantCulture) + 1);
        if (count is < 1 or > 5) throw new ArgumentException("Invalid original inventory category count.");
        world.Inventory.Categories = new ItemStack[count][];
        foreach (var category in categories.EnumerateObject())
        {
            int number = int.Parse(category.Name, CultureInfo.InvariantCulture); var bank = new ItemStack[category.Value.GetArrayLength()]; world.Inventory.Categories[number] = bank;
            if (bank.Length > 256) throw new ArgumentException("Invalid original inventory capacity.");
            index = 0;
            foreach (var item in category.Value.EnumerateArray())
            {
                int encoded = item.GetInt32();
                if (encoded != -1)
                {
                    if (encoded < 0 || encoded / 256 != number || (encoded & 255) == 0) throw new ArgumentException("Inventory item is in the wrong original category.");
                    int quantity = source.GetProperty("inventory").GetProperty(encoded.ToString(CultureInfo.InvariantCulture)).GetInt32();
                    if (quantity is < 0 or > 99) throw new ArgumentException("Invalid original item quantity.");
                    bank[index] = new() { Item = encoded & 255, Quantity = quantity };
                }
                index++;
            }
        }
        foreach (var bank in world.Inventory.Categories) if (bank == null) throw new ArgumentException("Inventory categories are not contiguous.");
        return world;
    }

}
