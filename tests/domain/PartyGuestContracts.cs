using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno.Tests.Domain;

/// <summary>
/// Party identity 11 (Margie) is a field guest: a party slot and a recruited bit, never a character record.
/// Retail: fe 18 8008bdd8, slot search 8009fa00, battle setup 801e5384, party menus 801c6b54/801c55f0/801cb038.
/// </summary>
internal static class PartyGuestContracts
{
    private sealed class Completions : IFlowControl<XenoWorld>
    {
        public int Completed;
        public long Tick => 0;
        public void Invalidate(int slot) { }
        public void Changed(int slot) { }
        public int Signal(int signal) => 0;
        public bool Complete(in PresentationReceipt receipt) { Completed++;return true; }
        public bool Complete<TResult>(in PresentationReceipt receipt,in TResult result,FlowResultEffect<XenoWorld,TResult> apply) where TResult : struct => throw new InvalidOperationException("Menus complete without a result.");
    }
    private static XenoWorld World(out CharacterState[] members)
    {
        var world=new XenoWorld();members=new CharacterState[11];
        for(int id=0;id<11;id++){members[id]=new CharacterState(id) {Available=id is 0 or 2 or 3,Hp=100+id,MaxHp=200};world.Roster.AddInactive(members[id]);}
        world.Roster.SetActive(new[]{0,3});foreach(var fielded in world.Roster.Active)fielded.Available=true;return world;
    }
    private static bool Slots(XenoWorld world,int first,int second,int third) => world.PartyIdentity(0)==first && world.PartyIdentity(1)==second && world.PartyIdentity(2)==third;

    public static void Run()
    {
        int assertions=0;void Check(bool condition,string message){if(!condition)throw new Exception(message);assertions++;}
        long bytes;
        // The converted instructions: fe 18 0b / fe 19 0b / ba,bb 0b / b9 0b / 16 0b over the party owner.
        {
            var world=World(out var members);
            Action<XenoWorld> join,leave,joinCitan,leaveBart,recruit,dismiss,mount;Predicate<XenoWorld> present,full,recruited,leaderFei,secondBart,thirdGuest,mounted;
            using(var source=JsonDocument.Parse("""{"world":{"vars":{},"character_stats":{}},"source":{"variable_signed":{}}}"""))
            using(var operations=JsonDocument.Parse("""[{"op":"array_add","path":["party"],"value":11,"unique":true,"maximum_count":3},{"op":"array_remove","path":["party"],"value":11},{"op":"array_add","path":["party"],"value":2,"unique":true,"maximum_count":3},{"op":"array_remove","path":["party"],"value":3},{"op":"array_add","path":["available_party"],"value":11,"unique":true},{"op":"array_remove","path":["available_party"],"value":11},{"path":["party"],"op":"contains","value":11},{"path":["party"],"op":"size_gte","value":3},{"path":["available_party"],"op":"contains","value":11},{"op":"set","path":["party_state","2","mounted"],"value":true},{"path":["party","0"],"value":0},{"path":["party","1"],"value":3},{"path":["party","2"],"value":11},{"path":["party_state","2","mounted"],"value":true}]"""))
            {
                var bindings=new XenoFieldBindings<int>(source.RootElement);var list=operations.RootElement;
                join=bindings.BindEffect(list[0]);leave=bindings.BindEffect(list[1]);joinCitan=bindings.BindEffect(list[2]);leaveBart=bindings.BindEffect(list[3]);
                recruit=bindings.BindEffect(list[4]);dismiss=bindings.BindEffect(list[5]);present=bindings.BindCondition(list[6]);full=bindings.BindCondition(list[7]);recruited=bindings.BindCondition(list[8]);mount=bindings.BindEffect(list[9]);
                leaderFei=bindings.BindCondition(list[10]);secondBart=bindings.BindCondition(list[11]);thirdGuest=bindings.BindCondition(list[12]);mounted=bindings.BindCondition(list[13]);bindings.Seal();
            }
            Check(!present(world) && !recruited(world) && world.GuestSlot==-1 && Slots(world,0,3,255),"A new campaign already holds the field guest.");
            // 8008bdd8: the first free slot takes her identity; the recruited bit follows (8008b978).
            join(world);recruit(world);
            Check(present(world) && recruited(world) && full(world) && world.GuestSlot==2 && world.PartyCount==3 && Slots(world,0,3,11),"The guest did not take the free party slot.");
            Check(leaderFei(world) && secondBart(world) && thirdGuest(world) && world.PartySlot(11)==2 && world.PartySlot(3)==1 && world.PartySlot(255)==-1,"The party slot words do not publish the guest's identity.");
            // She is membership only: eleven records, none of them hers, and the active bank is unchanged.
            Check(world.Roster.Active.Count==2 && world.Roster.Inactive.Count==9 && !world.Roster.TryGet(11,out _) && world.PartyRecord(2)==null && ReferenceEquals(world.PartyRecord(1),members[3]),"The guest received a roster record or displaced one.");
            // 8008bdd8 with no free slot: a roster character only gets its recruited bit; the party is unchanged.
            joinCitan(world);join(world);
            Check(world.Roster.Active.Count==2 && Slots(world,0,3,11),"A full party with the guest admitted another member.");
            // Her slot has no mounted byte to set (+0x22b1 is cleared on placement) and no Gear record behind it.
            bool refused=false;try{mount(world);}catch(InvalidOperationException){refused=true;}
            Check(refused && !mounted(world),"The guest's slot accepted a mounted state.");
            // fe 19: later slots close up, as they do for roster members; a new member joins behind her.
            leaveBart(world);
            Check(world.GuestSlot==1 && Slots(world,0,11,255) && !full(world) && ReferenceEquals(world.Roster.Get(3),members[3]),"Removing a member ahead of the guest did not close the slots up.");
            members[2].Mounted=true;joinCitan(world);
            Check(Slots(world,0,11,2) && world.GuestSlot==1 && ReferenceEquals(world.PartyRecord(2),members[2]) && !members[2].Mounted && world.PartyRecord(1)==null,"A member joining behind the guest took the wrong slot.");
            // 801e5384: battle admits a slot only inside (recruited & frame & 0x7ff): never identity 11. The next member closes up.
            var battle=world.BeginBattle();
            Check(ReferenceEquals(battle[0].Character,members[0]) && ReferenceEquals(battle[1].Character,members[2]) && !battle[2].Filled && ReferenceEquals(world.BattlePartyMember(1),members[2]) && world.BattlePartyMember(2)==null,"The field guest entered the battle party or left a gap in it.");
            bool locked=false;try{leave(world);}catch(InvalidOperationException){locked=true;}
            Check(locked && world.GuestSlot==1,"The party changed during an encounter.");
            world.EndBattle();
            // Her frame bit (fe 3b 0b clears it) changes nothing: the readers keep bits 0..10.
            world.PartyFrameMask&=~(1u<<11);var masked=world.BeginBattle();Check(ReferenceEquals(masked[1].Character,members[2]) && !masked[2].Filled,"Frame bit 11 changed the battle party.");world.EndBattle();
            // fe 19 0b and bb 0b.
            leave(world);
            Check(!present(world) && recruited(world) && world.GuestSlot==-1 && Slots(world,0,2,255),"The guest's slot was not emptied.");
            dismiss(world);Check(!recruited(world) && !world.GuestRecruited,"Recruited bit 11 was not cleared.");
            for(int warm=0;warm<64;warm++){join(world);recruit(world);leave(world);dismiss(world);}
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int iteration=0;iteration<10000;iteration++){join(world);recruit(world);if(!thirdGuest(world))throw new Exception("The guest lost her slot.");leave(world);dismiss(world);}
            bytes=GC.GetAllocatedBytesForCurrentThread()-before;
            Check(bytes==0 && world.Roster.Active.Count==2 && world.Roster.Inactive.Count==9,"Guest membership allocates or rebuilds the roster: "+bytes);
        }
        // Party organisation (overlay 2598): her slot is listed empty and the screen's slots replace the party.
        {
            var world=World(out var members);world.JoinParty(XenoWorld.FieldGuest);world.GuestRecruited=true;world.LeaveParty(3);world.JoinParty(3);
            Check(Slots(world,0,11,3),"The fixture did not seat the guest between two members.");
            var names=new string[11];Array.Fill(names,"-");var state=new PartyOrganizationState(names);var flow=new Completions();var receipt=new PresentationReceipt(930,0,1);
            Check(state.Request(world,receipt) && state.Party.SequenceEqual(new[]{0,-1,3}) && state.Reserve[..2].SequenceEqual(new[]{2,-1}),"The guest was listed in the party or the reserve.");
            // 801cab48: her empty entry refuses an exchange.
            state.Move(1);Check(state.Confirm()==PartyOrganizationResult.Picked && state.Confirm()==PartyOrganizationResult.Refused && state.Back()==PartyOrganizationResult.Released,"The guest's slot was exchanged.");
            Check(state.Back()==PartyOrganizationResult.Leave && state.Finish(flow,receipt) && state.Changed && flow.Completed==1,"Leaving the screen did not report the party change.");
            Check(world.GuestSlot==-1 && world.GuestRecruited && Slots(world,0,3,255) && ReferenceEquals(world.Roster.Active[1],members[3]),"801cb038 did not write the screen's slots over the party.");
        }
        // Saves and installed campaigns carry her slot and recruited bit and still exactly eleven records.
        {
            var world=World(out _);world.Inventory.Categories=new ItemStack[5][];int[] capacities=[150,100,200,100,150];
            for(int category=0;category<5;category++)world.Inventory.Categories[category]=new ItemStack[capacities[category]];
            world.JoinParty(XenoWorld.FieldGuest);world.GuestRecruited=true;world.LeaveParty(3);world.JoinParty(2);
            using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream))world.WriteSave(writer);
            using var saved=JsonDocument.Parse(stream.GetBuffer().AsMemory(0,(int)stream.Length));
            Check(saved.RootElement.GetProperty("characters").GetArrayLength()==11 && saved.RootElement.GetProperty("active").GetArrayLength()==2,"The save wrote a record or an active entry for the guest.");
            var restored=XenoWorld.ReadSave(saved.RootElement);
            Check(restored.GuestRecruited && restored.GuestSlot==1 && Slots(restored,0,11,2) && restored.Roster.Active.Count==2 && restored.Roster.Inactive.Count==9,"The save lost the guest's slot.");
            // A save from before the guest existed has none.
            using var legacyStream=new MemoryStream();
            using(var writer=new Utf8JsonWriter(legacyStream))
            {
                writer.WriteStartObject();foreach(var property in saved.RootElement.EnumerateObject())if(property.Name!="guest")property.WriteTo(writer);writer.WriteEndObject();
            }
            using var legacy=JsonDocument.Parse(legacyStream.GetBuffer().AsMemory(0,(int)legacyStream.Length));var earlier=XenoWorld.ReadSave(legacy.RootElement);
            Check(!earlier.GuestRecruited && earlier.GuestSlot==-1 && Slots(earlier,0,2,255),"A save without the guest gained one.");
            // A guest slot that the saved party cannot hold is rejected, not repaired.
            bool rejected=false;try{earlier.RestoreGuest(true,3);}catch(ArgumentException){rejected=true;}
            Check(rejected,"An impossible guest slot was accepted.");
            using var program=JsonDocument.Parse("""{"world":{"vars":{},"character_stats":{"0":{},"3":{}},"available_party":[0,3,11],"assigned_gears":{},"mounted":{},"party":[0,11,3],"gold":0,"random_seed":0,"inventory":{},"inventory_slots":{"0":[],"1":[],"2":[],"3":[],"4":[]}},"source":{"variable_signed":{}}}""");
            var installed=new XenoFieldBindings<int>(program.RootElement).CreateCampaign(program.RootElement);
            Check(installed.GuestRecruited && Slots(installed,0,11,3) && installed.Roster.Active.Count==2 && installed.Roster.Inactive.Count==0,"An installed party with the guest created a record for her.");
        }
        Console.WriteLine($"XENO_PARTY_GUEST_PASS assertions={assertions} runtime_bytes={bytes} roster_records=11 guest_record=0 battle_slots_closed_up=1 organisation_drops_guest=1 save_round_trip=1");
    }
}
