using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wol.Engine;
using Wol.Engine.Audio;
using Wol.Engine.Display;

namespace Xeno;

/// <summary>Game presentation adapter. All translated disc control flow executes in WoL.</summary>
public partial class TitleLoop : Node
{
    [Signal] public delegate void NewGameRequestedEventHandler();
    public const string Preferences = "user://settings.cfg";
    private static readonly StringName AcceptAction = "ui_accept", CancelAction = "ui_cancel", JumpAction = "field_jump", MediumAction = "battle_medium", UpAction = "ui_up", RightAction = "ui_right", DownAction = "ui_down", LeftAction = "ui_left";
    public bool Paused, TitleConfirmConsumed, PresentationPrepared;
    public int SoundMode, FieldId = -1, FieldEntry, SceneTickHz = 60;
    public bool FieldGearGraphics { get; private set; }
    /// <summary>0x80071b9c: the story map for arrival modes below 8 is chosen by progress against the program's thresholds
    /// (0x8009b566). Disc 1 and Disc 2 carry the same world-map program and map files, so the map reads Disc 1.</summary>
    public const int WorldMapDisc = 1;
    /// <summary>The world map's field number (0x400): 56 names it, map exits leave it.</summary>
    public const int WorldMapField = 1024;
    /// <summary>The map record the map loads (0x80071b9c): by progress for modes below 8, the cutscene mode's own record for
    /// 8..18 (kept while that mode runs).</summary>
    public int WorldMapConfiguration => _worldMapRecord ?? _assets.WorldMapProgram(WorldMapDisc).Configuration(Campaign?.Variables.Read(0,false)??0);
    private int? _worldMapRecord;
    public float Volume = 1;
    public bool Stereo => SoundMode != 2;
    public readonly AudioEffectStereoEnhance SoundWidth = new();
    public string Failure = "";
    public FieldView? FieldView;
    public AudioDirector Audio = null!;
    public ShopMenu Shop = null!;
    public GearShopMenu GearShop = null!;
    public PartyOrganizationMenu PartyOrganization = null!;
    public NameEntryMenu NameEntry = null!;
    public MainMenu MainMenu = null!;
    public AcceptDialog? FailureDialog;
    public CanvasLayer? MovieOverlay;
    public double SceneTickAccumulator;
    private string _startupAction = "boot";
    /// <summary>The kernel's battle mode (8001b6c4) answers end byte 0x81 by selecting field 490, the title field, as the
    /// next field with result byte 1 (8001b7d0..8001b808); 8007908c then gives that field music 14.</summary>
    public const string GameOverMusic = "14";
    private bool _titleAfterDefeat;
    private bool _titleExtraAmvNext;
    private XenogearsAssets _assets = null!;
    private SceneManager _scenes = null!;
    public void FieldFailed(string detail)
    {
        Failure = detail; Paused = true; DropBattleEntry(); DropFieldChange(); if (IsInstanceValid(FieldView)) FieldView!.Field.SetPhysicsProcess(false); GD.PushError(detail);
        if (DisplayServer.GetName() == "headless") return;
        if (FailureDialog == null)
        {
            FailureDialog = new AcceptDialog { Title = "Scene could not continue" }; FailureDialog.GetOkButton().Text = "Return to title"; FailureDialog.Confirmed += ReturnToTitle; FailureDialog.Canceled += ReturnToTitle; AddChild(FailureDialog);
        }
        FailureDialog.DialogText = "This development build cannot continue this scene yet.\n\n" + detail; FailureDialog.PopupCentered(new Vector2I(720, 180));
    }
    public void ReturnToTitle()
    {
        CloseSaveSlots(); _loadedCheckpoint = null; RetireTitle();
        if (IsInstanceValid(FieldView)) FieldView!.RetireTypedEvents();
        if (_nativeSuspendedField is { } suspended && IsInstanceValid(suspended.View)) suspended.View.RetireTypedEvents();
        _nativeSuspendedField=null; Campaign=null; NativeBattle=null; _nativeMovieOwner=null; _nativeMovieReceipt=null; DropBattleEntry(); DropFieldChange();
        if (_battlingSuspendedField is { } bout && IsInstanceValid(bout.View)) bout.View.RetireTypedEvents();
        _battlingSuspendedField=null; _discBattlingField=null; ActiveBattling=null;

        for (int channel = 0; channel < 8; channel++) Audio.StopSound(channel);
        // 800790a8: a field that starts with battle result 1 frees the piece an encounter kept (80085eec).
        Audio.StopMusic(); Audio.DiscardSuspendedMusic();
        FieldId = -1; FieldGearGraphics=false; FieldEntry = 0; FieldView = null; DiscField = null; DiscBattle = null; DiscBattleRequest = null; _discSuspendedField = null; _discSuspendedMap = null; Failure = ""; Paused = false; TitleConfirmConsumed = false; SceneTickAccumulator = 0;
        if (MovieOverlay != null) { MovieOverlay.QueueFree(); MovieOverlay = null; }
        _ = _scenes.ChangeScene("res://scenes/startup.tscn", 0);
    }
    /// <summary>
    /// The single switch for the disc path: fields load from the copied disc and run their original scripts
    /// (<see cref="DiscFieldView"/>) instead of installed converted events. On with XENO_DISC_FIELDS=1 or the user
    /// argument --disc-fields; the copy install's root is <see cref="DiscRoot"/> (--disc-root=PATH).
    /// </summary>
    public static bool DiscFields = OS.GetEnvironment("XENO_DISC_FIELDS") == "1" || Array.Exists(OS.GetCmdlineUserArgs(), a => a == "--disc-fields");
    public static string DiscRoot = Array.Find(OS.GetCmdlineUserArgs(), a => a.StartsWith("--disc-root=", StringComparison.Ordinal))?[12..] ?? ProjectSettings.GlobalizePath("user://xenogears/");
    /// <summary>Field frames per second on the disc path: the field loop runs every second vertical blank (30 Hz),
    /// the rate the converter also used (presentation_hz 30).</summary>
    public const int DiscFieldHz = 30;
    /// <summary>The one sound service on the disc path (the installed OGG streams are not used there).</summary>
    public Xeno.Sound.XenoSound DiscSound() => _assets.Sound(DiscFieldView.Discs(DiscRoot).Disc(1));
    public DiscFieldView? DiscField;

    public void DiscFieldReady(DiscFieldView view)
    {
        DiscField = view; SceneTickHz = DiscFieldHz; SceneTickAccumulator = 0; Audio.PresentationHz = SceneTickHz; Paused = false;
        // 800a5c40 after the load: the old frame is drawn over the new field's first frames (modes 2 to 5); mode 5 first
        // moves it into the new field's VRAM at (320,255). The fade-in itself is the field's screen layer (DiscFieldView).
        if (_fieldChange is { Phase: FieldChangeOverlay.Stage.Loading } change)
        {
            if (change.Mode == 5 && change.Picture is { } old)
            {
                using var frame = old.GetImage(); var written = view.Vram.WriteOldFrame(frame);
                if (written != Error.Ok) { FieldFailed("The mode-5 field change could not move the old frame: " + written); return; }
            }
            if (change.Mode == 1) change.Enter(view.Field, SceneTickHz); else change.Entered();
        }
    }

    public void ChangeField(int id, int entry = 0, WorldMapArrival? worldMap = null)
    {
        if (DiscFields && (id & 0x3fff) != WorldMapField)   // the world map is the one world-map owner's (FieldView.LoadWorldMap)
        {
            RetireTitle(); DiscField = null; DiscBattle = null; FieldId = id & 0x3fff; FieldEntry = entry; FieldView = null; SceneTickAccumulator = 0; Paused = true;
            _ = _scenes.ChangeScene("res://scenes/field/disc_field.tscn", 0);
            return;
        }
        RetireTitle();
        if (IsInstanceValid(FieldView)) FieldView!.RetireTypedEvents();
        if(_nativeSuspendedField is { } retained) {retained.View.RetireTypedEvents();_nativeSuspendedField=null;}
        DropBattleEntry(); _worldMapArrival=worldMap; NativeBattle=null;
        _worldMapRecord=(id&0x3fff)==WorldMapField && worldMap is { } cut && (cut.Mode&0x7fff)>=8 ? _assets.WorldMapProgram(WorldMapDisc).MapRecord(cut.Mode,Campaign?.Variables.Read(0,false)??0) : null; FieldGearGraphics=(id&0xc000)!=0; FieldId=id&0x3fff; FieldEntry=entry; FieldView=null; PresentationPrepared=false;
        SceneTickAccumulator=0; Paused=true;
        _ = _scenes.ChangeScene("res://scenes/field/field.tscn",0);
    }

    public void FieldReady(FieldView view)
    {
        try
        {
            int progress=Campaign?.Variables.Read(0,false)??0;
            if (NativeBattle==null && FieldId==WorldMapField)
            {
                // The world map runs its own tasks over the live campaign (WorldMapTasks); there is no event program.
                SceneTickHz=30;
                if (!Mathf.IsEqualApprox(view.Field.PresentationHz,SceneTickHz)) throw new InvalidOperationException("The world map is not a 30 Hz scene.");
                view.LoadWorldMap(Campaign??throw new InvalidOperationException("The world map needs the live campaign."),WorldMapDisc,WorldMapConfiguration,FieldEntry,_worldMapArrival);
            }
            else
            {
                string key=NativeBattle.HasValue?NativeBattleKey+".cinematic":$"field.{FieldId}.events";
                string selected=_assets.ResolvedAssets.ContainsKey(key+"."+progress)?key+"."+progress:key;
                if (!_assets.ResolvedAssets.TryGetValue(selected,out string? path)) throw new InvalidOperationException("Missing installed native event catalog: "+selected);
                using var program=System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsBytes(path));
                var source=program.RootElement;
                if (source.TryGetProperty("errors",out var errors) && errors.GetArrayLength()!=0) throw new InvalidOperationException("The installed field event catalog is incomplete.");
                SceneTickHz=source.GetProperty("presentation_hz").GetInt32();
                if (SceneTickHz is not (30 or 60) || !Mathf.IsEqualApprox(view.Field.PresentationHz,SceneTickHz)) throw new InvalidOperationException("Installed event/presentation clocks disagree.");
                if (Campaign!=null && source.GetProperty("source").TryGetProperty("initial_progress",out var expected) && expected.ValueKind==System.Text.Json.JsonValueKind.Number && expected.GetInt32()!=progress) throw new InvalidOperationException("The installed scene does not match the current story progress.");
                if (source.GetProperty("source").TryGetProperty("native_combat",out var nativeCombat) && nativeCombat.GetBoolean())
                {
                    var request=NativeBattle??throw new InvalidOperationException("Native combat has no campaign handoff.");
                    using var combat=System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsBytes(_assets.ResolvedAssets[NativeBattleKey+".combat"]));
                    view.LoadBattle(source,combat.RootElement,Campaign??throw new InvalidOperationException("Native combat has no campaign."),request.RunsPartyEntry);
                }
                else view.LoadTypedEvents(source,Campaign,_loadedCheckpoint);
            }
            _loadedCheckpoint=null; Campaign=view.ScriptEvents!.World;
            if (NativeBattle==null) Campaign.Variables.Write(2,FieldEntry);
            FieldView=view; SceneTickAccumulator=0; Audio.PresentationHz=SceneTickHz;
            view.Field.Visible=true; view.Visible=true;
            view.ScriptEvents.Drain();
            if (_worldMapArrival is { } arrival)
            {
                view.ScriptState!.WorldMapArrival=arrival;
                var scene=view.Field;
                if (scene.SetCameraGeometry(scene.CameraDistance,scene.Camera.Fov,arrival.CameraYaw*Mathf.Tau/4096,Mathf.RadToDeg(scene.OrbitPitch),scene.SpriteNearClip)!=Error.Ok) throw new InvalidOperationException("The native map rejected its arrival camera.");
                var target=scene.Actors[scene.PlayerId].GlobalPosition;
                scene.SnapCamera(Wol.Engine.World.CameraPart.Eye,target+scene.CameraOffset);
                scene.SnapCamera(Wol.Engine.World.CameraPart.Target,target+new Vector3(0,.5f,0));
                _worldMapArrival=null;
            }
            // 800a5c40 starts the new field's fade-in (and, in modes 2 to 5, draws the old frame over its first frames).
            if (NativeBattle==null && _fieldChange is { Phase:FieldChangeOverlay.Stage.Loading } change)
            {
                // Mode 5 (800a62a4) moves the old frame into the new field's VRAM at (320,255) before its first frames.
                if (change.Mode==5 && change.Picture is { } old && view.Vram is { } vram)
                {
                    using var frame=old.GetImage(); var written=vram.WriteOldFrame(frame);
                    if (written!=Error.Ok) throw new InvalidOperationException("The mode-5 field change could not move the old frame: "+written);
                }
                change.Enter(view.Field,SceneTickHz);
            }
            // A battle stays halted under its entry routine, which resumes it (800b8098 returns before the battle runs).
            if (NativeBattle==null) { Paused=false; ApplyCampaignHandoff(); }
        }
        catch (Exception error) { FieldFailed($"Cannot enter installed native scene {FieldId}: "+error); }
    }

    public override void _Ready()
    {
        _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); _scenes = GetNode<SceneManager>("/root/SceneManager"); Audio = new AudioDirector(); AddChild(Audio); Shop = new ShopMenu(); AddChild(Shop); GearShop = new GearShopMenu(); AddChild(GearShop); PartyOrganization = new PartyOrganizationMenu(); AddChild(PartyOrganization); NameEntry = new NameEntryMenu(); AddChild(NameEntry); MainMenu = new MainMenu { SaveSlots=this }; AddChild(MainMenu);
        using var config = new ConfigFile(); if (config.Load(Preferences) == Error.Ok)
        {
            SoundMode = Math.Clamp(config.GetValue("audio", "mode", 0).AsInt32(), 0, 2); Volume = Mathf.Clamp(config.GetValue("audio", "volume", 1f).AsSingle(), 0, 1);
        }
        AudioServer.AddBusEffect(0, SoundWidth); ApplyAudio();
    }
    public override void _ExitTree()
    {
        Paused = true;
        RetireTitle();
    }
    public void Start()
    {
        if (Title != null || Campaign!=null || _assets.Failure != "") return;
        if (DiscFields) { StartDiscTitle(); return; }
        try
        {
            using var program = System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsBytes(_assets.ResolvedAssets["title_events"]));
            Title = new(program.RootElement, this, _titleExtraAmvNext);
            SceneTickHz = Title.Hz; SceneTickAccumulator = 0; Audio.PresentationHz = SceneTickHz;
            bool returning = _startupAction == "title.return"; _startupAction = "boot";
            bool lost = _titleAfterDefeat; _titleAfterDefeat = false;
            Title.Start(returning); ApplyTitleHandoff();
            // 8007908c: a field that starts with battle result 1 takes music 14 instead of its own piece, and the
            // title field has none. It plays until the title script's `75 ff 80` in front of the menu.
            if (returning && lost)
            {
                if (DiscFields) DiscSound().PlayMusic(int.Parse(GameOverMusic, System.Globalization.CultureInfo.InvariantCulture));
                else if (_assets.AudioAsset("music", GameOverMusic) is { } music) { if (Audio.PlayMusic(music, GameOverMusic) != Error.Ok) throw new InvalidOperationException("Cannot play the music of a lost battle."); }
                else GD.PushWarning("This installation predates the music of a lost battle; reinstall the discs to hear it.");
            }
        }
        catch (Exception error) { FieldFailed("Cannot load the typed title sequence: " + error.Message); }
    }
    public override void _PhysicsProcess(double delta)
    {
        AdvancePlayTime(delta);
        // While a menu module owns the pad the driver still reads it every vertical blank (DiscMenuOpen: the field waits).
        if (DiscFields && _discMenuOwner is { } menuField && IsInstanceValid(menuField) && menuField.State != null) menuField.State.Input.Track(SourceButtons());
        if (Paused || Failure != "" || GetTree().Paused) return;
        if (Title != null && FieldId < 0)
        {
            SceneTickAccumulator += delta * SceneTickHz;
            while (SceneTickAccumulator >= 1 - .000001 && Title != null && FieldId < 0 && !Paused && !GetTree().Paused)
            {
                SceneTickAccumulator -= 1;
                Title.SetInput((Input.IsActionPressed(AcceptAction) ? 0x20 : 0) | (Input.IsActionPressed(CancelAction) ? 0x40 : 0) | (Input.IsActionPressed(UpAction) ? 0x1000 : 0) | (Input.IsActionPressed(RightAction) ? 0x2000 : 0) | (Input.IsActionPressed(DownAction) ? 0x4000 : 0) | (Input.IsActionPressed(LeftAction) ? 0x8000 : 0));
                Title.AdvanceTick(); ApplyTitleHandoff();
            }
            return;
        }
        if (DiscFields && IsInstanceValid(DiscBattle))
        {
            try
            {
                SceneTickAccumulator += delta * SceneTickHz;
                while (SceneTickAccumulator >= 1 - .000001 && !Paused && !GetTree().Paused && IsInstanceValid(DiscBattle)) { SceneTickAccumulator -= 1; DiscBattle!.Tick(SourceButtons()); }
            }
            catch (Exception error) { FieldFailed("Disc battle tick failed: " + error.Message); }
            return;
        }
        if (DiscFields && IsInstanceValid(DiscField))
        {
            try
            {
                SceneTickAccumulator += delta * SceneTickHz;
                while (SceneTickAccumulator >= 1 - .000001 && !Paused && !GetTree().Paused && IsInstanceValid(DiscField))
                {
                    SceneTickAccumulator -= 1; DiscField!.Tick(SourceButtons());
                }
            }
            catch (Exception error) { FieldFailed("Disc field tick failed: " + error.Message + "\n" + error.StackTrace); }
            return;
        }
        if (!IsInstanceValid(FieldView) || FieldView!.ScriptEvents==null) return;
        try
        {
            SceneTickAccumulator+=delta*SceneTickHz;
            while (SceneTickAccumulator>=1-.000001 && !Paused && !GetTree().Paused && IsInstanceValid(FieldView) && FieldView!.ScriptEvents!=null)
            {
                SceneTickAccumulator-=1;
                FieldView.SetSourceInput(SourceButtons()); Audio.AdvancePresentation(); FieldView.AdvanceSourceTick();
                ApplyCampaignHandoff();
            }
        }
        catch (Exception error) { FieldFailed("Native scene tick failed: "+error); }
    }

    /// <summary>The held pad word in the original layout; 0x10 is the menu button.</summary>
    private static readonly StringName GuardAction = "field_camera_left", ShotAction = "field_camera_right", L2Action = "field_l2", R2Action = "field_r2", StartAction = "field_start", SelectAction = "field_select";
    /// <summary>The Battling pad word (80076884): triangle 0x10 attack A, circle 0x20 attack B, cross 0x40 boost, square 0x80
    /// jump, L1 0x04 guard, R1 0x08 ether shot and the d-pad, on the shared actions that stand for those buttons.</summary>
    /// <summary>The held pad word in the original layout (800afe9c): L2 0x1, R2 0x2, L1 0x4, R1 0x8, triangle 0x10, circle 0x20,
    /// cross 0x40, square 0x80, select 0x100, start 0x800, directions 0x1000..0x8000.</summary>
    public static int SourceButtons() => (Input.IsActionPressed(L2Action)?0x01:0)|(Input.IsActionPressed(R2Action)?0x02:0)|(Input.IsActionPressed(GuardAction)?0x04:0)|(Input.IsActionPressed(ShotAction)?0x08:0)|(Input.IsActionPressed(AcceptAction)?0x20:0)|(Input.IsActionPressed(CancelAction)?0x40:0)|(Input.IsActionPressed(JumpAction)?0x80:0)|(Input.IsActionPressed(MediumAction)?0x10:0)|(Input.IsActionPressed(UpAction)?0x1000:0)|(Input.IsActionPressed(RightAction)?0x2000:0)|(Input.IsActionPressed(DownAction)?0x4000:0)|(Input.IsActionPressed(LeftAction)?0x8000:0)|(Input.IsActionPressed(SelectAction)?0x100:0)|(Input.IsActionPressed(StartAction)?0x800:0);

    public override void _Input(InputEvent @event)
    {
        if (IsInstanceValid(Shop) && Shop.IsOpen) return;
        if (Title != null && FieldId < 0)
        {
            if (@event.IsEcho() || !@event.IsAction(AcceptAction)) return;
            bool consume = !Title.MenuVisible && Title.Movie == null;
            Title.SetInput(@event.IsPressed() ? 0x20 : 0); ApplyTitleHandoff();
            if (consume && @event.IsPressed()) TitleConfirmConsumed = true;
            if (TitleConfirmConsumed) { GetViewport().SetInputAsHandled(); if (!@event.IsPressed()) TitleConfirmConsumed = false; }
            return;
        }
        if (Failure!="" || Paused || !IsInstanceValid(FieldView) || FieldView!.ScriptState is not { } state || @event.IsEcho()) return;
        int button=@event.IsAction(AcceptAction)?0x20:@event.IsAction(CancelAction)?0x40:@event.IsAction(JumpAction)?0x80:@event.IsAction(MediumAction)?0x10:@event.IsAction(UpAction)?0x1000:@event.IsAction(RightAction)?0x2000:@event.IsAction(DownAction)?0x4000:@event.IsAction(LeftAction)?0x8000:0;
        if (button!=0) FieldView.SetSourceInput(@event.IsPressed()?state.Input.Raw|button:state.Input.Raw&~button);
    }

    public bool MenuVisible => Title?.MenuVisible == true;
    public void MenuActivity() => Title?.MenuActivity();
    public void MenuSelected(int resultCode) { Title?.MenuSelected(resultCode); ApplyTitleHandoff(); }
    public void ApplyAudio() { SoundWidth.PanPullout = new[] { 1f, 1.5f, 0f }[SoundMode]; AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb(Math.Max(Volume, .0001f))); AudioServer.SetBusMute(0, Volume == 0); }
    public void SavePreferences()
    {
        GetNode<DisplaySettings>("/root/DisplaySettings").SavePreferences(); using var config = new ConfigFile(); config.Load(Preferences); config.SetValue("audio", "mode", SoundMode); config.SetValue("audio", "volume", Volume); config.SetValue("content", "packs", _assets.EnabledPacks.ToArray()); if (config.HasSectionKey("xeno", "enhance_sprites")) config.EraseSectionKey("xeno", "enhance_sprites"); var result = config.Save(Preferences); if (result != Error.Ok) GD.PushWarning("Could not save settings: " + result);
    }
}
