using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno.Tests.Domain;

/// <summary>Field menu-disabled state, party organisation (menu request 1) and name entry (menu request 3) over the campaign records.</summary>
internal static class FieldMenuContracts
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
    private static readonly string[] Names=["Fei","Elly","Citan","Bart","Billy","Rico","Emeralda","Chu-Chu","Maria","Citan","Emeralda"];
    private static XenoWorld World(out CharacterState[] members)
    {
        var world=new XenoWorld();members=new CharacterState[11];
        for(int id=0;id<11;id++){members[id]=new CharacterState(id) {Available=id is 0 or 1 or 2 or 3 or 7,Hp=100+id,MaxHp=200};world.Roster.AddInactive(members[id]);}
        world.Roster.SetActive(new[]{0,2,3});foreach(var fielded in world.Roster.Active)fielded.Available=true;members[0].PartyLocked=true;return world;
    }
    private static void Require(bool condition,string message) { if(!condition)throw new Exception(message); }
    public static void Run()
    {
        int assertions=0;void Check(bool condition,string message){Require(condition,message);assertions++;}
        var flow=new Completions();
        // Party organisation.
        {
            var world=World(out var members);var state=new PartyOrganizationState(Names);var receipt=new PresentationReceipt(910,0,1);
            Check(!new PartyOrganizationState().Request(world,receipt),"A field without installed names accepted party organisation.");
            Check(state.Request(world,receipt) && !state.Request(world,new PresentationReceipt(910,0,2)),"Party organisation did not own exactly one invocation.");
            Check(state.Party.SequenceEqual(new[]{0,2,3}) && state.Reserve[..3].SequenceEqual(new[]{1,7,-1}) && state.Reserve.Length==11,"The party and reserve lists differ from 801c559c/801c9908.");
            Check(state.Name(7)=="Chu-Chu","The reserve does not use the installed name.");
            // 801caf30/801caf74: the party column wraps, the reserve rows clamp.
            state.Move(-1);Check(state.Row==2,"Up from the leader did not wrap to the third slot.");state.Move(1);Check(state.Row==0,"Down from the third slot did not wrap.");
            Check(state.Select(PartySide.Reserve) && state.Row==0 && !state.Select(PartySide.Reserve),"The cursor did not change column once.");
            for(int step=0;step<9;step++)state.Move(1);Check(state.Row==5,"The reserve cursor left its six rows.");
            for(int step=0;step<9;step++)state.Move(-1);Check(state.Row==0,"The reserve cursor passed its first row.");
            // 801cae88: pick in the reserve, the cursor moves to the party; the locked leader refuses.
            Check(state.Confirm()==PartyOrganizationResult.Picked && state.Side==PartySide.Party && state.Row==0 && state.Picked && !state.Select(PartySide.Reserve),"Picking did not move to the other column or allowed a column change.");
            Check(state.Confirm()==PartyOrganizationResult.Refused && state.Picked && state.Party[0]==0,"A locked member was exchanged.");
            state.Move(1);Check(state.Confirm()==PartyOrganizationResult.Swapped && !state.Picked && state.Party.SequenceEqual(new[]{0,1,3}) && state.Reserve[0]==2,"The exchange did not swap one slot with one reserve entry.");
            // An empty reserve row refuses; cancel releases the pick before it leaves.
            Check(state.Confirm()==PartyOrganizationResult.Picked && state.Side==PartySide.Reserve,"A party pick did not move to the reserve.");
            state.Move(1);state.Move(1);Check(state.Confirm()==PartyOrganizationResult.Refused,"An empty reserve row was exchanged.");
            Check(state.Back()==PartyOrganizationResult.Released && !state.Picked && state.Back()==PartyOrganizationResult.Leave,"Cancel did not release the pick before leaving.");
            Check(world.Roster.Active[1].Id==2,"The roster moved before the screen closed.");
            members[1].Mounted=true;members[3].Mounted=true;
            Check(!state.Finish(flow,new PresentationReceipt(910,0,9)) && state.Finish(flow,receipt) && flow.Completed==1 && !state.IsOpen && state.Changed,"The screen did not complete its own invocation once.");
            Check(world.Roster.Active.Count==3 && ReferenceEquals(world.Roster.Active[0],members[0]) && ReferenceEquals(world.Roster.Active[1],members[1]) && ReferenceEquals(world.Roster.Active[2],members[3]) && ReferenceEquals(world.Roster.Get(2),members[2]),"Party organisation replaced or reordered a canonical record.");
            Check(!members[1].Mounted && members[3].Mounted && world.Roster.Inactive.Count==8,"A new member arrived mounted or a staying member changed.");
            // 801c559c: a member outside the frame mask is not listed and leaves; the slots pack toward the leader (801c9748).
            world.PartyFrameMask&=~(1u<<1);var again=new PresentationReceipt(910,0,3);
            Check(state.Request(world,again) && state.Party.SequenceEqual(new[]{0,-1,3}) && state.Reserve[..3].SequenceEqual(new[]{2,7,-1}),"An unlisted member kept a party slot.");
            Check(state.Back()==PartyOrganizationResult.Leave && state.Finish(flow,again) && state.Changed && world.Roster.Active.Count==2 && world.Roster.Active[1].Id==3,"Leaving did not pack the party.");
            var unchanged=new PresentationReceipt(910,0,4);Check(state.Request(world,unchanged) && state.Finish(flow,unchanged) && !state.Changed,"An untouched party reported a change.");
            var cancelled=new PresentationReceipt(910,0,5);Check(state.Request(world,cancelled) && !state.Cancel(unchanged) && state.Cancel(cancelled) && !state.IsOpen && flow.Completed==3,"A stale receipt cancelled the screen.");
            world.BeginBattle();Check(!state.Request(world,new PresentationReceipt(910,0,6)),"Party organisation opened during an encounter.");world.EndBattle();
            foreach(var member in members)member.Available=false;Check(!state.Request(world,new PresentationReceipt(910,0,7)),"Party organisation accepted an empty party.");
        }
        // Name entry.
        {
            using var catalog=JsonDocument.Parse("""{"Names":["Fei","Elly","Citan","Bart","Billy","Rico","Emeralda","Chu-Chu","Maria","Citan","Emeralda","Weltall","Weltall-2","Vierge","Heimdal","Brigandier","Renmazuo","Stier","Chu-chu","Seibzehn","Crescens","Regurus","Fenrir","Andvari","Renmazuo","Stier","Xenogears","Heimdal","BARTHOS","Yggdra",""],"Entries":[{"Index":7,"Slots":[7,18],"MaxLength":9,"Default":"Chu-Chu"},{"Index":19,"Slots":[19],"MaxLength":10,"Default":"Seibzehn"}]}""");
            var world=World(out _);var state=new NameEntryState(catalog.RootElement);var receipt=new PresentationReceipt(920,0,1);
            Check(state.Installed(7) && state.Installed(19) && !state.Installed(0) && !state.Request(world,receipt,0),"An uninstalled name slot opened.");
            Check(state.Request(world,receipt,7) && state.Text.SequenceEqual("Chu-Chu") && state.Target.MaxLength==9,"Name entry did not start from the installed name.");
            // Confirming at once keeps the default and writes both listed slots (801cbbc8).
            Check(state.Enter()==NameEntryResult.Entered && world.Names.Entered(7)=="Chu-Chu" && world.Names.Entered(18)=="Chu-Chu" && world.Names.Entered(8)==null && state.Finish(flow,receipt) && !state.IsOpen,"Confirming did not keep the default name in its slots.");
            var second=new PresentationReceipt(920,0,2);Check(state.Request(world,second,19) && state.Text.SequenceEqual("Seibzehn"),"A Gear slot did not open.");
            while(state.Length>0)state.Erase();
            Check(state.Erase()==NameEntryResult.None && state.Enter()==NameEntryResult.Empty && world.Names.Entered(19)==null,"An empty name was entered.");
            Check(state.Type('-')==NameEntryResult.Invalid && state.Type(' ')==NameEntryResult.Typed && state.Enter()==NameEntryResult.Empty,"A blank name was entered.");
            state.Erase();foreach(char glyph in "Gear 2    ")Check(state.Type(glyph)==NameEntryResult.Typed,"A glyph inside the Gear limit was refused.");
            Check(state.Type('x')==NameEntryResult.Full && state.Length==10,"A Gear name exceeded ten glyphs.");
            Check(state.Enter()==NameEntryResult.Entered && world.Names.Entered(19)=="Gear 2" && state.Name(world,19)=="Gear 2" && state.Name(world,13)=="Vierge" && state.Finish(flow,second),"Trailing blanks were kept or the slot was not written.");
            var third=new PresentationReceipt(920,0,3);Check(state.Request(world,third,19) && state.Text.SequenceEqual("Gear 2") && state.Reset()==NameEntryResult.Typed && state.Text.SequenceEqual("Seibzehn") && state.Cancel(third),"Re-entry did not start from the entered name or restore the default.");
            var fourth=new PresentationReceipt(920,0,4);state.Request(world,fourth,7);while(state.Length>0)state.Erase();foreach(char glyph in "ABCDEFGHI")state.Type(glyph);
            Check(state.Type('J')==NameEntryResult.Full && state.Enter()==NameEntryResult.Entered && world.Names.Entered(18)=="ABCDEFGHI","A character name exceeded nine glyphs.");state.Finish(flow,fourth);
            // The save boundary keeps entered names and leaves untouched slots on their installed names.
            int[] capacities=[150,100,200,100,150];world.Inventory.Categories=new ItemStack[5][];
            for(int category=0;category<5;category++)world.Inventory.Categories[category]=new ItemStack[capacities[category]];
            using var memory=new MemoryStream();using(var writer=new Utf8JsonWriter(memory))world.WriteSave(writer);
            using var saved=JsonDocument.Parse(memory.ToArray());var restored=XenoWorld.ReadSave(saved.RootElement);
            Check(restored.Names.Entered(7)=="ABCDEFGHI" && restored.Names.Entered(19)=="Gear 2" && restored.Names.Entered(0)==null && restored.Names.Resolve(0,"Fei")=="Fei","Entered names did not survive the save boundary.");
        }
        // Typed field state behind fe 4f/50/56 and the party revision.
        {
            using var program=JsonDocument.Parse("""{"source":{"variable_signed":{"2":true}},"world":{"vars":{"2":0},"entities":{},"party_organization":{"Names":["Fei","Elly","Citan","Bart","Billy","Rico","Emeralda","Chu-Chu","Maria","Citan","Emeralda"]}}}""");
            int notified=0;var bindings=new XenoFieldBindings<int>(program.RootElement,(_,_)=>notified++);var field=bindings.Field;var world=World(out _);
            Check(!field.MenuDisabled && !field.CompassHidden && field.SavedEntry==-1 && field.PartyOrganization.Installed && field.NameEntry==null,"Field entry does not start with the menu and compass enabled.");
            using var effects=JsonDocument.Parse("""[{"op":"set","path":["menu_disabled"],"value":true},{"op":"set","path":["menu_disabled"],"value":false},{"op":"set","path":["saved_entry"],"value":3},{"op":"set","path":["vars","2"],"value":3}]""");
            bindings.BindEffect(effects.RootElement[0])(world);Check(field.MenuDisabled,"fe 50 did not set the menu-disabled byte.");
            bindings.BindEffect(effects.RootElement[1])(world);Check(!field.MenuDisabled,"fe 4f did not clear the menu-disabled byte.");
            bindings.BindEffect(effects.RootElement[2])(world);bindings.BindEffect(effects.RootElement[3])(world);
            Check(field.SavedEntry==3 && world.Variables.Read(2,false)==3,"fe 56 did not store its entry.");
            bindings.Seal();bindings.WritePartyRevision(world,field.PartyRevision+1);Check(field.PartyRevision==1,"The party revision did not advance.");
        }
        // fe da (menu request 6, 801c57a4): "Save?" [No | Yes], then "Are you sure you don't need to save?" [Yes | No].
        {
            var question=new SavePromptQuestion(["Save?"],"No","Yes");var confirmation=new SavePromptQuestion(["Are you sure you","don't need to save?"],"Yes","No");
            var plan=new SavePromptPlan(question,confirmation);
            Check(SavePromptPlan.Answer(SavePromptStep.Question,false,false)==SavePromptStep.Save,"The question's right answer (Yes, the initial cursor) does not save.");
            Check(SavePromptPlan.Answer(SavePromptStep.Question,true,false)==SavePromptStep.Confirmation && SavePromptPlan.Answer(SavePromptStep.Question,false,true)==SavePromptStep.Confirmation,"No or cancel at the question does not ask the confirmation (801c5828/801c5830).");
            Check(SavePromptPlan.Answer(SavePromptStep.Confirmation,true,false)==SavePromptStep.Declined,"The confirmation's left answer (Yes) does not decline saving (801c5858).");
            Check(SavePromptPlan.Answer(SavePromptStep.Confirmation,false,false)==SavePromptStep.Save && SavePromptPlan.Answer(SavePromptStep.Confirmation,false,true)==SavePromptStep.Save,"No or cancel at the confirmation does not open File in save mode.");
            bool rejected=false;try{SavePromptPlan.Answer(SavePromptStep.Save,false,false);}catch(InvalidOperationException){rejected=true;}Check(rejected,"An answered save prompt accepted another answer.");
            var menu=new FieldMenuState();var receipt=new PresentationReceipt(911,0,1);
            rejected=false;try{menu.Request(0,receipt,plan);}catch(ArgumentException){rejected=true;}Check(rejected && !menu.Receipt.HasValue,"A save prompt was accepted in front of a menu other than the save point's.");
            Check(menu.Request(1,receipt,plan) && menu.SavePrompt==plan && !menu.Request(1,new PresentationReceipt(911,0,2)),"The save prompt did not own exactly one save-point invocation.");
            Check(menu.Finish(flow,receipt) && menu.SavePrompt==null && !menu.Receipt.HasValue,"Finishing the prompt kept its plan or receipt.");
            Check(menu.Request(1,receipt) && menu.SavePrompt==null && menu.Cancel(receipt) && menu.SavePrompt==null,"The plain save-point menu inherited a prompt.");
        }
        Console.WriteLine($"XENO_FIELD_MENU_PASS assertions={assertions} party_exchange=1 locked_and_empty_refused=1 canonical_records=1 name_default_kept=1 name_limits=1 save_roundtrip=1 menu_disabled=1 save_prompt=1");
    }
}
