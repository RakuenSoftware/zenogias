using System;
using System.Text.Json;
using Godot;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>
/// Opens the main menu in an installed field through the running TitleLoop with real key events: walk, press the menu
/// button, use an item, leave, walk again. Needs an installation holding main_menu.catalog and an earned campaign.
/// </summary>
public partial class ValidateMainMenuField : Node
{
    private async System.Threading.Tasks.Task Frames(int count) { for(int frame=0;frame<count;frame++)await ToSignal(GetTree(),SceneTree.SignalName.PhysicsFrame); }
    private async System.Threading.Tasks.Task Key(Key code,int held=2)
    {
        Input.ParseInputEvent(new InputEventKey {Keycode=code,PhysicalKeycode=code,Pressed=true});await Frames(held);
        Input.ParseInputEvent(new InputEventKey {Keycode=code,PhysicalKeycode=code,Pressed=false});await Frames(2);
    }
    private async System.Threading.Tasks.Task Capture(string? folder,string name)
    {
        if(folder==null || DisplayServer.GetName()=="headless")return;
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(folder+"/"+name+".png");
    }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? worldPath=null,capture=null;int fieldId=71;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--field="))fieldId=int.Parse(argument[8..]);
                else if(argument.StartsWith("--capture="))capture=argument[10..];
            }
            if(worldPath==null)throw new ArgumentException("Supply --world=<earned campaign save>.");
            if(capture!=null)System.IO.Directory.CreateDirectory(capture);
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var world=loop.Campaign;var leader=world.Roster.Active[0];
            loop.ChangeField(fieldId);
            // Wait for the field to hand the pad to the player.
            int owned=0;
            for(int frame=0;frame<3000 && owned<10;frame++)
            {
                await Frames(1);if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                owned=IsInstanceValid(loop.FieldView) && loop.FieldView!.ScriptState is { PlayerControlTick:true } && !loop.Paused && loop.PresentationPrepared?owned+1:0;
            }
            if(owned<10)throw new Exception("The field never gave the player control.");
            var view=loop.FieldView!;var state=view.ScriptState!;var events=view.ScriptEvents!;var field=view.Field;
            Vector3 Position() => field.Actors[field.PlayerId].Position;
            async System.Threading.Tasks.Task<float> Walk(Key direction)
            {
                var start=Position();Input.ParseInputEvent(new InputEventKey {Keycode=direction,PhysicalKeycode=direction,Pressed=true});await Frames(30);
                Input.ParseInputEvent(new InputEventKey {Keycode=direction,PhysicalKeycode=direction,Pressed=false});await Frames(4);return start.DistanceTo(Position());
            }
            float walked=Math.Max(await Walk(Godot.Key.Right),await Walk(Godot.Key.Up));
            if(walked<.01f)throw new Exception("The player could not walk before the menu.");
            await Capture(capture,"field-before-menu");

            // fe 50's byte refuses the button.
            state.MenuDisabled=true;await Key(Godot.Key.Y,4);await Frames(10);
            if(loop.MainMenu.IsOpen || state.MainMenuRequested)throw new Exception("The menu opened while the field had disabled it.");
            state.MenuDisabled=false;

            long hp=leader.Hp;int jerky=world.Inventory.Quantity(57);
            if(jerky<1 || hp+50>leader.MaxHp)throw new Exception("The campaign has no Hob-Jerky to use on a hurt leader.");
            Input.ParseInputEvent(new InputEventKey {Keycode=Godot.Key.Y,PhysicalKeycode=Godot.Key.Y,Pressed=true});
            for(int frame=0;frame<60 && !loop.MainMenu.IsOpen;frame++)await Frames(1);
            Input.ParseInputEvent(new InputEventKey {Keycode=Godot.Key.Y,PhysicalKeycode=Godot.Key.Y,Pressed=false});
            var menu=loop.MainMenu;
            if(!menu.IsOpen || !loop.Paused || field.IsPhysicsProcessing() || !state.MainMenuRequested)throw new Exception("The menu button did not open the menu over a standing field.");
            // The opening loses presses until it ends (801d2dxx).
            for(int frame=0;menu.Opening && frame<600;frame++)await Frames(1);
            if(menu.State.Party[0]!=leader.Id || menu.State.Members!=world.Roster.Active.Count || menu.State.GearVariant)throw new Exception("The menu did not list the campaign party on foot.");
            long tick=events.Tick;var stood=Position();await Frames(30);
            if(events.Tick!=tick || stood!=Position())throw new Exception("The field kept running under the menu.");
            await Capture(capture,"field-menu-open");
            // The cursor starts where the last menu closed (Exit on a fresh process): four steps up to Items.
            int steps=((int)MainMenuEntry.Items-menu.State.Cursor+MainMenuState.Entries)%MainMenuState.Entries;
            for(int step=0;step<steps;step++)await Key(Godot.Key.Up);
            await Key(Godot.Key.Enter);
            // The entry's opening (MenuEntry) loses presses until it ends.
            for(int frame=0;menu.Entering && frame<600;frame++)await Frames(1);
            var items=menu.Items??throw new Exception("Items did not open from the field menu.");
            if(items.Stack(0).Item!=57)throw new Exception("The first slot is not the campaign's Hob-Jerky.");
            await Key(Godot.Key.Enter);await Key(Godot.Key.Enter);
            if(!items.Targeting)throw new Exception("The item did not ask for its target.");
            await Capture(capture,"field-menu-item-target");
            await Key(Godot.Key.Enter);
            if(leader.Hp!=hp+50 || world.Inventory.Quantity(57)!=jerky-1)throw new Exception("Hob-Jerky did not restore 50 HP to the leader from the campaign inventory.");
            await Key(Godot.Key.Escape);await Key(Godot.Key.Escape);
            if(menu.Items!=null || !menu.IsOpen)throw new Exception("Cancel did not return to the top level.");
            // The entry's closing (zoom out, panels sliding back) loses presses until it ends.
            for(int frame=0;menu.Closing && frame<600;frame++)await Frames(1);
            await Key(Godot.Key.Escape);
            if(menu.IsOpen || loop.Paused || state.MainMenuRequested || !field.IsPhysicsProcessing())throw new Exception("Leaving the menu did not resume the field.");
            await Frames(20);
            if(events.Tick<=tick || field.Dialogues.Count!=0 || loop.Failure!="")throw new Exception("The field did not continue cleanly after the menu.");
            if(Math.Max(await Walk(Godot.Key.Left),await Walk(Godot.Key.Down))<.01f)throw new Exception("The player could not walk after the menu.");
            // The cursor is remembered; Exit leaves as well.
            await Key(Godot.Key.Y,4);for(int frame=0;frame<60 && !menu.IsOpen;frame++)await Frames(1);
            for(int frame=0;menu.Opening && frame<600;frame++)await Frames(1);
            if(!menu.IsOpen || menu.State.Entry!=MainMenuEntry.Items)throw new Exception("The menu did not reopen on its remembered entry.");
            // 8003634c keeps counting under the menu; the window and the party's experience to the next levels are shown.
            uint time=world.PlayTime;await Frames(60);
            if(world.PlayTime-time<50 || !menu.TimeText.StartsWith("Time ",StringComparison.Ordinal) || !menu.PartyText(0).Contains("Next "+MainMenuPanel.ExperienceToNext(leader).Physical,StringComparison.Ordinal))throw new Exception("The play time or the experience to the next level is not shown.");
            await Capture(capture,"field-menu-panel");
            // Gear: the leader's own Gear is recalculated (801e3ecc) and shown; Get on and Get off write the mounted state only.
            if(leader.Gear.Id<0 || menu.State.GearMembers==0)throw new Exception("The campaign leader has no Gear for the Gear entry.");
            await Key(Godot.Key.Down);await Key(Godot.Key.Down);await Key(Godot.Key.Enter);
            for(int frame=0;menu.Entering && frame<600;frame++)await Frames(1);
            var gear=menu.GearScreen??throw new Exception("The Gear entry did not open from the field menu.");
            if(gear.Character!=leader || gear.Shown.MaxHp!=leader.Gear.MaxHp || gear.Gear.FrameId<0 || gear.Gear.Attribute74<0)throw new Exception("The Gear page did not show the leader's recalculated Gear.");
            await Capture(capture,"field-gear-page");
            await Key(Godot.Key.Up);await Key(Godot.Key.Up);await Key(Godot.Key.Up);bool mounted=leader.Mounted;
            await Key(Godot.Key.Enter);if(leader.Mounted==mounted)throw new Exception("Get on / Get off did not change the leader's mounted state.");
            await Capture(capture,"field-gear-boarding");
            await Key(Godot.Key.Enter);if(leader.Mounted!=mounted)throw new Exception("Get on / Get off did not change back.");
            await Key(Godot.Key.Escape);
            if(menu.GearScreen!=null || menu.State.Entry!=MainMenuEntry.Gear)throw new Exception("Cancel did not leave the Gear entry.");
            for(int frame=0;menu.Closing && frame<600;frame++)await Frames(1);
            // File: without the field's fe 99 word only Delete and Copy are offered.
            await Key(Godot.Key.Down);await Key(Godot.Key.Enter);
            var file=menu.FileScreen??throw new Exception("File did not open from the field menu.");
            if(menu.State.RequestMode!=0 || file.Count!=2 || file.Option!=FileOption.Copy)throw new Exception("File in this field is not Delete and Copy.");
            await Capture(capture,"field-file");
            await Key(Godot.Key.Escape);
            if(menu.FileScreen!=null || menu.State.Entry!=MainMenuEntry.File)throw new Exception("Cancel did not leave File.");
            await Key(Godot.Key.Down);
            await Key(Godot.Key.Enter);await Frames(10);
            if(menu.IsOpen || loop.Paused || field.Dialogues.Count!=0)throw new Exception("Exit did not leave the menu, or its confirm reached the field.");
            await Capture(capture,"field-after-menu");
            GD.Print($"XENO_MAIN_MENU_FIELD_PASS field={fieldId} walked=1 disabled_refused=1 opened_by_button=1 field_stood_still=1 item_used=1 inventory_canonical=1 resumed=1 walked_after=1 cursor_remembered=1 play_time=1 experience_to_next=1 gear_page=1 gear_boarding=1 file_options=1 exit_entry=1");
            GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
