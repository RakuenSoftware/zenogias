using Godot;
using System;

namespace Xeno.Tests;

/// <summary>
/// Drives the native main menu and its Items screen with real input events over one campaign roster and inventory,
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
            world.Inventory.Categories=[bank];
            int closed=0;
            if(menu.Present(world,0,0,()=>closed++)!=Error.Ok)throw new Exception("The main menu did not open.");
            var state=menu.State;
            // 800594cc starts at zero: the first opening rests on Exit.
            if(state.Cursor!=0 || state.Members!=3 || state.GearMembers!=0 || menu.Present(world,0,0,()=>{})==Error.Ok)throw new Exception("The first opening is not the original one.");
            await Capture(capture,"main-menu-open");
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
            await Action("ui_cancel");
            if(menu.StatusScreen!=null || !menu.IsOpen || state.Entry!=MainMenuEntry.Status)throw new Exception("Cancel did not return from Status.");
            await Action("ui_down",2);
            await Action("ui_cancel");
            if(menu.IsOpen || closed!=1 || state.RememberedCursor!=(int)MainMenuEntry.Items)throw new Exception("Cancel did not leave the menu and remember its cursor.");
            // The fe 99 word preselects File and keeps the remembered cursor.
            if(menu.Present(world,1,1,()=>closed++)!=Error.Ok || state.Entry!=MainMenuEntry.File || !state.GearVariant)throw new Exception("The fe 99 word did not preselect File.");
            await Action("ui_down");await Action("ui_accept");
            if(menu.IsOpen || closed!=2 || state.RememberedCursor!=(int)MainMenuEntry.Items)throw new Exception("Exit did not leave the menu.");
            GD.Print($"XENO_MAIN_MENU_PASS entries={catalog.Labels.Length} remembered_cursor=1 gear_refused=1 items_list=1 mark_use_swap=1 target_step=1 consume_clear=1 battle_only_inert=1 location_gate=1 drive=1 party_item=1 paging=1 status_recalculation=1 status_members=1 agility_quirk=1 closed={closed}");
            GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
