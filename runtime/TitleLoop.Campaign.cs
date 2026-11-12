using System;
using Godot;
using Wol.Engine;
using Wol.Engine.Flow;

namespace Xeno;

public partial class TitleLoop
{
    public XenoWorld? Campaign { get; internal set; }
    /// <summary>The return mode of the battle that last handed the campaign back to a field (event OP49, 8005942c).</summary>
    public BattleReturnMode BattleReturnMode { get; private set; }
    private WorldMapArrival? _worldMapArrival;

    /// <summary>The map loop's requests after each map frame: its random battle (80071774) goes to the one battle entry
    /// (the battle reads its formation from the block the map chose, BattleHandoff.Encounters); the menu button opens the
    /// kernel menu when the map serves it (80071890..80071978); an exit leaves for its field.</summary>
    private void ApplyWorldMapHandoff()
    {
        var view=WorldMapView;
        if (!IsInstanceValid(view) || view!.State is not { } state) return;
        if (state.BattleHandoff.Active is { } request) { if (DiscBattleRequest==null) StartDiscBattle(request); return; }
        // 80071890..80071978: the map serves its request on the same frame or drops it (travel on foot: mode 1).
        if (state.WorldMap is { } map && state.MainMenuRequested && !(map.MenuDispatchable(1) && state.Transition.Phase==FieldTransitionPhase.Idle)) state.MainMenuRequested=false;
        if (MainMenuState.Dispatchable(state) && state.Transition.Phase==FieldTransitionPhase.Idle) { OpenMapMainMenu(view,state); return; }
        if (state.Transition.Phase==FieldTransitionPhase.Ready)
        {
            var destination=state.Transition.Destination;
            if (destination.WorldMap.HasValue) ChangeField(destination.Field&0x3fff,destination.Entry,destination.WorldMap);
            else if (_fieldChange==null) BeginFieldChange(view.Field,null,destination);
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

    private async System.Threading.Tasks.Task EnterBattling()
    {
        try { await _scenes.ChangeScene("res://scenes/battling/battling.tscn",0,mode:SceneManager.SceneChangeMode.Suspend); }
        catch (Exception error) { FieldFailed("Battling entry failed: "+error); }
    }

    /// <summary>The kernel's text (font, system text) as the kept field left it resident: the Battling program's text
    /// windows draw through the same kernel renderer.</summary>
    public Xeno.Field.IFieldTextSource? BattlingText=>_discBattlingField?.View.Host.Text;

    /// <summary>The Battling program left (80085d44 -> 800851d4): the field resumes behind its fe 7f with the result byte
    /// 80050622 for fe c0.</summary>
    public void FinishBattling(BattlingMode mode, byte result)
    {
        if (ActiveBattling==null || _discBattlingField==null) throw new InvalidOperationException("No Battling bout is active.");
        _=ResumeDiscFieldFromBattling(result);
    }

    /// <summary>80059171 as the world map leaves it for the kernel menu (80071904..80071908).</summary>
    public const int WorldMapMenuMode=1;
    /// <summary>The main menu's one catalogue: the disc's (<see cref="DiscMenuCatalogs"/>, the same tables the fields' owners read).</summary>
    private void PrepareMainMenu()
    {
        var disc = DiscFieldView.Discs(DiscRoot).Disc(1);
        MainMenu.Prepare(DiscMenuCatalogs.For(disc).MainMenu); MainMenu.PrepareDrawing(disc);
    }
    private void OpenMapMainMenu(WorldMapView view,XenoFieldState state)
    {
        if (MainMenu.IsOpen) return;
        PrepareMainMenu();
        bool processing=view.Field.IsPhysicsProcessing(); var world=view.World!;
        // The world map's loop (80071904..80071914) writes 80059171 = 1 before the kernel menu 8001c634: saving is offered there.
        view.Tasks?.MenuOpening(world);
        if (MainMenu.Present(world,MainMenuState.Variant(state),WorldMapMenuMode,()=>MapMainMenuClosed(view,processing))!=Error.Ok) { state.MainMenuRequested=false; return; }
        GD.Print($"DISC_MENUS main_menu open map=True request_mode={WorldMapMenuMode} members={MainMenu.State.Members} leader={MainMenu.Catalog!.Names[MainMenu.State.Party[MainMenu.State.Member]]}");
        Paused=true; view.Field.SetPhysicsProcess(false);
    }
    /// <summary>80075d0c: the request is cleared and the map loop continues with the frame after the button.</summary>
    private void MapMainMenuClosed(WorldMapView owner,bool processing)
    {
        if (WorldMapView!=owner || owner.State is not { } state) return;
        state.MainMenuRequested=false;
        owner.Tasks?.MenuClosed(owner.World!);
        // Buttons held through the menu were already down on the previous pad read: they are not new presses.
        state.Input.Raw=SourceButtons();
        owner.Field.SetPhysicsProcess(processing); _scenes.RestorePresentationPoses(); Paused=false;
    }
}
