using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>
/// Runs the converted menu instructions (fe 4f..58) through the real bindings, renderer and input: the field compass
/// and the native party organisation and name-entry screens over one campaign roster. Use an isolated display.
/// </summary>
public partial class ValidateFieldMenus : Node, IFlowPresentation<XenoPresentation>
{
    private FlowRuntime<XenoWorld,XenoPresentation> _events=null!;
    private FieldScene _field=null!;
    private XenoFieldState _state=null!;
    public void Present(in PresentationReceipt receipt,in XenoPresentation command)
    {
        if(command.Execute(_events.World,receipt)!=Error.Ok)throw new Exception("A bound menu command failed.");
        if(receipt.Awaited && !command.OwnsCompletion && !_events.Complete(receipt))throw new Exception("An immediate command lost its owner.");
    }
    public void Cancel(in PresentationReceipt receipt) { _state.PartyOrganization.Cancel(receipt);_state.NameEntry?.Cancel(receipt); }
    private async System.Threading.Tasks.Task Frames(int count) { for(int frame=0;frame<count;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); }
    private async System.Threading.Tasks.Task Capture(string? folder,string name)
    {
        if(folder==null || DisplayServer.GetName()=="headless")return;
        await Frames(3);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(folder+"/"+name+".png");
    }
    private async System.Threading.Tasks.Task Action(string action)
    {
        GetTree().Root.PushInput(new InputEventAction {Action=action,Pressed=true});GetTree().Root.PushInput(new InputEventAction {Action=action,Pressed=false});await Frames(1);
    }
    private async System.Threading.Tasks.Task Key(Key code,char unicode=default)
    {
        GetTree().Root.PushInput(new InputEventKey {Keycode=code,PhysicalKeycode=code,Unicode=unicode,Pressed=true});GetTree().Root.PushInput(new InputEventKey {Keycode=code,PhysicalKeycode=code,Pressed=false});await Frames(1);
    }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);string? capture=null,artwork=null;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--capture=",StringComparison.Ordinal))capture=argument[10..];
                else if(argument.StartsWith("--compass=",StringComparison.Ordinal))artwork=argument[10..];
            }
            if(artwork==null)throw new ArgumentException("Use --compass=<folder with compass.json and its installed artwork>.");
            if(capture!=null)System.IO.Directory.CreateDirectory(capture);
            var field=_field=new FieldScene();AddChild(field);field.SetPhysicsProcess(false);
            using var document=Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary();
            using var none=new GDictionary();if(field.LoadField(document,none)!=Error.Ok)throw new Exception("The menu fixture field failed to load.");
            using var audio=new AudioDirector();AddChild(audio);
            var world=new XenoWorld();var members=new CharacterState[11];
            for(int id=0;id<11;id++){members[id]=new CharacterState(id) {Available=id is 0 or 1 or 2 or 3 or 7,Level=10+id,Hp=120+id*9,MaxHp=200+id*10};world.Roster.AddInactive(members[id]);}
            world.Roster.SetActive(new[]{0,2,3});members[0].PartyLocked=true;
            var programs=new FlowProgram<XenoWorld,XenoPresentation>[2];XenoSceneBindings bindings;
            using(var source=JsonDocument.Parse("""
                {"source":{"variable_signed":{"2":true,"1024":true}},"world":{"vars":{"2":0,"1024":0},"character_stats":{},
                 "party_organization":{"Names":["Fei","Elly","Citan","Bart","Billy","Rico","Emeralda","Chu-Chu","Maria","Citan","Emeralda"]},
                 "name_entry":{"Names":["Fei","Elly","Citan","Bart","Billy","Rico","Emeralda","Chu-Chu","Maria","Citan","Emeralda","Weltall","Weltall-2","Vierge","Heimdal","Brigandier","Renmazuo","Stier","Chu-chu","Seibzehn","Crescens","Regurus","Fenrir","Andvari","Renmazuo","Stier","Xenogears","Heimdal","BARTHOS","Yggdra",""],
                  "Entries":[{"Index":7,"Slots":[7,18],"MaxLength":9,"Default":"Chu-Chu"},{"Index":19,"Slots":[19],"MaxLength":10,"Default":"Seibzehn"}]},
                 "entities":{"0":{"initialized":false,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},
                 "catalog":[{"id":"menus","entry":"start","nodes":{
                   "start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["menu_disabled"],"value":true},{"op":"set","path":["vars","2"],"value":3},{"op":"set","path":["saved_entry"],"value":3},{"op":"set","path":["menu_open"],"value":true}],
                     "commands":[{"type":"compass.visible","args":{"enabled":false}},{"type":"party.organize","args":{},"await":true}],"to":"organized"}]},
                   "organized":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","menus"]},"effects":[{"op":"set","path":["menu_open"],"value":false}],"to":"naming"}]},
                   "naming":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["menu_open"],"value":true}],"commands":[{"type":"name.entry","args":{"index":7},"await":true}],"to":"named"}]},
                   "named":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","menus"]},"effects":[{"op":"set","path":["menu_open"],"value":false}],"to":"gear"}]},
                   "gear":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["menu_open"],"value":true}],"commands":[{"type":"name.entry","args":{"index":19},"await":true}],"to":"finished"}]},
                   "finished":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","menus"]},"effects":[{"op":"set","path":["menu_open"],"value":false},{"op":"set","path":["menu_disabled"],"value":false}],
                     "commands":[{"type":"compass.visible","args":{"enabled":true}}],"end":"complete"}]}}},
                  {"id":"watch","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"when":{"path":["party","1"],"value":1},"effects":[{"op":"set","path":["vars","1024"],"value":7}],"end":"complete"}]}}}]}
                """))
            {
                bindings=new XenoSceneBindings(source.RootElement,field,audio,(_,_)=>null);
                for(int slot=0;slot<programs.Length;slot++)programs[slot]=FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[slot],bindings,waitSignal:slot,observerSlot:slot);
                bindings.Seal();_state=bindings.Field;_events=new(world,programs,this,bindings.ClockObservers);_state.Events=_events;
            }
            var state=_state;

            // The field compass through the engine's compass hook.
            using var geometry=Json.ParseString(System.IO.File.ReadAllText(artwork+"/compass.json")).AsGodotDictionary();using var textures=new GDictionary();
            using(var compassSource=geometry["compass"].AsGodotDictionary())foreach(string part in new[]{"dial","letters","pointer","shadow"})
            {
                using var image=new Image();string name=compassSource[part].AsString();
                if(image.LoadPngFromBuffer(System.IO.File.ReadAllBytes(artwork+"/"+name+".png"))!=Error.Ok)throw new Exception("Missing compass artwork: "+name);
                textures[name]=ImageTexture.CreateFromImage(image);
            }
            RenderingServer.SetDefaultClearColor(new Color(.36f,.47f,.42f));
            field.PlayerId="0";field.ActorHeadings["0"]=0;field.SetCameraScriptMode(true);
            field.SnapCamera(CameraPart.Target,Vector3.Zero);field.SnapCamera(CameraPart.Eye,new(0,6,-10));
            if(field.ScreenLayer==null)field.CreateScreenLayer();
            var compass=FieldCompass.Install(field,geometry,textures)??throw new Exception("The compass artwork did not install.");
            if(!ReferenceEquals(field.Compass,compass) || compass.Center!=new Vector2(266,166))throw new Exception("The compass did not take the shared field hook at the original GTE offset.");
            await Frames(2);
            if(compass.Shown)throw new Exception("The compass drew during its four-tick field start (800adc18).");
            for(int tick=0;tick<5;tick++)field.AdvancePresentation();
            await Frames(3);
            Vector2 north=compass.Project(new(0,0,1280)),east=compass.Project(new(1280,0,0)),south=compass.Project(new(0,0,-1280));
            if(!compass.Shown || Math.Abs(north.X-266)>.5f || north.Y>=166 || south.Y<=166 || Math.Abs(east.Y-166)>1 || Math.Abs(east.X-266)<30 || 166-north.Y>=south.Y-166)
                throw new Exception($"The compass plane is not the camera-tilted world plane: north={north} east={east} south={south}.");
            if(Math.Abs(Mathf.AngleDifference(compass.PointerHeading,0))>.01f)throw new Exception("The pointer does not show the player's facing.");
            // 80073988: the pointer turns at most 0x40/4096 of a turn each field tick.
            field.ActorHeadings["0"]=Mathf.Pi/2;await Frames(1);
            float turned=Math.Abs(Mathf.AngleDifference(0,compass.PointerHeading));
            if(turned<=0 || turned>Mathf.Pi/4)throw new Exception("The pointer snapped instead of turning: "+turned);
            for(int frame=0;frame<240 && Math.Abs(Mathf.AngleDifference(compass.PointerHeading,Mathf.Pi/2))>.01f;frame++)await Frames(1);
            if(Math.Abs(Mathf.AngleDifference(compass.PointerHeading,Mathf.Pi/2))>.01f)throw new Exception("The pointer never reached the player's facing.");
            await Capture(capture,"compass-north");
            field.SnapCamera(CameraPart.Eye,new(-8,5,-8));field.AdvancePresentation();await Frames(3);
            var turnedNorth=compass.Project(new(0,0,1280));
            if(Math.Abs(turnedNorth.X-266)<8)throw new Exception("The dial did not turn with the camera.");
            await Capture(capture,"compass-northeast");

            // fe 50, fe 52 and fe 56 through the installed flow.
            _events.Start(1);_events.Start(0);_events.Drain();
            var organization=state.PartyOrganization;
            if(!state.MenuDisabled || !state.CompassHidden || compass.Visible || compass.Shown || state.SavedEntry!=3 || world.Variables.Read(2,false)!=3 || !state.MenuOpen || !organization.IsOpen)throw new Exception("The menu instructions did not write their typed field state.");
            var receipt=organization.Receipt!.Value;bool closed=false;
            if(loop.PartyOrganization.Present(organization,()=>
            {
                if(!organization.Finish(_events,receipt))throw new Exception("The party screen lost its invocation.");
                if(organization.Changed)bindings.WritePartyRevision(world,state.PartyRevision+1);
                _events.Drain();closed=true;
            })!=Error.Ok)throw new Exception("The party organisation screen did not open.");
            await Capture(capture,"party-open");
            // Reserve: pick Elly, then the locked leader refuses and Citan's slot accepts.
            await Action("ui_right");await Action("ui_accept");
            if(!organization.Picked || organization.Side!=PartySide.Party)throw new Exception("Controller input did not pick a reserve member.");
            await Action("ui_accept");
            if(loop.PartyOrganization.Status!="That exchange is not possible." || organization.Party[0]!=0)throw new Exception("The locked leader was exchanged.");
            await Capture(capture,"party-refused");
            await Action("ui_down");await Action("ui_accept");
            if(organization.Party[1]!=1 || organization.Reserve[0]!=2 || world.Roster.Active[1].Id!=2)throw new Exception("The exchange did not stay on the screen's lists until it closed.");
            await Capture(capture,"party-exchanged");
            await Action("ui_cancel");
            if(!closed || loop.PartyOrganization.IsOpen || organization.IsOpen)throw new Exception("Cancel did not leave the party screen.");
            if(world.Roster.Active.Count!=3 || !ReferenceEquals(world.Roster.Active[1],members[1]) || !ReferenceEquals(world.Roster.Get(2),members[2]) || world.Roster.Inactive.Count!=8)throw new Exception("The party change did not move the canonical records.");
            if(state.PartyRevision!=1 || state.Variables.Read(1024,false)!=7 || _events.Status(1)!=FlowStatus.Complete)throw new Exception("An event observing party membership was not told about the new party.");

            // fe 58 n: Chu-Chu keeps the default name on an immediate End.
            var names=state.NameEntry!;
            if(!names.IsOpen || names.Target.Index!=7 || !state.MenuOpen)throw new Exception("Name entry did not follow party organisation.");
            var nameReceipt=names.Receipt!.Value;closed=false;
            Action finish=()=>{if(!names.Finish(_events,nameReceipt))throw new Exception("Name entry lost its invocation.");_events.Drain();closed=true;};
            if(loop.NameEntry.Present(names,finish)!=Error.Ok)throw new Exception("The name-entry screen did not open.");
            await Frames(2);await Capture(capture,"name-default");
            await Action("ui_accept");
            if(!closed || world.Names.Entered(7)!="Chu-Chu" || world.Names.Entered(18)!="Chu-Chu" || loop.NameEntry.IsOpen)throw new Exception("Confirming did not keep the default name.");
            // A Gear name typed on the keyboard: erase, type, overflow, then End.
            if(!names.IsOpen || names.Target.Index!=19)throw new Exception("The Gear name entry did not open.");
            nameReceipt=names.Receipt!.Value;closed=false;
            if(loop.NameEntry.Present(names,finish)!=Error.Ok)throw new Exception("The Gear name-entry screen did not open.");
            await Frames(2);
            for(int erase=0;erase<8;erase++)await Key(Godot.Key.Backspace);
            await Action("ui_accept");
            if(closed || loop.NameEntry.Status!="Enter a name first.")throw new Exception("An empty name was accepted.");
            foreach(char glyph in "Seraph2")await Key((Key)char.ToUpperInvariant(glyph),glyph);
            await Capture(capture,"name-typed");
            foreach(char glyph in "abcd")await Key((Key)char.ToUpperInvariant(glyph),glyph);
            if(names.Text.ToString()!="Seraph2abc" || loop.NameEntry.Status!="The name is full.")throw new Exception("The ten-glyph Gear limit was not kept: "+names.Text.ToString());
            await Action("ui_cancel");await Action("ui_cancel");await Action("ui_cancel");
            await Action("ui_accept");
            if(!closed || world.Names.Entered(19)!="Seraph2" || names.Name(world,19)!="Seraph2")throw new Exception("The typed Gear name was not stored.");
            if(_events.Status(0)!=FlowStatus.Complete || state.MenuOpen || state.MenuDisabled || state.CompassHidden || !compass.Visible)throw new Exception("The flow did not resume and restore the menu and compass.");
            await Frames(3);if(!compass.Shown)throw new Exception("fe 51 did not show the compass again.");
            GD.Print("XENO_FIELD_MENUS_PASS compass_hook=1 camera_tilt=1 pointer_turn=1 startup_ticks=1 menu_disabled=1 compass_hidden=1 saved_entry=1 party_screen=1 locked_refused=1 canonical_roster=1 party_observers=1 name_default_kept=1 name_typed=1 name_limit=1 flow_resumed=1");
            GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
