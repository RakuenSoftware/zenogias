// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wol.Engine;
using Wol.Engine.Audio;
using Wol.Engine.Display;

namespace Xeno;

/// <summary>The game loop over the copied discs: the boot program, the field mode (<see cref="DiscFieldView"/>), the world map
/// (<see cref="WorldMapView"/>), battles and the Battling program, each running its original program and calling wol-engine.</summary>
public partial class TitleLoop : Node
{
    public const string Preferences = "user://settings.cfg";
    private static readonly StringName AcceptAction = "ui_accept", CancelAction = "ui_cancel", JumpAction = "field_jump", MediumAction = "battle_medium", UpAction = "ui_up", RightAction = "ui_right", DownAction = "ui_down", LeftAction = "ui_left";
    public bool Paused;
    public int SoundMode, FieldId = -1, FieldEntry, SceneTickHz = 60;
    // The requested full field word while its scene is being built. Once a field owns it, Control.Field is authoritative
    // (fe 1e can add graphics flags after loading); FieldId remains the masked archive/routing identity.
    private int _fieldWord = -1;
    public int FieldWord
    {
        get
        {
            if (IsInstanceValid(DiscField) && DiscField!.State is { } activeState) return activeState.Control.Field;
            if (_discSuspendedField is { } suspended) return suspended.View.State.Control.Field;
            if (_discBattlingField is { } battling) return battling.View.State.Control.Field;
            return _fieldWord;
        }
    }
    /// <summary>The installed disc currently in the drive (80028530 / directory word 60), separate from a save's disc word.</summary>
    public int DiscNumber { get; private set; } = 1;
    public Xeno.Disc.XenoDisc Disc => DiscFieldView.Discs(DiscRoot).Disc(DiscNumber);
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
    /// <summary>The running world map (<see cref="WorldMapView"/>), while the map is the scene.</summary>
    public WorldMapView? WorldMapView;
    public AudioDirector Audio = null!;
    public ShopMenu Shop = null!;
    public GearShopMenu GearShop = null!;
    public PartyOrganizationMenu PartyOrganization = null!;
    public NameEntryMenu NameEntry = null!;
    public MainMenu MainMenu = null!;
    public AcceptDialog? FailureDialog;
    public CanvasLayer? MovieOverlay;
    public double SceneTickAccumulator;
    /// <summary>The pad word of each vertical blank the field clock counted and no field frame has taken yet (oldest first).</summary>
    private readonly System.Collections.Generic.List<int> _blankPads = new();
    private string _startupAction = "boot";
    /// <summary>The title's attract rotation (<see cref="FieldMovieSource"/>): false plays Eldridge next.</summary>
    private bool _titleExtraAmvNext;
    private XenogearsAssets _assets = null!;
    private SceneManager _scenes = null!;
    public void FieldFailed(string detail)
    {
        Failure = detail; Paused = true; DropFieldChange(); if (IsInstanceValid(WorldMapView)) WorldMapView!.Field.SetPhysicsProcess(false); GD.PushError(detail);
        if (DisplayServer.GetName() == "headless") return;
        if (FailureDialog == null)
        {
            FailureDialog = new AcceptDialog { Title = "Scene could not continue" }; FailureDialog.GetOkButton().Text = "Return to title"; FailureDialog.Confirmed += ReturnToTitle; FailureDialog.Canceled += ReturnToTitle; AddChild(FailureDialog);
        }
        FailureDialog.DialogText = "This development build cannot continue this scene yet.\n\n" + detail; FailureDialog.PopupCentered(new Vector2I(720, 180));
    }
    public void ReturnToTitle()
    {
        CloseSaveSlots();
        FieldPartySpriteBanks.Retire();
        Campaign=null; DropFieldChange(); _discBattlingField=null; ActiveBattling=null;

        for (int channel = 0; channel < 8; channel++) Audio.StopSound(channel);
        // 800790a8: a field that starts with battle result 1 frees the piece an encounter kept (80085eec).
        Audio.StopMusic(); Audio.DiscardSuspendedMusic();
        _fieldWord = -1; FieldId = -1; FieldEntry = 0; WorldMapView = null; DiscField = null; DiscBattle = null; DiscBattleRequest = null; DiscBattleMusicContinues = false; _discSuspendedField = null; _discSuspendedMap = null; Failure = ""; Paused = false; SceneTickAccumulator = 0;
        if (MovieOverlay != null) { MovieOverlay.QueueFree(); MovieOverlay = null; }
        DropDiscBattleEntry();
        _ = _scenes.ChangeScene("res://scenes/startup.tscn", 0);
    }
    /// <summary>The copy install's root (disc1/, disc2/; --disc-root=PATH).</summary>
    public static string DiscRoot = Array.Find(OS.GetCmdlineUserArgs(), a => a.StartsWith("--disc-root=", StringComparison.Ordinal))?[12..] ?? ProjectSettings.GlobalizePath("user://xenogears/");
    /// <summary>Field frames per second at the field loop's shortest frame (two vertical blanks): the rate the field's
    /// per-frame quantities are expressed in (scene presentation, transition scaling). The loop itself runs on
    /// <see cref="VblankHz"/>, one field frame per <see cref="DiscFieldView.FrameVblanks"/> blanks.</summary>
    public const int DiscFieldHz = 30;
    /// <summary>Vertical blanks per second (NTSC): the clock a field's frames are counted in.</summary>
    public const int VblankHz = 60;
    /// <summary>The one sound service.</summary>
    public Xeno.Sound.XenoSound DiscSound() => _assets.Sound(Disc);
    public DiscFieldView? DiscField;

    public void DiscFieldReady(DiscFieldView view)
    {
        _fieldWord = view.State.Control.Field;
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
            // The routine reads the new field from the disc first (FieldChangeOverlay.Read); the field runs after.
            Paused = true;
            var (archive, stream) = view.DiscReadBytes();
            change.Read(archive, stream, () =>
            {
                if (_fieldChange != change || DiscField != view || Failure != "") return;
                if (change.Mode == 1) change.Enter(view.Field, SceneTickHz); else change.Entered();
                SceneTickAccumulator = 0; Paused = false;
            });
            GD.Print($"XENO_FIELD_READ field={view.FieldId} mode={change.Mode} init_frames={change.InitFrames} stream_frames={change.StreamFrames} build_frames={change.BuildFrames}");
        }
    }

    /// <summary>Transient party sprite buffers owned by the current field module, retained across its field scenes.</summary>
    public Field.FieldPartySpriteBanks FieldPartySpriteBanks { get; } = new();

    public void ChangeField(int id, int entry = 0, WorldMapArrival? worldMap = null)
    {
        _fieldWord = id & 0xffff;
        DiscField = null; DiscBattle = null; WorldMapView = null; FieldEntry = entry; SceneTickAccumulator = 0; Paused = true;
        if ((id & 0x3fff) != WorldMapField)
        {
            FieldId = id & 0x3fff;
            FieldPreload.Begin(Disc, FieldId); // decoded while the scene changes
            _ = _scenes.ChangeScene("res://scenes/field/disc_field.tscn", 0);
            return;
        }
        FieldPartySpriteBanks.Retire();
        // The world map is the one world-map owner's (WorldMapView, WorldMapTasks).
        _worldMapArrival = worldMap;
        _worldMapRecord = worldMap is { } cut && (cut.Mode & 0x7fff) >= 8 ? _assets.WorldMapProgram(WorldMapDisc).MapRecord(cut.Mode, Campaign?.Variables.Read(0, false) ?? 0) : null;
        FieldId = WorldMapField;
        _ = _scenes.ChangeScene("res://scenes/worldmap/world_map.tscn", 0);
    }

    /// <summary>The map scene is built: it starts over the live campaign at the arrival the save record's resume words name.</summary>
    public void WorldMapReady(WorldMapView view)
    {
        try
        {
            var campaign = Campaign ?? throw new InvalidOperationException("The world map needs the live campaign.");
            // The world map runs its own tasks over the live campaign (WorldMapTasks) at 30 Hz.
            SceneTickHz = 30;
            if (!Mathf.IsEqualApprox(view.Field.PresentationHz, SceneTickHz)) throw new InvalidOperationException("The world map is not a 30 Hz scene.");
            var arrival = _worldMapArrival; _worldMapArrival = null;
            view.Load(campaign, WorldMapDisc, WorldMapConfiguration, FieldEntry, arrival);
            campaign.Variables.Write(2, FieldEntry);
            WorldMapView = view; SceneTickAccumulator = 0; Audio.PresentationHz = SceneTickHz;
            view.Field.Visible = true; view.Visible = true;
            if (arrival is { } placed)
            {
                var scene = view.Field;
                if (scene.SetCameraGeometry(scene.CameraDistance, scene.Camera.Fov, placed.CameraYaw * Mathf.Tau / 4096, Mathf.RadToDeg(scene.OrbitPitch), scene.SpriteNearClip) != Error.Ok) throw new InvalidOperationException("The map rejected its arrival camera.");
                var target = scene.Actors[scene.PlayerId].GlobalPosition;
                scene.SnapCamera(Wol.Engine.World.CameraPart.Eye, target + scene.CameraOffset);
                scene.SnapCamera(Wol.Engine.World.CameraPart.Target, target + new Vector3(0, .5f, 0));
            }
            // 800a5c40 starts the new scene's fade-in (and, in modes 2 to 5, draws the old frame over its first frames).
            if (_fieldChange is { Phase: FieldChangeOverlay.Stage.Loading } change) change.Enter(view.Field, SceneTickHz);
            Paused = false; ApplyWorldMapHandoff();
        }
        catch (Exception error) { FieldFailed($"Cannot enter the world map: " + error); }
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
    public override void _ExitTree() => Paused = true;
    public void Start()
    {
        if (Campaign != null || DiscField != null || Boot != null || _assets.Failure != "") return;
        StartDiscTitle();
    }
    public override void _PhysicsProcess(double delta)
    {
        AdvancePlayTime(delta);
        // While a menu module owns the pad the driver still reads it every vertical blank (DiscMenuOpen: the field waits).
        if (_discMenuOwner is { } menuField && IsInstanceValid(menuField) && menuField.State != null) menuField.State.Input.Track(SourceButtons());
        if (Paused || Failure != "" || GetTree().Paused) return;
        if (IsInstanceValid(DiscBattle))
        {
            try
            {
                // The battle clock counts vertical blanks; each drawn battle frame lasts its own count of them (BattleFrameClock).
                SceneTickAccumulator += delta * VblankHz;
                while (!Paused && !GetTree().Paused && IsInstanceValid(DiscBattle) && SceneTickAccumulator >= DiscBattle!.FrameVblanks - .000001) { SceneTickAccumulator -= DiscBattle.FrameVblanks; DiscBattle.Tick(SourceButtons()); }
            }
            catch (Exception error) { GD.PrintErr(error.ToString()); FieldFailed("Disc battle tick failed: " + error.Message); }
            return;
        }
        if (IsInstanceValid(DiscField))
        {
            try
            {
                // The field clock counts vertical blanks; each field frame takes its own count of them (2 + 800b217c).
                // The pad is read on every blank (the vsync step 8003634c), so each blank that passes keeps the buttons held then.
                double before = SceneTickAccumulator; SceneTickAccumulator += delta * VblankHz;
                for (int blank = (int)Math.Floor(SceneTickAccumulator + .000001) - (int)Math.Floor(before + .000001); blank > 0; blank--) { _blankPads.Add(SourceButtons()); if (_blankPads.Count > 8) _blankPads.RemoveAt(0); }
                while (!Paused && !GetTree().Paused && IsInstanceValid(DiscField) && SceneTickAccumulator >= DiscField!.FrameVblanks - .000001)
                {
                    int frame = DiscField.FrameVblanks; SceneTickAccumulator -= frame;
                    // The frame's own blanks: the last `frame` kept (older ones belong to time no field frame ran, a pause).
                    var pads = new int[frame]; int now = SourceButtons(), skip = Math.Max(0, _blankPads.Count - frame);
                    for (int blank = 0; blank < frame; blank++) pads[blank] = skip + blank < _blankPads.Count ? _blankPads[skip + blank] : now;
                    _blankPads.Clear();
                    DiscField.Tick(pads);
                }
            }
            catch (Exception error) { FieldFailed("Disc field tick failed: " + error.Message + "\n" + error.StackTrace); }
            return;
        }
        if (!IsInstanceValid(WorldMapView) || WorldMapView!.State == null) return;
        try
        {
            SceneTickAccumulator += delta * SceneTickHz;
            while (SceneTickAccumulator >= 1 - .000001 && !Paused && !GetTree().Paused && IsInstanceValid(WorldMapView))
            {
                SceneTickAccumulator -= 1;
                Audio.AdvancePresentation(); WorldMapView!.Tick(SourceButtons());
                ApplyWorldMapHandoff();
            }
        }
        catch (Exception error) { FieldFailed("World-map tick failed: " + error); }
    }

    /// <summary>The held pad word in the original layout; 0x10 is the menu button.</summary>
    private static readonly StringName GuardAction = "field_camera_left", ShotAction = "field_camera_right", L2Action = "field_l2", R2Action = "field_r2", StartAction = "field_start", SelectAction = "field_select";
    /// <summary>The Battling pad word (80076884): triangle 0x10 attack A, circle 0x20 attack B, cross 0x40 boost, square 0x80
    /// jump, L1 0x04 guard, R1 0x08 ether shot and the d-pad, on the shared actions that stand for those buttons.</summary>
    /// <summary>The held pad word in the original layout (800afe9c): L2 0x1, R2 0x2, L1 0x4, R1 0x8, triangle 0x10, circle 0x20,
    /// cross 0x40, square 0x80, select 0x100, start 0x800, directions 0x1000..0x8000.</summary>
    public static int SourceButtons() => (Input.IsActionPressed(L2Action)?0x01:0)|(Input.IsActionPressed(R2Action)?0x02:0)|(Input.IsActionPressed(GuardAction)?0x04:0)|(Input.IsActionPressed(ShotAction)?0x08:0)|(Input.IsActionPressed(AcceptAction)?0x20:0)|(Input.IsActionPressed(CancelAction)?0x40:0)|(Input.IsActionPressed(JumpAction)?0x80:0)|(Input.IsActionPressed(MediumAction)?0x10:0)|(Input.IsActionPressed(UpAction)?0x1000:0)|(Input.IsActionPressed(RightAction)?0x2000:0)|(Input.IsActionPressed(DownAction)?0x4000:0)|(Input.IsActionPressed(LeftAction)?0x8000:0)|(Input.IsActionPressed(SelectAction)?0x100:0)|(Input.IsActionPressed(StartAction)?0x800:0);

    public void ApplyAudio() { SoundWidth.PanPullout = new[] { 1f, 1.5f, 0f }[SoundMode]; AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb(Math.Max(Volume, .0001f))); AudioServer.SetBusMute(0, Volume == 0); }
    public void SavePreferences()
    {
        GetNode<DisplaySettings>("/root/DisplaySettings").SavePreferences(); using var config = new ConfigFile(); config.Load(Preferences); config.SetValue("audio", "mode", SoundMode); config.SetValue("audio", "volume", Volume); config.SetValue("content", "packs", _assets.EnabledPacks.ToArray()); if (config.HasSectionKey("xeno", "enhance_sprites")) config.EraseSectionKey("xeno", "enhance_sprites"); var result = config.Save(Preferences); if (result != Error.Ok) GD.PushWarning("Could not save settings: " + result);
    }
}
