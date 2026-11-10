using System;
using Godot;
using Wol.Engine;
using Wol.Engine.Flow;

namespace Xeno;

public partial class TitleLoop
{
    public XenoWorld? Campaign { get; internal set; }
    public BattleHandoff? NativeBattle { get; private set; }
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
            if (view.BattleReturnToTitle) { _startupAction="title.return";ReturnToTitle();return; }
            var battle=NativeBattle??throw new InvalidOperationException("A native combat return has no campaign handoff.");
            if (battle.Resume) { Paused=true;_=ResumeCampaignField();return; }
            var destination=battle.Return??throw new InvalidOperationException("The battle has no terminal destination.");
            view.RetireTypedEvents();
            ChangeField(destination.WorldMap.HasValue?destination.Field&0x3fff:destination.Field,destination.Entry,destination.WorldMap);return;
        }
        if (state.Cinematic?.ReturnReceipt!=null)
        {
            if (state.Cinematic.ReturnToTitle) { _startupAction="title.return"; ReturnToTitle(); return; }
            if (NativeBattle is not { } battle) throw new InvalidOperationException("A native battle return has no owning field invocation.");
            var explicitDestination=state.Cinematic.ReturnDestination;
            if (!explicitDestination.HasValue && battle.Resume) { Paused=true; _=ResumeCampaignField(); return; }
            var destination=explicitDestination??battle.Return??throw new InvalidOperationException("The battle has no terminal destination.");
            ChangeField(destination.WorldMap.HasValue?destination.Field&0x3fff:destination.Field,destination.Entry,destination.WorldMap); return;
        }
        if (state.BattleHandoff.Active is { } request)
        {
            if (NativeBattle!=null || _nativeSuspendedField!=null) throw new InvalidOperationException("A native battle invocation is already active.");
            if (!_assets.ResolvedAssets.ContainsKey($"battle.{request.Field}.{request.Formation}")) throw new InvalidOperationException($"Missing installed battle geometry: field={request.Field}, formation={request.Formation}.");
            if (request.Resume) _nativeSuspendedField=(view,FieldId,FieldEntry,SceneTickHz,SceneTickAccumulator);
            else view.RetireTypedEvents();
            NativeBattle=request; FieldView=null; PresentationPrepared=false; SceneTickAccumulator=0; Paused=true;
            _=EnterBattle(request);
            return;
        }
        if (state.Battling.Active is { } battling)
        {
            // The Battling program (kernel module 4) has no native owner yet; see BATTLING_SPEC milestones.
            FieldFailed($"Battling is not implemented: launch={battling.Launch}, rule={battling.Rule}, Gears {battling.PlayerGear} vs {battling.OpponentGear}, rounds={battling.Rounds}, level={battling.Level}.");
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
            OpenSaveSlots(true); return;
        }
        // 800789b8: the field loop serves the menu button's request and stands still until the menu returns.
        if (MainMenuState.Dispatchable(state) && state.Transition.Phase==FieldTransitionPhase.Idle) { OpenFieldMainMenu(view,state); return; }
        if (state.Transition.Phase==FieldTransitionPhase.Ready)
        {
            var destination=state.Transition.Destination;
            ChangeField(destination.WorldMap.HasValue?destination.Field&0x3fff:destination.Field,destination.Entry,destination.WorldMap);
        }
    }
    private BattleEntryOverlay? _battleEntry;
    private (AudioStream Stream,string Key,float Volume)? _fieldMusic;
    private int _fieldMusicStopTicks;
    private bool _battleStoppedMusic;
    /// <summary>The field's last music command, so a battle that stopped it can start it again on return.</summary>
    public void FieldMusicChanged(AudioStream? stream,string key,float volume) { if (NativeBattle==null) _fieldMusic=stream==null?null:(stream,key,volume); }
    /// <summary>Runs the battle program's entry routine (800b8098) over the scene change. The routine draws the screen
    /// the field last showed, so that frame is read back first; a headless run has no frame and changes scene at once.</summary>
    private async System.Threading.Tasks.Task EnterBattle(BattleHandoff request)
    {
        try
        {
            _battleStoppedMusic=false; _fieldMusicStopTicks=0;
            if (DisplayServer.GetName()!="headless")
            {
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                if (NativeBattle!=request || Failure!="") return;
                using var image=GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb();
                _battleEntry=new(new(request.Entry,Campaign?.RandomSeed??0),ImageTexture.CreateFromImage(image)); _battleEntry.Completed+=BattleEntryCompleted; AddChild(_battleEntry);
            }
            await _scenes.ChangeScene("res://scenes/field/field.tscn",0,mode:request.Resume?SceneManager.SceneChangeMode.Suspend:SceneManager.SceneChangeMode.Replace);
            if (_battleEntry!=null) _battleEntry.Loaded=true; else BattleEntryCompleted();
        }
        catch (Exception error) { FieldFailed("Native battle entry failed: "+error); }
    }
    /// <summary>The battle starts once its entry routine has returned. 800711a0 leaves the screen under an additive
    /// white fader and, unless the battle's flag 20 hands the screen to its event script (800c3d48), releases it over
    /// 14 frames. The field's music is stopped when the entry phase ends, 10 frames later (801e6d34, 800712a4),
    /// except after entry mode 4.</summary>
    private void BattleEntryCompleted()
    {
        _battleEntry=null;
        if (Failure!="" || NativeBattle is not { } battle || !IsInstanceValid(FieldView) || FieldView!.ScriptEvents==null) return;
        if (DisplayServer.GetName()!="headless" && FieldView.Encounter!=null && !FieldView.BattleOwnsOpeningScreen)
        {
            var field=FieldView.Field;
            if (field.SetScreenColorEffect(new(1,1,1,1),1,CanvasItemMaterial.BlendModeEnum.Add)!=Error.Ok) throw new InvalidOperationException("Cannot present the battle's opening fader.");
            field.ScreenEffect.Color=new(1,1,1,1);
            if (field.SetScreenColorEffect(new(0,0,0,1),0x14*SceneTickHz/BattleEntryTransition.SourceHz,CanvasItemMaterial.BlendModeEnum.Add,releaseWhenZero:true)!=Error.Ok) throw new InvalidOperationException("Cannot release the battle's opening fader.");
        }
        if (!battle.KeepsFieldMusic) _fieldMusicStopTicks=0x10*SceneTickHz/BattleEntryTransition.SourceHz;
        Paused=false; ApplyCampaignHandoff();
    }
    private void AdvanceBattleEntryPhase()
    {
        if (_fieldMusicStopTicks==0 || NativeBattle==null || --_fieldMusicStopTicks!=0) return;
        Audio.StopMusic(); _battleStoppedMusic=true;
    }
    private void DropBattleEntry()
    {
        if (_battleEntry is { } entry && IsInstanceValid(entry)) { entry.Completed-=BattleEntryCompleted; entry.QueueFree(); }
        _battleEntry=null; _fieldMusicStopTicks=0; _battleStoppedMusic=false;
    }
    private async System.Threading.Tasks.Task ResumeCampaignField()
    {
        try
        {
            var saved=_nativeSuspendedField??throw new InvalidOperationException("The battle has no retained field.");
            var battle=FieldView??throw new InvalidOperationException("The battle scene has retired.");
            while (_scenes.IsTransitioning) await ToSignal(_scenes,SceneManager.SignalName.TransitionFinished);
            battle.RetireTypedEvents();
            FieldView=saved.View; FieldId=saved.Field; FieldEntry=saved.Entry; SceneTickHz=saved.Hz; SceneTickAccumulator=saved.Accumulator;
            NativeBattle=null; _nativeSuspendedField=null; Audio.PresentationHz=SceneTickHz;
            // The field's music was stopped with its sound bank (800712a4); the returning field starts it again.
            _fieldMusicStopTicks=0;
            if (_battleStoppedMusic && _fieldMusic is { } music && Audio.PlayMusic(music.Stream,music.Key,music.Volume)!=Error.Ok) throw new InvalidOperationException("The retained field lost its music.");
            _battleStoppedMusic=false;
            var events=saved.View.ScriptEvents??throw new InvalidOperationException("The retained field lost its native program.");
            var handoff=saved.View.ScriptState!.BattleHandoff;
            if (!handoff.Finish(events,handoff.Receipt)) throw new InvalidOperationException("The retained field rejected its battle return.");
            await _scenes.ChangeScene("",0,mode:SceneManager.SceneChangeMode.Resume);
            _scenes.RestorePresentationPoses(); events.Drain();
            if (Failure=="") { Paused=false; ApplyCampaignHandoff(); }
        }
        catch (Exception error) { FieldFailed("Native battle return failed: "+error); }
    }
    private bool _mainMenuMissing;
    private void OpenFieldMainMenu(FieldView view,XenoFieldState state)
    {
        if (MainMenu.IsOpen) return;
        if (!MainMenu.Prepare(_assets))
        {
            state.MainMenuRequested=false;
            if (!_mainMenuMissing) { _mainMenuMissing=true; GD.PushWarning("This installation predates the main menu; reinstall the discs to use it."); }
            return;
        }
        bool processing=view.Field.IsPhysicsProcessing();
        // 80078a98 hands the fe 99 word's low byte to the menu program; 800798bc chooses the body variant.
        if (MainMenu.Present(view.ScriptEvents!.World,MainMenuState.Variant(state),state.MenuMode&0xff,()=>FieldMainMenuClosed(view,processing))!=Error.Ok) { state.MainMenuRequested=false; return; }
        Paused=true; view.Field.SetPhysicsProcess(false);
    }
    /// <summary>8007a3fc: the request is cleared and the field loop continues with the frame after the button.</summary>
    public void FieldMainMenuClosed(FieldView owner,bool processing)
    {
        if (FieldView!=owner || owner.ScriptState is not { } state || owner.ScriptEvents==null) return;
        state.MainMenuRequested=false;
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
