using System;
using Godot;
using Wol.Engine;
using Wol.Engine.Flow;

namespace Xeno;

public partial class TitleLoop
{
    public XenoWorld? Campaign { get; internal set; }
    public BattleHandoff? NativeBattle { get; private set; }
    /// <summary>The installed key (document, ".combat", ".cinematic") of the active native battle.</summary>
    public string NativeBattleKey { get; private set; }="";
    /// <summary>The return mode of the battle that last handed the campaign back to a field (event OP49, 8005942c).
    /// A retained field also receives it on its BattleHandoffState; a destination field reads it here.</summary>
    public BattleReturnMode BattleReturnMode { get; private set; }
    private (FieldView View,int Field,int Entry,int Hz,double Accumulator)? _nativeSuspendedField;
    private FieldView? _nativeMovieOwner;
    private PresentationReceipt? _nativeMovieReceipt;
    private WorldMapArrival? _worldMapArrival;
    public FieldMovieState? FieldMovie => _nativeMovieOwner?.ScriptState?.Movie;

    private void ApplyCampaignHandoff()
    {
        var view=FieldView;
        if (!IsInstanceValid(view) || view!.ScriptState is not { } state) return;
        if (state.Movie.Active!=null)
        {
            if (_nativeMovieOwner!=null) return;
            _nativeMovieOwner=view; _nativeMovieReceipt=state.Movie.Receipt; Paused=true; view.Visible=false;
            MovieOverlay=new CanvasLayer { Layer=100 }; AddChild(MovieOverlay);
            MovieOverlay.AddChild(GD.Load<PackedScene>("res://scenes/movie/boot.tscn").Instantiate());
            return;
        }
        if (view.BattleReturned)
        {
            if (view.BattleReturnToTitle) { _startupAction="title.return";_titleAfterDefeat=true;ReturnToTitle();return; }
            var battle=NativeBattle??throw new InvalidOperationException("A native combat return has no campaign handoff.");
            if (ChainedBattle.Next(battle,state.Cinematic?.Chain,view.BattleExit) is { } chained) { EnterChainedBattle(view,chained); return; }
            if (state.Cinematic?.SelectedEntry is { } written) state.BattleEntry.Selected=written; // event OP24's 8005954c
            BattleReturnMode=state.Cinematic?.FieldReturn??BattleReturnMode.Reveal;
            // 800a3148: the field publishes the battle result byte 800594d0 as script variable 0x46.
            (Campaign??throw new InvalidOperationException("A battle return has no campaign.")).Variables.Write(Combat.BattleEncounter.FieldResultVariable,(int)view.BattleExit);
            if (battle.Resume) { Paused=true;_=ResumeCampaignField();return; }
            var destination=battle.Return??throw new InvalidOperationException("The battle has no terminal destination.");
            view.RetireTypedEvents();
            ChangeField(destination.WorldMap.HasValue?destination.Field&0x3fff:destination.Field,destination.Entry,destination.WorldMap);return;
        }
        if (state.Cinematic?.ReturnReceipt!=null)
        {
            if (state.Cinematic.ReturnToTitle) { _startupAction="title.return"; _titleAfterDefeat=true; ReturnToTitle(); return; }
            if (NativeBattle is not { } battle) throw new InvalidOperationException("A native battle return has no owning field invocation.");
            if (ChainedBattle.Next(battle,state.Cinematic.Chain,Combat.BattleExit.Victory) is { } chained) { EnterChainedBattle(view,chained); return; }
            if (state.Cinematic.SelectedEntry is { } written) state.BattleEntry.Selected=written; // event OP24's 8005954c
            BattleReturnMode=state.Cinematic.FieldReturn;
            // A scripted battle leaves through OP37 (801e74b8: end byte 1), which battle end reports as result 0 (8007148c).
            (Campaign??throw new InvalidOperationException("A battle return has no campaign.")).Variables.Write(Combat.BattleEncounter.FieldResultVariable,(int)Combat.BattleExit.Victory);
            var explicitDestination=state.Cinematic.ReturnDestination;
            if (!explicitDestination.HasValue && battle.Resume) { Paused=true; _=ResumeCampaignField(); return; }
            var destination=explicitDestination??battle.Return??throw new InvalidOperationException("The battle has no terminal destination.");
            ChangeField(destination.WorldMap.HasValue?destination.Field&0x3fff:destination.Field,destination.Entry,destination.WorldMap); return;
        }
        if (state.BattleHandoff.Active is { } request)
        {
            // The disc path: the map's encounter goes to the one disc battle entry (the battle reads its formation from the
            // block the map chose, BattleHandoff.Encounters).
            if (DiscFields) { if (DiscBattleRequest == null) StartDiscBattle(request); return; }
            if (NativeBattle!=null || _nativeSuspendedField!=null) throw new InvalidOperationException("A native battle invocation is already active.");
            string battleKey=request.AssetKey(_assets.ResolvedAssets,Campaign);
            if (!_assets.ResolvedAssets.ContainsKey(battleKey)) throw new InvalidOperationException($"Missing installed battle geometry: field={request.Field}, formation={request.Formation}.");
            NativeBattleKey=battleKey;
            if (request.Resume) _nativeSuspendedField=(view,FieldId,FieldEntry,SceneTickHz,SceneTickAccumulator);
            else view.RetireTypedEvents();
            NativeBattle=request; FieldView=null; PresentationPrepared=false; SceneTickAccumulator=0; Paused=true;
            _=EnterBattle(request);
            return;
        }
        if (state.Battling.Active is { } battling)
        {
            if (ActiveBattling!=null) return;
            // The Battling program (kernel module 4) owns field bouts (launch 0, rule 0); its own menu, practice,
            // tutorial and the scripted bout are milestone 7 (BATTLING_SPEC).
            if (battling.Launch!=BattlingLaunch.Bout || battling.Rule!=BattlingRule.Bout)
            {
                FieldFailed($"Battling launch={battling.Launch}, rule={battling.Rule} is not implemented (only field bouts are): Gears {battling.PlayerGear} vs {battling.OpponentGear}, rounds={battling.Rounds}, level={battling.Level}.");
                return;
            }
            if (NativeBattle!=null || _nativeSuspendedField!=null) throw new InvalidOperationException("A Battling bout cannot start while a battle is active.");
            // 80079634: the field snapshot is kept and the program runs in its place; the script resumes behind fe 7f.
            _battlingSuspendedField=(view,FieldId,FieldEntry,SceneTickHz,SceneTickAccumulator);
            ActiveBattling=battling; FieldView=null; Paused=true; SceneTickAccumulator=0;
            _=EnterBattling();
            return;
        }
        if (state.Shop is { IsOpen:true })
        {
            if (!Shop.IsOpen && Shop.Open(view)!=Error.Ok) throw new InvalidOperationException("Cannot present the original merchant invocation.");
            return;
        }
        if(state.GearShop is { IsOpen:true })
        {
            if(!GearShop.IsOpen && GearShop.Open(view)!=Error.Ok)throw new InvalidOperationException("Cannot present the Gear merchant invocation.");
            return;
        }
        if(state.PartyOrganization.IsOpen)
        {
            if(!PartyOrganization.IsOpen && PartyOrganization.Open(view)!=Error.Ok)throw new InvalidOperationException("Cannot present the party organisation invocation.");
            return;
        }
        if(state.NameEntry is { IsOpen:true })
        {
            if(!NameEntry.IsOpen && NameEntry.Open(view)!=Error.Ok)throw new InvalidOperationException("Cannot present the name-entry invocation.");
            return;
        }
        if (state.Menu.Receipt.HasValue)
        {
            if (state.Menu.Mode!=1) throw new InvalidOperationException("Unbound source game menu mode: "+state.Menu.Mode);
            if (state.Menu.SavePrompt is { } prompt) OpenSavePrompt(prompt); else OpenSaveSlots(true);
            return;
        }
        // 800789b8: the field loop serves the menu button's request and stands still until the menu returns.
        // 80071890..80071978: the map serves its request on the same frame or drops it (travel on foot: mode 1).
        if (state.WorldMap is { } map && state.MainMenuRequested && !(map.MenuDispatchable(1) && state.Transition.Phase==FieldTransitionPhase.Idle)) state.MainMenuRequested=false;
        if (MainMenuState.Dispatchable(state) && state.Transition.Phase==FieldTransitionPhase.Idle) { OpenFieldMainMenu(view,state); return; }
        if (state.Transition.Phase==FieldTransitionPhase.Ready)
        {
            var destination=state.Transition.Destination;
            if (destination.WorldMap.HasValue) ChangeField(destination.Field&0x3fff,destination.Entry,destination.WorldMap);
            else if (_fieldChange==null) BeginFieldChange(view.Field,view.ScreenPicture?.Current,destination);
        }
    }
    private FieldChangeOverlay? _fieldChange;
    public FieldChangeOverlay? FieldChange=>_fieldChange;
    /// <summary>The disc path's field change (98 / 12 through the transition owner): the same leaving styles. Mode 4's
    /// still picture is the screen-picture owner's (the VRAM words at (704,256)).</summary>
    public void BeginDiscFieldChange(Wol.Engine.World.FieldScene field,Texture2D? screenPicture,FieldDestination destination)
    {
        if (_fieldChange==null) BeginFieldChange(field,screenPicture,destination);
    }
    /// <summary>80078540 -> 800a5c40: the old field stops, leaves in the requested style, and the scene changes.</summary>
    private void BeginFieldChange(Wol.Engine.World.FieldScene field,Texture2D? screenPicture,FieldDestination destination)
    {
        if (!FieldChangeOverlay.Valid(destination.Mode,destination.FadeTicks)) { FieldFailed($"Unsupported field change transition {destination.Mode}/{destination.FadeTicks}."); return; }
        var frame=field.DialogueLayer.GetGlobalTransformWithCanvas()*new Rect2(0,0,320,224);
        Texture2D? picture=destination.Mode switch { 6=>null, 4=>screenPicture, _=>CaptureFrame(frame) };
        Paused=true;
        var overlay=new FieldChangeOverlay(destination.Mode,destination.FadeTicks,picture,frame); _fieldChange=overlay;
        overlay.Left+=()=> { if (_fieldChange==overlay && Failure=="") ChangeField(destination.Field,destination.Entry); };
        overlay.Completed+=()=> { if (_fieldChange==overlay) _fieldChange=null; };
        AddChild(overlay);
    }
    /// <summary>800a4748: MoveImage of the displayed 320x224 frame to (704,256). A display without frames keeps no picture.</summary>
    private ImageTexture? CaptureFrame(Rect2 frame)
    {
        if (DisplayServer.GetName()=="headless") return null;
        using var image=GetViewport().GetTexture().GetImage(); if (image==null || image.IsEmpty()) return null;
        image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb();
        var shown=GetViewport().GetScreenTransform()*frame; var region=new Rect2I((Vector2I)shown.Position.Round(),(Vector2I)shown.Size.Round()).Intersection(new Rect2I(Vector2I.Zero,image.GetSize()));
        return region.Size.X>0 && region.Size.Y>0 ? ImageTexture.CreateFromImage(image.GetRegion(region)) : null;
    }
    private void DropFieldChange()
    {
        if (_fieldChange is { } overlay && IsInstanceValid(overlay)) overlay.QueueFree();
        _fieldChange=null;
    }
    /// <summary>The field bout the Battling program runs (fe bf), while it runs.</summary>
    public BattlingRequest? ActiveBattling { get; private set; }
    private (FieldView View,int Field,int Entry,int Hz,double Accumulator)? _battlingSuspendedField;

    private async System.Threading.Tasks.Task EnterBattling()
    {
        try { await _scenes.ChangeScene("res://scenes/battling/battling.tscn",0,mode:SceneManager.SceneChangeMode.Suspend); }
        catch (Exception error) { FieldFailed("Battling entry failed: "+error); }
    }

    /// <summary>The Battling program left (80085d44 -> 800851d4): the field resumes behind its fe 7f with the result byte
    /// 80050622 for fe c0.</summary>
    public void FinishBattling(BattlingMode mode, byte result)
    {
        if (ActiveBattling!=null && _discBattlingField!=null) { _=ResumeDiscFieldFromBattling(result); return; }
        if (ActiveBattling==null || _battlingSuspendedField is not { } saved) throw new InvalidOperationException("No Battling bout is active.");
        _=ResumeFromBattling(saved,result);
    }

    private async System.Threading.Tasks.Task ResumeFromBattling((FieldView View,int Field,int Entry,int Hz,double Accumulator) saved, byte result)
    {
        try
        {
            while (_scenes.IsTransitioning) await ToSignal(_scenes,SceneManager.SignalName.TransitionFinished);
            FieldView=saved.View; FieldId=saved.Field; FieldEntry=saved.Entry; SceneTickHz=saved.Hz; SceneTickAccumulator=saved.Accumulator;
            ActiveBattling=null; _battlingSuspendedField=null; Audio.PresentationHz=SceneTickHz;
            var events=saved.View.ScriptEvents??throw new InvalidOperationException("The retained field lost its native program.");
            var handoff=saved.View.ScriptState!.Battling;
            if (!handoff.Finish(events,handoff.Receipt,result)) throw new InvalidOperationException("The retained field rejected the Battling result.");
            await _scenes.ChangeScene("",0,mode:SceneManager.SceneChangeMode.Resume);
            _scenes.RestorePresentationPoses(); events.Drain();
            if (Failure!="") return;
            Paused=false; ApplyCampaignHandoff();
        }
        catch (Exception error) { FieldFailed("Battling return failed: "+error); }
    }

    /// <summary>The finished battle queued another formation (event OP24): the main loop selects the battle mode again
    /// instead of the field (8001b75c..8001b7cc). The finished battle scene is replaced; a field retained beneath it
    /// stays retained for the chained battle's return, which publishes that battle's result.</summary>
    private void EnterChainedBattle(FieldView view,BattleHandoff request)
    {
        string battleKey=request.AssetKey(_assets.ResolvedAssets,Campaign);
        if (!_assets.ResolvedAssets.ContainsKey(battleKey)) throw new InvalidOperationException($"Missing installed chained battle: field={request.Field}, formation={request.Formation}.");
        view.RetireTypedEvents();
        NativeBattleKey=battleKey; NativeBattle=request; FieldView=null; PresentationPrepared=false; SceneTickAccumulator=0; Paused=true;
        ChainedBattles++;
        _=EnterBattle(request,chained:true);
    }
    /// <summary>Battles started from a queued formation (OP24) since the title loop began.</summary>
    public int ChainedBattles { get; private set; }

    private BattleEntryOverlay? _battleEntry;
    /// <summary>Runs the battle program's entry routine (800b8098) over the scene change. The routine draws the screen
    /// the field last showed, so that frame is read back first; a headless run has no frame and changes scene at once.</summary>
    private async System.Threading.Tasks.Task EnterBattle(BattleHandoff request,bool chained=false)
    {
        try
        {
            // The sound-effect voices the field left playing, which the battle silences after its entry phase.
            _fieldSounds.Clear();
            foreach (var child in Audio.GetChildren()) if (child is AudioStreamPlayer { Playing:true,Stream:{ } stream } player && !player.Bus.ToString().StartsWith("wol_music_",StringComparison.Ordinal)) _fieldSounds.Add(stream);
            if (DisplayServer.GetName()!="headless")
            {
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                if (NativeBattle!=request || Failure!="") return;
                using var image=GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb();
                _battleEntry=new(new(request.Entry,Campaign?.RandomSeed??0),ImageTexture.CreateFromImage(image)); _battleEntry.Completed+=BattleEntryCompleted; AddChild(_battleEntry);
            }
            // A chained battle replaces the finished battle scene and keeps the field retained beneath it.
            var change=request.Resume?(chained?SceneManager.SceneChangeMode.ReplaceActive:SceneManager.SceneChangeMode.Suspend):SceneManager.SceneChangeMode.Replace;
            await _scenes.ChangeScene("res://scenes/field/field.tscn",0,mode:change);
            if (_battleEntry!=null) _battleEntry.Loaded=true; else BattleEntryCompleted();
        }
        catch (Exception error) { FieldFailed("Native battle entry failed: "+error); }
    }
    /// <summary>The battle starts once its entry routine has returned. 800711a0 raises the battle fader
    /// (800b39c0(0, 2, ff, ff, ff)) and, unless battle flag 20 hands the screen to the battle's event script (800c3d48),
    /// releases it over 0x14 frames (800711c8). The fader's mode is the GPU blend rate its draw passes to GetTPage
    /// (800b3918 -> 80043a1c): rate 2 subtracts the colour, so the raised fader is a black screen. An installed event
    /// program releases it itself with OP1F (801e73d4); a formation installed without its event has no one to do so
    /// and keeps the scene visible.</summary>
    private void BattleEntryCompleted()
    {
        _battleEntry=null;
        if (Failure!="" || NativeBattle is not { } battle || !IsInstanceValid(FieldView) || FieldView!.ScriptEvents==null) return;
        bool scripted=FieldView.Encounter==null?FieldView.ScriptState?.Cinematic!=null:FieldView.BattleOwnsOpeningScreen && FieldView.ScriptState?.Cinematic is { EventInstalled:true };
        if (DisplayServer.GetName()!="headless" && (scripted || FieldView.Encounter!=null && !FieldView.BattleOwnsOpeningScreen))
        {
            var field=FieldView.Field;
            if (field.SetScreenColorEffect(new(1,1,1,1),1,CanvasItemMaterial.BlendModeEnum.Sub)!=Error.Ok) throw new InvalidOperationException("Cannot present the battle's opening fader.");
            field.ScreenEffect.Color=new(1,1,1,1);
            if (!scripted && field.SetScreenColorEffect(new(0,0,0,1),0x14*SceneTickHz/BattleEntryTransition.SourceHz,CanvasItemMaterial.BlendModeEnum.Sub,releaseWhenZero:true)!=Error.Ok) throw new InvalidOperationException("Cannot release the battle's opening fader.");
        }
        // 801e6d34 ends the entry phase 0x10 frames after the routine (800ccc58). 80071290 then silences every voice
        // that plays from the field's sound-effect set (8003a094 on 800595d0) unless the entry mode is 4, and frees
        // the set in every mode (8003852c).
        if (!battle.KeepsFieldSounds && _fieldSounds.Count>0)
        {
            var silenced=_fieldSounds.ToArray(); var timer=GetTree().CreateTimer(0x10/(double)BattleEntryTransition.SourceHz,processAlways:false);
            timer.Timeout+=()=> { if (NativeBattle==battle && Failure=="") foreach (var stream in silenced) Audio.StopSound(stream); };
        }
        _fieldSounds.Clear();
        Paused=false; ApplyCampaignHandoff();
    }
    private readonly System.Collections.Generic.List<AudioStream> _fieldSounds=new();
    private FieldReturnOverlay? _fieldReturn;
    public FieldReturnOverlay? FieldReturn=>_fieldReturn;
    private void DropBattleEntry()
    {
        if (_fieldReturn is { } returning && IsInstanceValid(returning)) returning.QueueFree();
        _fieldReturn=null;
        if (_battleEntry is { } entry && IsInstanceValid(entry)) { entry.Completed-=BattleEntryCompleted; entry.QueueFree(); }
        _battleEntry=null;
    }
    private async System.Threading.Tasks.Task ResumeCampaignField()
    {
        try
        {
            var saved=_nativeSuspendedField??throw new InvalidOperationException("The battle has no retained field.");
            var battle=FieldView??throw new InvalidOperationException("The battle scene has retired.");
            while (_scenes.IsTransitioning) await ToSignal(_scenes,SceneManager.SignalName.TransitionFinished);
            // 800a5884: the field program's start reads back the frame the battle last showed.
            ImageTexture? last=null;
            if (DisplayServer.GetName()!="headless")
            {
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                if (FieldView!=battle || Failure!="") return;
                using var image=GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb();
                last=ImageTexture.CreateFromImage(image);
            }
            battle.RetireTypedEvents();
            FieldView=saved.View; FieldId=saved.Field; FieldEntry=saved.Entry; SceneTickHz=saved.Hz; SceneTickAccumulator=saved.Accumulator;
            NativeBattle=null; _nativeSuspendedField=null; Audio.PresentationHz=SceneTickHz;
            var events=saved.View.ScriptEvents??throw new InvalidOperationException("The retained field lost its native program.");
            var handoff=saved.View.ScriptState!.BattleHandoff;
            if (!handoff.Finish(events,handoff.Receipt,BattleReturnMode)) throw new InvalidOperationException("The retained field rejected its battle return.");
            var returnMode=BattleReturnMode;
            if (last!=null) { _fieldReturn=new(returnMode,last); AddChild(_fieldReturn); }
            await _scenes.ChangeScene("",0,mode:SceneManager.SceneChangeMode.Resume);
            _scenes.RestorePresentationPoses(); events.Drain();
            if (Failure!="") return;
            if (_fieldReturn is { } overlay)
            {
                // 80071e58(0x20): the field's screen fader starts at black and is released over 0x20 field frames. The
                // usual return runs it under the dissolving battle frame; an OP49 return starts it after that frame has
                // faded alone (80078fb0, then 800791e4), with the field held until then.
                var field=saved.View.Field; int ticks=FieldReturnOverlay.Frames*saved.Hz/FieldReturnOverlay.SourceHz;
                field.FadeScreen(false,1); field.ScreenFade.Color=new(0,0,0,1);
                if (returnMode==BattleReturnMode.Reveal) field.FadeScreen(true,ticks);
                else
                {
                    var view=saved.View;
                    overlay.Completed+=()=> { if (_fieldReturn!=overlay) return; _fieldReturn=null; if (Failure!="" || FieldView!=view) return; view.Field.FadeScreen(true,ticks); Paused=false; ApplyCampaignHandoff(); };
                    return;
                }
                overlay.Completed+=()=> { if (_fieldReturn==overlay) _fieldReturn=null; };
            }
            Paused=false; ApplyCampaignHandoff();
        }
        catch (Exception error) { FieldFailed("Native battle return failed: "+error); }
    }
    private bool _mainMenuMissing;
    /// <summary>80059171 as the world map leaves it for the kernel menu (80071904..80071908).</summary>
    public const int WorldMapMenuMode=1;
    /// <summary>The main menu's one catalogue: on the disc path the disc's (<see cref="DiscMenuCatalogs"/>, the same tables
    /// the disc fields' owners read), on the converted reference its installed document.</summary>
    private bool PrepareMainMenu()
    {
        if (!DiscFields) return MainMenu.Prepare(_assets);
        var disc = DiscFieldView.Discs(DiscRoot).Disc(1);
        MainMenu.Prepare(DiscMenuCatalogs.For(disc).MainMenu); MainMenu.PrepareDrawing(disc); return true;
    }
    private void OpenFieldMainMenu(FieldView view,XenoFieldState state)
    {
        if (MainMenu.IsOpen) return;
        if (!PrepareMainMenu())
        {
            state.MainMenuRequested=false;
            if (!_mainMenuMissing) { _mainMenuMissing=true; GD.PushWarning("This installation predates the main menu; reinstall the discs to use it."); }
            return;
        }
        bool processing=view.Field.IsPhysicsProcessing();
        // 80078a98 hands the fe 99 word's low byte to the menu program (80059171); 800798bc chooses the body variant. The
        // world map's loop (80071904..80071914) writes 80059171 = 1 before the kernel menu 8001c634: saving is offered there.
        int mode=state.WorldMap!=null?WorldMapMenuMode:state.MenuMode&0xff;
        if (state.WorldMap!=null) view.WorldMapTasks?.MenuOpening(view.ScriptEvents!.World);
        if (MainMenu.Present(view.ScriptEvents!.World,MainMenuState.Variant(state),mode,()=>FieldMainMenuClosed(view,processing))!=Error.Ok) { state.MainMenuRequested=false; return; }
        if (DiscFields) GD.Print($"DISC_MENUS main_menu open map={state.WorldMap!=null} request_mode={mode} members={MainMenu.State.Members} leader={MainMenu.Catalog!.Names[MainMenu.State.Party[MainMenu.State.Member]]}");
        Paused=true; view.Field.SetPhysicsProcess(false);
    }
    /// <summary>8007a3fc: the request is cleared and the field loop continues with the frame after the button.</summary>
    public void FieldMainMenuClosed(FieldView owner,bool processing)
    {
        if (FieldView!=owner || owner.ScriptState is not { } state || owner.ScriptEvents==null) return;
        state.MainMenuRequested=false;
        if (state.WorldMap!=null) owner.WorldMapTasks?.MenuClosed(owner.ScriptEvents.World);
        // Buttons held through the menu were already down on the previous pad read: they are not new presses.
        state.Input.Raw=SourceButtons();
        owner.Field.SetPhysicsProcess(processing); _scenes.RestorePresentationPoses(); Paused=false;
    }

    public void FieldShopFinished(FieldView owner,in PresentationReceipt receipt)
    {
        if (FieldView!=owner || owner.ScriptEvents is not { } events || owner.ScriptState?.Shop is not { } shop || shop.Receipt!=receipt) return;
        try
        {
            if (!shop.Finish(events,receipt)) return;
            _scenes.RestorePresentationPoses();events.Drain();
            if (Failure=="") { Paused=false;ApplyCampaignHandoff(); }
        }
        catch (Exception error) { FieldFailed("Native merchant completion failed: "+error); }
    }

    public void FieldGearShopFinished(FieldView owner,in PresentationReceipt receipt)
    {
        if(FieldView!=owner || owner.ScriptEvents is not { } events || owner.ScriptState?.GearShop is not { } shop || shop.Receipt!=receipt)return;
        try
        {
            if(!shop.Finish(events,receipt))return;
            _scenes.RestorePresentationPoses();events.Drain();if(Failure==""){Paused=false;ApplyCampaignHandoff();}
        }
        catch(Exception error){FieldFailed("Gear merchant completion failed: "+error);}
    }

    public void FieldPartyOrganizationFinished(FieldView owner,in PresentationReceipt receipt)
    {
        if(FieldView!=owner || owner.ScriptEvents is not { } events || owner.ScriptState?.PartyOrganization is not { } organization || organization.Receipt!=receipt)return;
        try
        {
            if(!organization.Finish(events,receipt))return;
            if(organization.Changed)owner.PartyReorganized();
            _scenes.RestorePresentationPoses();events.Drain();if(Failure==""){Paused=false;ApplyCampaignHandoff();}
        }
        catch(Exception error){FieldFailed("Party organisation completion failed: "+error);}
    }

    public void FieldNameEntryFinished(FieldView owner,in PresentationReceipt receipt)
    {
        if(FieldView!=owner || owner.ScriptEvents is not { } events || owner.ScriptState?.NameEntry is not { } names || names.Receipt!=receipt)return;
        try
        {
            if(!names.Finish(events,receipt))return;
            _scenes.RestorePresentationPoses();events.Drain();if(Failure==""){Paused=false;ApplyCampaignHandoff();}
        }
        catch(Exception error){FieldFailed("Name-entry completion failed: "+error);}
    }

    public void CancelFieldMovie(FieldView owner,in PresentationReceipt receipt)
    {
        if (_nativeMovieOwner!=owner || _nativeMovieReceipt!=receipt) return;
        _nativeMovieOwner=null; _nativeMovieReceipt=null;
        if (MovieOverlay!=null)
        {
            if (MovieOverlay.GetChildCount()>0 && MovieOverlay.GetChild(0) is MovieView movie) { movie.Leaving=true; if (IsInstanceValid(movie.Player)) movie.Player.Stop(); }
            MovieOverlay.QueueFree(); MovieOverlay=null;
        }
        owner.Visible=true; if (Failure=="") Paused=false;
    }
    public void FieldMovieFinished(PresentationReceipt receipt)
    {
        var owner=_nativeMovieOwner;
        if (_nativeMovieReceipt!=receipt || owner?.ScriptEvents is not { } events || owner.ScriptState is not { } state || state.Movie.Active==null || state.Movie.Receipt!=receipt) return;
        try
        {
            if (!state.Movie.Finish(events,receipt)) return;
            _nativeMovieOwner=null; _nativeMovieReceipt=null;
            MovieOverlay?.QueueFree(); MovieOverlay=null;
            _scenes.RestorePresentationPoses(); owner.Visible=true; events.Drain();
            if (Failure=="") { Paused=false; ApplyCampaignHandoff(); }
        }
        catch (Exception error) { FieldFailed("Native movie completion failed: "+error); }
    }
}
