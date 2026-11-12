using Godot;
using System;

namespace Xeno.Tests;

/// <summary>
/// Drives the native main menu and its screens with real input events over one campaign roster and inventory,
/// using the catalogue installed from the disc. Use an isolated display; captures are optional.
/// </summary>
public partial class ValidateMainMenu : Node
{
    private async System.Threading.Tasks.Task Frames(int count) { for(int frame=0;frame<count;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); }
    private async System.Threading.Tasks.Task Capture(string? folder,string name)
    {
        if(folder==null || DisplayServer.GetName()=="headless")return;
        await Frames(3);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(folder+"/"+name+".png");
    }
    private async System.Threading.Tasks.Task Action(string action,int times=1)
    {
        for(int press=0;press<times;press++){GetTree().Root.PushInput(new InputEventAction {Action=action,Pressed=true});GetTree().Root.PushInput(new InputEventAction {Action=action,Pressed=false});await Frames(1);}
    }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);string? capture=null,installed=null;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--capture=",StringComparison.Ordinal))capture=argument[10..];
                else if(argument.StartsWith("--catalog=",StringComparison.Ordinal))installed=argument[10..];
            }
            if(installed==null)throw new ArgumentException("Use --catalog=<installed main-menu.json>.");
            if(capture!=null)System.IO.Directory.CreateDirectory(capture);
            using var document=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllBytes(installed));
            var menu=loop.MainMenu;menu.Prepare(new MainMenuCatalog(document.RootElement));var catalog=menu.Catalog!;
            var world=new XenoWorld {Gold=1234};var members=new CharacterState[11];
            for(int id=0;id<11;id++){members[id]=new CharacterState(id) {Available=id is 0 or 2 or 3,Level=5+id,Hp=60+id*10,MaxHp=200+id*10,Ep=id,MaxEp=20+id,Attack=20};world.Roster.AddInactive(members[id]);}
            world.Roster.SetActive(new[]{0,2,3});
            var bank=new ItemStack[FieldItemRules.Items];
            bank[0]=new() {Item=1,Quantity=2};bank[1]=new() {Item=10,Quantity=1};bank[3]=new() {Item=5,Quantity=1};bank[4]=new() {Item=50,Quantity=1};bank[5]=new() {Item=51,Quantity=3};bank[40]=new() {Item=6,Quantity=9};
            // Bank 1 holds character weapons and ammunition, bank 2 accessories: the Equip screen exchanges with their raw slots.
            var weapons=new ItemStack[100];var accessories=new ItemStack[200];
            weapons[0]=new() {Item=17,Quantity=1};weapons[1]=new() {Item=50,Quantity=3};weapons[2]=new() {Item=5,Quantity=1};weapons[3]=new() {Item=32,Quantity=1};weapons[4]=new() {Item=53,Quantity=2};
            accessories[0]=new() {Item=92,Quantity=1};accessories[1]=new() {Item=2,Quantity=1};accessories[2]=new() {Item=16,Quantity=2};accessories[5]=new() {Item=90,Quantity=99};
            world.Inventory.Categories=[bank,weapons,accessories];
            int closed=0;
            // 12:34:56 of play in 1/60 s, and Fei's experience to the next levels (801d55b4 draws seven digits of each word).
            world.PlayTime=(12*3600+34*60+56)*60;members[0].PhysicalExpRemaining=1234;members[0].EtherExpRemaining=56;
            if(menu.Present(world,0,0,()=>closed++)!=Error.Ok)throw new Exception("The main menu did not open.");
            if(!menu.PartyText(0).EndsWith("Next 1234 / 56",StringComparison.Ordinal))throw new Exception("The party panel does not show the experience to the next levels: "+menu.PartyText(0));
            if(menu.TimeText!="Time 012:34:56")throw new Exception("The play-time window does not show the counter: "+menu.TimeText);
            world.PlayTime+=60*61;await Frames(2);
            if(menu.TimeText!="Time 012:35:57")throw new Exception("The play-time window is not redrawn every frame: "+menu.TimeText);
            var state=menu.State;
            // 800594cc starts at zero: the first opening rests on Exit.
            if(state.Cursor!=0 || state.Members!=3 || state.GearMembers!=0 || menu.Present(world,0,0,()=>{})==Error.Ok)throw new Exception("The first opening is not the original one.");
            await Capture(capture,"main-menu-open");
            // File without the fe 99 word: Delete and Copy only, Copy preselected (801da020); no Load.
            var slots=new MemorySlots();menu.SaveSlots=slots;
            await Action("ui_up");await Action("ui_accept");
            var file=menu.FileScreen??throw new Exception("File did not open its options.");
            if(file.Count!=2 || file.Option!=FileOption.Copy)throw new Exception("File without the fe 99 word is not Delete and Copy with Copy preselected.");
            await Capture(capture,"file-options");
            await Action("ui_cancel");
            if(menu.FileScreen!=null || state.Entry!=MainMenuEntry.File)throw new Exception("Cancel did not leave File.");
            await Action("ui_down");
            await Action("ui_up",2);
            if(state.Entry!=MainMenuEntry.Gear)throw new Exception("Up did not step toward Status.");
            await Action("ui_accept");
            if(!menu.IsOpen || menu.Status!="No party member has a Gear.")throw new Exception("The Gear entry opened without a Gear.");
            await Capture(capture,"main-menu-gear-refused");
            await Action("ui_down",3);
            if(state.Entry!=MainMenuEntry.Status)throw new Exception("Down did not wrap from Exit to Status.");
            await Action("ui_down",2);await Action("ui_accept");
            var items=menu.Items??throw new Exception("The Items entry did not open its screen.");
            // 801dbdb4: the last occupied slot is 40, so the window scrolls by (40-16)/2+1 rows.
            if(items.Limit!=13 || items.Cursor!=0 || items.Scroll!=0)throw new Exception("The Items list did not open at its top.");
            await Capture(capture,"items-open");
            // Aquasol on Fei: mark, confirm again, then use twice; the stack empties and its slot clears.
            await Action("ui_accept");if(items.Mark!=0)throw new Exception("Confirm did not mark the cell.");
            await Action("ui_accept");if(!items.Targeting || items.TargetMask!=1)throw new Exception("Confirming the marked cell did not ask for a target.");
            await Capture(capture,"items-target");
            await Action("ui_down");if(items.TargetMask!=2)throw new Exception("Down did not move to the next member.");
            await Action("ui_accept");
            if(members[2].Hp!=130 || bank[0].Quantity!=1 || menu.Status!="Used Aquasol.")throw new Exception("Aquasol did not restore 50 HP to Citan.");
            await Action("ui_accept");
            if(members[2].Hp!=180 || bank[0].Item!=0 || bank[0].Quantity!=0 || items.Targeting || items.Mark!=ItemsScreenState.NoMark)throw new Exception("The emptied stack did not clear its slot and close the window.");
            // A battle-only item does nothing; a marked cell swaps with another.
            await Action("ui_right");await Action("ui_accept",2);
            if(items.Targeting || bank[1].Quantity!=1 || items.Mark!=ItemsScreenState.NoMark)throw new Exception("A battle-only item was usable from the menu.");
            await Action("ui_accept");await Action("ui_left");await Action("ui_accept");
            if(bank[0].Item!=10 || bank[1].Item!=0)throw new Exception("Confirming another cell did not swap the two slots.");
            // SurvivalTent needs the fe 99 word; a Drive raises a stat.
            await Action("ui_down",2);await Action("ui_accept",2);
            if(items.Targeting)throw new Exception("SurvivalTent was usable without the fe 99 word.");
            await Action("ui_right");await Action("ui_accept",2);await Action("ui_accept");
            if(members[0].Attack!=21 || bank[5].Quantity!=2)throw new Exception("STR Drive did not raise Attack by one.");
            await Action("ui_cancel");
            // Panalphasol reaches the whole party; a full party refuses it.
            await Action("ui_up");await Action("ui_accept",2);
            if(items.TargetMask!=7)throw new Exception("A party item did not target every member.");
            await Action("ui_accept");
            if(members[0].Hp!=members[0].MaxHp || members[3].Hp!=members[3].MaxHp || bank[3].Item!=0)throw new Exception("Panalphasol did not restore the party.");
            await Action("ui_page_down");
            if(items.Scroll!=8)throw new Exception("The shoulder code did not page the list.");
            await Capture(capture,"items-paged");
            await Action("ui_cancel");
            if(menu.Items!=null || !menu.IsOpen || state.Entry!=MainMenuEntry.Items)throw new Exception("Cancel did not return to the main menu.");
            await Capture(capture,"main-menu-after-items");
            // Status: cursor 6. It opens on the first member with Skills selected and recalculates the record it shows.
            members[0].WeaponId=0;members[0].Accessories[0]=1;members[0].Accessories[1]=90;members[0].Armour=77;members[0].AttackBonus=9;members[0].Defence=10;members[0].Agility=19;members[0].WeightBase=60;members[0].WeightExtra=1;members[0].WeightTenths=5;
            members[2].Accessories[0]=16;members[2].Agility=30;
            await Action("ui_up",2);await Action("ui_accept");
            var status=menu.StatusScreen??throw new Exception("The Status entry did not open its screen.");
            // Martial Wear adds 2 armour, Power Ring 2 attack: 21 + 2 attack, 10 + 2 defence.
            if(status.Member!=0 || status.Option!=StatusOption.Skills || members[0].Armour!=2 || members[0].AttackBonus!=2 || status.Shown.Attack!=23 || status.Shown.Defence!=12 || status.Shown.Agility!=19)throw new Exception("Showing Fei did not rebuild and display his equipment values.");
            if(CharacterEquipmentCatalog.Weight(members[0])!=(135,3))throw new Exception("The weight is not shown in pounds.");
            await Capture(capture,"status-fei");
            await Action("ui_page_down");
            // The original shows an agility above 20 as 16.
            if(status.Member!=1 || status.Character.Id!=2 || members[2].Armour!=1 || status.Shown.Agility!=16)throw new Exception("The next member was not recalculated and shown.");
            await Capture(capture,"status-citan");
            await Action("ui_page_up",2);
            if(status.Member!=2 || status.Character.Id!=3)throw new Exception("The previous member did not wrap.");
            await Action("ui_down");if(status.Option!=StatusOption.Abilities)throw new Exception("Down did not step from Skills to Abilities.");
            await Action("ui_down",2);if(status.Option!=StatusOption.Skills)throw new Exception("The option cursor did not wrap.");
            // Status -> Equip runs the Equip loop on the member on show (Bart): the only whip in stock is his one candidate.
            await Action("ui_down",2);await Action("ui_accept");
            var equip=menu.Equip??throw new Exception("The Status screen's Equip option did not open the Equip screen.");
            if(equip.Member!=2 || equip.Character.Id!=3 || equip.Row!=0 || equip.Page!=0 || equip.ListOpen)throw new Exception("Equip did not start on the Status member's weapon row.");
            await Action("ui_accept");
            // Opening previews the first candidate at once: the Iron Whip's power shows against the snapshot.
            if(!equip.ListOpen || equip.Count!=1 || equip.Candidate(0)!=17 || equip.Quantity(0)!=1 || members[3].WeaponId!=17 || equip.Shown.Attack-equip.Before.Attack!=catalog.Equipment.Weapons[17].Power)throw new Exception("The weapon list did not preview Bart's whip.");
            await Action("ui_accept");
            if(equip.ListOpen || members[3].WeaponId!=17 || weapons[0].Item!=0 || weapons[0].Quantity!=0)throw new Exception("Confirm did not take the whip from the bank.");
            // No candidate is left: the preview blanks the row, and confirming the blank puts the weapon back.
            await Action("ui_accept");
            if(!equip.ListOpen || equip.Count!=0 || members[3].WeaponId!=0)throw new Exception("An empty weapon list did not preview a blank row.");
            await Action("ui_accept");
            if(equip.ListOpen || members[3].WeaponId!=17 || members[3].PowerTrait0!=catalog.Equipment.Weapons[17].Power)throw new Exception("A weapon row was emptied.");
            int shownBefore=status.Recalculations;
            await Action("ui_cancel");
            if(menu.Equip!=null || menu.StatusScreen!=status || status.Member!=2 || status.Recalculations!=shownBefore+1 || status.Shown.Attack!=20+catalog.Equipment.Weapons[17].Power)throw new Exception("Leaving Equip did not show the Status member again.");
            await Action("ui_cancel");
            if(menu.StatusScreen!=null || !menu.IsOpen || state.Entry!=MainMenuEntry.Status)throw new Exception("Cancel did not return from Status.");
            // Abilities: cursor 3. Fei knows Guided Shot and InnerHealing; only InnerHealing works outside battle (801e97f0).
            members[0].Abilities1=0xc000;members[0].Ep=5;members[0].Ether=10;members[0].Hp=100;members[2].Abilities1=0x8000;members[2].Ep=2;members[2].Ether=8;members[2].Hp=150;members[3].Hp=members[3].MaxHp;
            await Action("ui_down",3);await Action("ui_accept");
            var abilities=menu.Abilities??throw new Exception("The Abilities entry did not open its screen.");
            if(abilities.Member!=0 || abilities.Cursor!=0 || abilities.Flag(0)!=AbilityRules.Shown || abilities.Flag(1)!=(AbilityRules.Shown|AbilityRules.Enabled) || abilities.Flag(2)!=0 || abilities.Ether(1).Name!="InnerHealing" || abilities.Ether(1).Cost!=2)throw new Exception("Fei's list is not his learned ethers with the field-usable one enabled.");
            await Capture(capture,"abilities-list");
            await Action("ui_accept");if(abilities.Targeting)throw new Exception("A battle-only ether was usable from the menu.");
            await Action("ui_right");await Action("ui_accept");
            if(abilities.Cursor!=1 || !abilities.Targeting || abilities.Target!=0 || abilities.TargetMask!=1)throw new Exception("Confirming InnerHealing did not ask for a target.");
            await Capture(capture,"abilities-target");
            await Action("ui_down");await Action("ui_accept");
            // 801e35bc: ether stat 10 times the power byte 5; the cost of 2 EP is charged once.
            if(abilities.Target!=1 || members[2].Hp!=200 || members[0].Ep!=3 || menu.Status!="Used InnerHealing.")throw new Exception("InnerHealing did not restore 50 HP to Citan for 2 EP.");
            await Action("ui_down");await Action("ui_accept");
            if(abilities.Target!=2 || members[0].Ep!=3 || menu.Status!="It would have no effect.")throw new Exception("A member at full HP was not refused.");
            await Action("ui_up");await Action("ui_accept");
            // The heal is held to the maximum, and with 1 EP left the window closes by itself and the cell is disabled.
            if(members[2].Hp!=220 || members[0].Ep!=1 || abilities.Targeting || abilities.Flag(1)!=AbilityRules.Shown)throw new Exception("The use window did not close once the EP ran short.");
            await Action("ui_accept");if(abilities.Targeting)throw new Exception("An ether was usable without the EP for it.");
            await Action("ui_down",7);await Action("ui_right");
            if(abilities.Cursor!=11)throw new Exception("The cell cursor is not held inside the twelve cells.");
            await Action("ui_left");await Action("ui_page_down");
            if(abilities.Cursor!=10 || abilities.Member!=1 || abilities.Character.Id!=2 || abilities.Flag(0)!=(AbilityRules.Shown|AbilityRules.Enabled) || abilities.Ether(0).Name!="Sazanami")throw new Exception("The shoulder code did not show Citan's list with the cursor kept.");
            await Action("ui_cancel");
            if(menu.Abilities!=null || !menu.IsOpen || state.Entry!=MainMenuEntry.Abilities)throw new Exception("Cancel did not return from Abilities.");
            // Status -> Abilities lists the member on show, but a use still starts on the menu's first member.
            await Action("ui_up",3);await Action("ui_accept");
            status=menu.StatusScreen??throw new Exception("The Status entry did not open its screen.");
            await Action("ui_page_down");await Action("ui_down");await Action("ui_accept");
            abilities=menu.Abilities??throw new Exception("The Status screen's Abilities option did not open the list.");
            if(abilities.Member!=1 || abilities.Character.Id!=2 || abilities.Cursor!=0)throw new Exception("Abilities did not start on the Status member.");
            await Action("ui_accept");
            if(!abilities.Targeting || abilities.Target!=0)throw new Exception("The target cursor did not start on the menu's member.");
            await Action("ui_accept");
            if(members[0].Hp!=140 || members[2].Ep!=0 || abilities.Targeting)throw new Exception("Sazanami did not restore 40 HP to Fei for Citan's last 2 EP.");
            shownBefore=status.Recalculations;
            await Action("ui_cancel");
            if(menu.Abilities!=null || menu.StatusScreen!=status || status.Member!=1 || status.Recalculations!=shownBefore+1)throw new Exception("Leaving Abilities did not show the Status member again.");
            // Status -> Skills: learned rows with their AP cost, a row being learned from 50%, the rest hidden (801e1418).
            members[2].Abilities0=0xc000;members[2].Proficiency[4]=10;members[2].Proficiency[6]=30;
            await Action("ui_up");await Action("ui_accept");
            var skills=menu.Skills??throw new Exception("The Status screen's Skills option did not open the deathblow list.");
            if(skills.Member!=1 || skills.Row(0)!=new DeathblowRow(DeathblowRowState.Learned,"Ukigumo",4,0) || skills.Row(1).Ap!=5 || skills.Row(2)!=new DeathblowRow(DeathblowRowState.Learning,"Jinrai",-1,75) || skills.Row(3).State!=DeathblowRowState.Hidden || skills.Row(7).State!=DeathblowRowState.Hidden)throw new Exception("Citan's deathblow rows are not the original ones.");
            // 801e97ac row 0 is Triangle, Cross; row 2 Square, Cross.
            if(AbilityRules.Buttons(catalog.Abilities!,0)!="\u25b3\u2715" || AbilityRules.Buttons(catalog.Abilities!,2)!="\u25a1\u2715" || menu.Status!="")throw new Exception("The deathblow rows do not carry their buttons.");
            await Capture(capture,"skills-list");
            await Action("ui_page_down");
            if(skills.Member!=2 || skills.Character.Id!=3)throw new Exception("The shoulder code did not switch the deathblow list's member.");
            await Action("ui_accept");await Action("ui_cancel");
            if(menu.Skills!=null || menu.StatusScreen!=status || status.Option!=StatusOption.Skills)throw new Exception("Cancel did not return from the deathblow list.");
            await Action("ui_cancel");
            if(menu.StatusScreen!=null || !menu.IsOpen || state.Entry!=MainMenuEntry.Status)throw new Exception("Cancel did not return from Status.");
            // Equip from the main menu: Fei wears Martial Wear and a Power Ring.
            await Action("ui_down");await Action("ui_accept");
            equip=menu.Equip??throw new Exception("The Equip entry did not open its screen.");
            if(equip.Member!=0 || equip.Row!=0 || equip.Equipped(1)!=1 || equip.Equipped(2)!=90 || equip.Shown.Attack!=23 || equip.Shown.Defence!=12)throw new Exception("Equip did not open on Fei's rows.");
            await Capture(capture,"equip-rows");
            await Action("ui_right");if(equip.Page!=0)throw new Exception("A character without guns has an ammunition page.");
            await Action("ui_up");if(equip.Row!=3)throw new Exception("Up did not wrap to the last row.");
            await Action("ui_down",2);await Action("ui_accept");
            // The accessory list starts with the blank row, which is previewed first: Martial Wear's armour leaves the defence.
            if(equip.Row!=1 || !equip.ListOpen || equip.Count!=5 || equip.Candidate(0)!=0 || equip.Candidate(1)!=92 || equip.Candidate(2)!=2 || equip.Candidate(3)!=16 || equip.Candidate(4)!=90 || equip.Quantity(4)!=99)throw new Exception("The accessory list is not the bank's wearable stacks after a blank row.");
            if(members[0].Accessories[0]!=0 || equip.Before.Defence!=12 || equip.Shown.Defence!=10)throw new Exception("The blank row was not previewed against the snapshot.");
            await Capture(capture,"equip-candidates");
            await Action("ui_down",2);
            if(equip.Cursor!=2 || members[0].Accessories[0]!=2 || equip.Shown.Defence!=10+catalog.Equipment.Accessories[2].Armour || accessories[1].Quantity!=1)throw new Exception("Moving over a candidate did not preview it without touching the bank.");
            await Capture(capture,"equip-preview");
            await Action("ui_up");await Action("ui_accept");
            // Stamina Ring leaves its stack, whose slot the sweep frees only after Martial Wear took the first empty one.
            if(equip.ListOpen || members[0].Accessories[0]!=92 || members[0].Armour!=0 || members[0].DefenceBonus!=2 || accessories[0].Item!=0 || accessories[3].Item!=1 || accessories[3].Quantity!=1)throw new Exception("Confirm did not exchange the accessory with the bank.");
            await Action("ui_down");await Action("ui_accept");
            if(equip.Row!=2 || equip.Count!=5 || members[0].Accessories[1]!=0 || members[0].AttackBonus!=0 || equip.Shown.Attack!=21)throw new Exception("The second accessory row was not previewed.");
            await Action("ui_cancel");
            if(equip.ListOpen || members[0].Accessories[1]!=90 || members[0].AttackBonus!=2 || equip.Shown.Attack!=23 || accessories[5].Quantity!=99)throw new Exception("Cancel did not restore the snapshot.");
            // The original loses an item returned to a stack of 99.
            await Action("ui_accept");await Action("ui_down",2);
            if(equip.Candidate(2)!=16)throw new Exception("The list order is not the bank's slot order.");
            await Action("ui_accept");
            if(members[0].Accessories[1]!=16 || accessories[2].Quantity!=1 || accessories[5].Quantity!=99)throw new Exception("An accessory returned to a full stack was not lost as in the original.");
            // Headgear is exclusive: with a cap worn, another row no longer lists caps.
            await Action("ui_down");await Action("ui_accept");
            if(equip.Row!=3 || equip.Count!=4 || equip.Candidate(1)!=2 || equip.Candidate(2)!=1 || equip.Candidate(3)!=90)throw new Exception("A second headgear was offered.");
            await Action("ui_cancel");
            int rebuilt=equip.Recalculations;
            await Action("ui_page_down");
            if(equip.Member!=1 || equip.Character.Id!=2 || equip.Row!=3 || equip.Recalculations!=rebuilt+1)throw new Exception("The shoulder code did not switch the Equip member.");
            await Action("ui_cancel");
            if(menu.Equip!=null || !menu.IsOpen || state.Entry!=MainMenuEntry.Equip)throw new Exception("Cancel did not return from Equip.");
            await Action("ui_down");
            await Action("ui_cancel");
            if(menu.IsOpen || closed!=1 || state.RememberedCursor!=(int)MainMenuEntry.Items)throw new Exception("Cancel did not leave the menu and remember its cursor.");
            // The fe 99 word preselects File and keeps the remembered cursor.
            if(menu.Present(world,1,1,()=>closed++)!=Error.Ok || state.Entry!=MainMenuEntry.File || !state.GearVariant)throw new Exception("The fe 99 word did not preselect File.");
            // With it File lists Save, preselected; one operation returns to the main menu.
            await Action("ui_accept");file=menu.FileScreen??throw new Exception("File did not open its options.");
            if(file.Count!=3 || file.Option!=FileOption.Save)throw new Exception("The fe 99 word did not offer Save.");
            await Action("ui_accept");await Action("ui_down");
            if(menu.FileOperation!=FileOption.Save || menu.SlotCursor!=1)throw new Exception("Save did not ask for a slot.");
            await Capture(capture,"file-save-slots");
            await Action("ui_accept");
            if(menu.FileScreen!=null || slots.Saved!=1 || !slots.Occupied(1) || menu.Status!="Saved.")throw new Exception("Save did not write the chosen slot and return.");
            await Action("ui_accept");await Action("ui_down");await Action("ui_accept");
            if(menu.FileOperation!=FileOption.Copy)throw new Exception("Down from Save did not reach Copy.");
            await Action("ui_accept");if(menu.CopySource!=-1)throw new Exception("An empty slot became a copy source.");
            await Action("ui_down");await Action("ui_accept");await Action("ui_down",3);await Action("ui_accept");
            if(!slots.Occupied(4) || menu.Status!="Copied.")throw new Exception("Copy did not copy slot 2 to slot 5.");
            await Action("ui_accept");await Action("ui_down",2);await Action("ui_accept");await Action("ui_down",4);await Action("ui_accept");
            if(slots.Occupied(4) || !slots.Occupied(1) || menu.Status!="Deleted.")throw new Exception("Delete did not empty slot 5.");
            // Billy's second page: a new gun unloads the first ammunition row and opens its list by itself.
            members[4].Available=true;members[4].CommandLoadout=4;members[4].WeaponId=31;members[4].ExtraGuns[0]=35;members[4].ExtraGuns[1]=35;members[4].ExtraGuns[2]=37;
            members[4].Ammunition[0]=50;members[4].Ammunition[1]=67;members[4].Ammunition[2]=69;members[4].Ammunition[3]=57;
            await Action("ui_cancel");
            world.Roster.SetActive(new[]{0,4,3});
            if(closed!=2 || menu.Present(world,0,1,()=>closed++)!=Error.Ok)throw new Exception("The menu did not reopen with Billy.");
            await Action("ui_up",4);await Action("ui_accept");
            equip=menu.Equip??throw new Exception("The Equip entry did not open its screen.");
            await Action("ui_page_down");
            if(equip.Character.Id!=4 || equip.Page!=0)throw new Exception("The next member is not Billy.");
            await Action("ui_right");
            if(equip.Page!=1 || equip.Equipped(0)!=50 || equip.Equipped(3)!=57)throw new Exception("Billy has no ammunition page.");
            await Capture(capture,"equip-ammunition-rows");
            await Action("ui_left");await Action("ui_accept");
            if(equip.Page!=0 || !equip.ListOpen || equip.Count!=1 || equip.Candidate(0)!=32 || members[4].WeaponId!=32)throw new Exception("Billy's weapon list is not the guns below class 5.");
            await Action("ui_accept");
            // 801e0434 returned the loaded ammunition to its stack; the list of the new gun's class opened and previews its first entry.
            if(members[4].WeaponId!=32 || weapons[0].Item!=31 || weapons[0].Quantity!=1 || weapons[3].Item!=0 || weapons[1].Quantity!=4)throw new Exception("The new gun did not unload the first ammunition row.");
            if(equip.Page!=1 || equip.Row!=0 || !equip.ListOpen || equip.Count!=1 || equip.Candidate(0)!=53 || members[4].Ammunition[0]!=53 || equip.Before.Attack!=catalog.Equipment.Weapons[57].Power*6/10)throw new Exception("The ammunition list did not open by itself.");
            await Capture(capture,"equip-ammunition");
            await Action("ui_accept");
            if(equip.ListOpen || members[4].Ammunition[0]!=53 || weapons[4].Quantity!=1 || world.AmmunitionCounters[3]!=100 || equip.Shown.Attack!=(catalog.Equipment.Weapons[53].Power+catalog.Equipment.Weapons[57].Power)*6/10)throw new Exception("The ammunition was not loaded.");
            await Action("ui_cancel");
            if(menu.Equip!=null || state.Entry!=MainMenuEntry.Equip)throw new Exception("Cancel did not return from Equip.");
            // Gear: Fei holds Weltall (Gear 0) with its New Game parts; banks 3 and 4 hold Gear weapons and accessories.
            var gearTables=catalog.Gear??throw new Exception("The catalogue has no Gear tables.");var fei=members[0];
            fei.Gear.Id=0;fei.Gear.Hp=1000;fei.Gear.MaxHp=3000;fei.Gear.Fuel=500;fei.Gear.MaxFuel=1200;fei.Abilities3=0xc000;fei.GearCommandFlags=0;
            var gearWeapons=new ItemStack[100];var gearParts=new ItemStack[150];gearParts[0]=new() {Item=90,Quantity=1};gearParts[1]=new() {Item=2,Quantity=2};
            world.Inventory.Categories=[bank,weapons,accessories,gearWeapons,gearParts];
            await Action("ui_cancel");
            if(menu.Present(world,0,1,()=>closed++)!=Error.Ok || state.GearMembers!=1 || state.Entry!=MainMenuEntry.File)throw new Exception("The menu did not reopen with Fei's Gear.");
            await Action("ui_up");await Action("ui_accept");
            var gear=menu.GearScreen??throw new Exception("The Gear entry did not open its screen.");
            var parts=gearTables.Equipment.Accessories;
            // 801e3ecc rebuilt the accessory sums of the New Game parts (Extra Ar twice, part 41); 801e3c2c shows defence and agility with them.
            if(gear.Member!=0 || gear.Option!=GearOption.Equip || fei.Gear.Accessories[0]!=1 || fei.Gear.ArmourBonus!=parts[1].Defence*2+parts[41].Defence || gear.Shown.Defence!=((fei.Gear.Armour+fei.Gear.ArmourBonus)&0xffff) || world.Gears[1].Accessories[2]!=41)
                throw new Exception("The Gear page did not recalculate Weltall and mirror it into Gear 1.");
            await Capture(capture,"gear-page");
            await Action("ui_accept");
            var gearEquip=menu.GearEquip??throw new Exception("Gear Equip did not open.");
            await Action("ui_down");await Action("ui_accept");
            // The accessory list: the blank row, then the bank's compatible stacks; Frame HP10 is previewed.
            if(!gearEquip.ListOpen || gearEquip.Row!=1 || gearEquip.Count!=3 || gearEquip.Candidate(1)!=90 || gearEquip.Candidate(2)!=2)throw new Exception("The Gear accessory list is not the blank row and bank 4.");
            await Action("ui_down");
            if(fei.Gear.Accessories[0]!=90 || fei.Gear.SpecialOptions!=1)throw new Exception("Moving over Frame HP10 did not preview it.");
            await Capture(capture,"gear-equip");
            await Action("ui_accept");
            if(gearEquip.ListOpen || fei.Gear.Accessories[0]!=90 || gearParts[0].Item!=0 || gearParts[2].Item!=1 || gearParts[2].Quantity!=1 || (fei.GearCommandFlags&0x8000)==0)throw new Exception("Frame HP10 was not exchanged with bank 4.");
            await Action("ui_cancel");
            if(menu.GearEquip!=null || menu.GearScreen!=gear)throw new Exception("Cancel did not return to the Gear page.");
            // Gear Option: Fix Frame HP is listed once the Special Options bit is set; it costs (3000/10*2/9)/10*10 = 60 fuel.
            await Action("ui_up",2);await Action("ui_accept");
            var option=menu.GearAbilities??throw new Exception("Gear Option did not open.");
            if(option.Mode!=2 || option.Flag(0)!=(AbilityRules.Shown|AbilityRules.Enabled) || option.Cost(0)!=60 || option.Entry(0).Name!="Fix Frame HP")throw new Exception("Fix Frame HP is not usable for 60 fuel.");
            await Action("ui_accept");await Action("ui_accept");
            if(fei.Gear.Hp!=1300 || fei.Gear.Fuel!=440 || menu.Status!="Used Fix Frame HP.")throw new Exception("Fix Frame HP did not repair a tenth of the Gear's HP for 60 fuel.");
            await Capture(capture,"gear-option");
            await Action("ui_cancel");await Action("ui_cancel");
            if(menu.GearAbilities!=null || menu.GearScreen!=gear)throw new Exception("Cancel did not return from Gear Option.");
            await Action("ui_down");await Action("ui_accept");
            var etherList=menu.GearAbilities??throw new Exception("Gear Abilities did not open.");
            if(etherList.Mode!=1 || etherList.Flag(0)!=AbilityRules.Shown || etherList.Flag(1)!=AbilityRules.Shown || etherList.Flag(2)!=0 || etherList.Entry(0).Name!="Guided Shot")throw new Exception("The Gear ether list is not Weltall's learned ethers, view only.");
            await Capture(capture,"gear-abilities");
            await Action("ui_accept");if(etherList.Targeting)throw new Exception("A Gear ether was usable from the menu.");
            await Action("ui_cancel");
            // Get ON - OFF writes only the mounted state.
            await Action("ui_up",2);await Action("ui_accept");
            if(gear.Option!=GearOption.Boarding || !fei.Mounted || !gear.Mounted)throw new Exception("Get on did not board Fei.");
            await Capture(capture,"gear-boarding");
            await Action("ui_accept");if(fei.Mounted)throw new Exception("Get off did not unboard Fei.");
            await Action("ui_cancel");
            if(menu.GearScreen!=null || state.Entry!=MainMenuEntry.Gear)throw new Exception("Cancel did not return from the Gear entry.");
            await Action("ui_up",3);
            // Debug Skill (item 34, 801e5178): fixed ability records for everyone, every character recruited.
            bank[0]=new() {Item=34,Quantity=1};
            await Action("ui_down");await Action("ui_accept");
            items=menu.Items??throw new Exception("The Items entry did not open.");
            if(!items.Usable(0))throw new Exception("Debug Skill is not usable from the field menu.");
            await Action("ui_accept",3);
            if(members[1].Abilities1!=0xfff0 || members[1].GearCommandFlags!=0xc000 || !members[8].Available || bank[0].Item!=0 || menu.Status!="Used Debug Skill.")throw new Exception("Debug Skill did not rewrite the ability records.");
            await Capture(capture,"items-debug-skill");
            await Action("ui_cancel");await Action("ui_up");
            await Action("ui_down",5);await Action("ui_accept");
            if(menu.IsOpen || closed!=4 || state.RememberedCursor!=(int)MainMenuEntry.Items)throw new Exception("Exit did not leave the menu.");
            GD.Print($"XENO_MAIN_MENU_PASS entries={catalog.Labels.Length} remembered_cursor=1 gear_refused=1 items_list=1 mark_use_swap=1 target_step=1 consume_clear=1 battle_only_inert=1 location_gate=1 drive=1 party_item=1 paging=1 status_recalculation=1 status_members=1 agility_quirk=1 equip_rows=1 equip_candidates=1 equip_preview=1 equip_exchange=1 equip_cancel=1 equip_full_stack_quirk=1 equip_exclusive_group=1 equip_member=1 equip_from_status=1 equip_ammunition=1 abilities_list=1 ability_use=1 ability_refusal=1 ability_ep_short=1 abilities_from_status=1 skills_list=1 deathblow_buttons=1 file_options=1 file_save=1 file_copy=1 file_delete=1 play_time=1 experience_to_next=1 gear_page=1 gear_mirror=1 gear_equip=1 gear_option=1 gear_abilities=1 gear_boarding=1 debug_skill=1 closed={closed}");
            GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }    /// <summary>A save store in memory: the rendered check never writes the player's save slots.</summary>
    private sealed class MemorySlots : IMenuSaveSlots
    {
        private readonly bool[] _occupied=new bool[15];
        public int Saved { get; private set; }
        public int Count => _occupied.Length;
        public bool Occupied(int slot) => _occupied[slot];
        public byte[]? CardFile(int slot) => null;
        public string SaveFromMenu(int slot){_occupied[slot]=true;Saved++;return "";}
        public string Delete(int slot){if(!_occupied[slot])return "This save slot is empty.";_occupied[slot]=false;return "";}
        public string Copy(int source,int destination){if(!_occupied[source])return "This save slot is empty.";if(source==destination)return "Choose another slot.";_occupied[destination]=true;return "";}
    }
}
