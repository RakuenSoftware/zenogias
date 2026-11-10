using System;
using System.Text.Json;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>Formation flag 10h (loader 801e5384): party slot 0 beside two encounter-local guest Gears.</summary>
internal static class EscortContracts
{
    public static void Run()
    {
        var world=new XenoWorld();
        var bart=new CharacterState(3) { Hp=300, MaxHp=300, Available=true };bart.Gear.Id=4;bart.Gear.Hp=bart.Gear.MaxHp=2000;
        var masked=new CharacterState(0) { Hp=200, MaxHp=200, Available=true };
        var guestTemplate=new CharacterState(10) { Hp=900, MaxHp=900, Hit=14, Evade=10, Attack=18, Level=1 };guestTemplate.Gear.Id=18;guestTemplate.Gear.Hp=guestTemplate.Gear.MaxHp=777;
        world.Roster.AddInactive(bart);world.Roster.AddInactive(masked);world.Roster.AddInactive(guestTemplate);world.Roster.SetActive(new[] { 3, 0 });
        // Bart is masked out of the frame: the packed party would field Fei alone, the escort fields party slot 0 anyway.
        world.PartyFrameMask=1u<<0;
        var battle=world.BeginBattle();
        if (!ReferenceEquals(battle[0].Character,masked)) throw new Exception("The packed party fixture is wrong.");
        using var record=JsonDocument.Parse("""{"gear_hp":1500,"gear_max_hp":1500,"gear_fuel":1000,"gear_max_fuel":1000,"gear_armour":40,"gear_frame_id":156}""");
        var first=CharacterState.EscortGuest(guestTemplate,0x11,record.RootElement);var second=CharacterState.EscortGuest(guestTemplate,0x11,record.RootElement);
        battle.FieldEscort(world,first,second);
        if (!ReferenceEquals(battle[0].Character,bart) || !battle[0].Mounted || battle[0].Guest || masked.InEncounter) throw new Exception("The escort did not field party slot 0 mounted, or kept the packed member in the encounter.");
        for (int slot=1;slot<3;slot++)
        {
            var guest=battle[slot];
            if (!guest.Guest || !guest.Mounted || guest.Character.Id!=10 || guest.Character.Gear.Id!=0x11 || guest.Hp!=1500 || guest.Character.Gear.Armour!=40 || guest.Character.Gear.FrameId!=156 || guest.Character.Attack!=18) throw new Exception("A guest Gear does not hold character 10's record in Gear 11h.");
            if (ReferenceEquals(guest.Character,guestTemplate) || System.Linq.Enumerable.Contains(world.Roster.Active,guest.Character)) throw new Exception("A guest Gear is a roster record.");
        }
        if (ReferenceEquals(first,second)) throw new Exception("The two guests share one record.");
        first.Gear.Hp=10;
        if (second.Gear.Hp!=1500 || guestTemplate.Gear.Hp!=777 || guestTemplate.Gear.Id!=18 || guestTemplate.InEncounter) throw new Exception("Guest damage reached another record.");
        bool rejected=false;try { battle[1].BindParty(3); } catch (InvalidOperationException) { rejected=true; }
        if (!rejected) throw new Exception("A guest slot accepted a roster member.");
        world.EndBattle();
        if (bart.InEncounter || first.InEncounter) throw new Exception("The escort encounter did not retire its fighters.");
        Console.WriteLine("XENO_ESCORT_CONTRACTS_PASS party_slot0=1 guests=2 encounter_local=1");
    }
}
