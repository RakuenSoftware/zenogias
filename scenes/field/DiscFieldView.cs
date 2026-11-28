// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Wol.Engine.World;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// A field run from the copied disc: the archive decoded at load time (<see cref="FieldSceneSource"/> →
/// <see cref="FieldDiscDocument"/> → <see cref="FieldScene.LoadField"/>) and its original script executed by
/// <see cref="FieldInterpreter"/> every field frame, with the host routed to XenoWorld, XenoFieldState and the scene.
/// </summary>
public partial class DiscFieldView : Node3D
{
    private static XenoDiscSet? _discs;
    public FieldScene Field = null!;
    public FieldInterpreter Interpreter = null!;
    public XenoFieldHost Host = null!;
    public XenoFieldState State = null!;
    public int FieldId { get; private set; }
    private Xeno.Sound.XenoSound _sound = null!;
    /// <summary>The field movie loop (800a7c58) over the field's movie words and the movie screen.</summary>
    public FieldMovieLoop Movies = null!;
    /// <summary>The field's live VRAM owner: the one word store and the pictures decoded from it.</summary>
    public XenoVramPictures Vram = null!;
    /// <summary>The full-screen picture (800a5924) over the VRAM words at (704,256).</summary>
    public XenoScreenPicture ScreenPicture = null!;
    /// <summary>The field compass (80074108), shown while 800b21d1 is clear.</summary>
    public FieldCompass? Compass;

    /// <summary>Validators only: called with each new interpreter before its startup scripts run (analysis skips of
    /// opcodes other lanes own are registered here and reported by the validator).</summary>
    public static Action<FieldInterpreter>? InterpreterCreated;

    /// <summary>The installed discs (copy install), opened once per process. The game's start reads only the two
    /// disc.json indexes (no up-front pass over every file): each read checks its own file's size (<see cref="XenoDiscInstall"/>),
    /// and install verified every hash when it copied.</summary>
    public static XenoDiscSet Discs(string root) => _discs ??= XenoDiscSet.Open(root, XenoDiscVerification.None);

    public override void _Ready()
    {
        var loop = GetNode<TitleLoop>("/root/TitleLoop");
        try
        {
            FieldId = loop.FieldId;
            LoadTimings.Start();
            var disc = loop.Disc;
            // The archive was decoded ahead when the destination became known (FieldPreload); the archive is the data's own.
            var (data, document, textures) = FieldPreload.Take(disc, FieldId); var archive = data.Archive; LoadTimings.Lap("source");
            XenoFieldHost.AddChildActors(document); // the actors the sprite programs' spawned children draw on
            // Retail's views are proper rotations of its y-down coordinates (look-at 80073750): draw mirrored.
            // The player is held by the scripts' own rule (a7: a choice waits or 800b2176), not by an open window.
            Field = new FieldScene { MirrorView = XenoHandedness.MirrorView, DialoguesHoldPlayer = false }; AddChild(Field);
            // The GPU textures every polygon affinely on the 320 x 224 frame (no perspective correction), sampling each pixel
            // once at its integer point; the frame spans the picture.
            if (Field.SetAffineTextures(new Vector2I(320, 224)) != Error.Ok) throw new InvalidOperationException("The field's texture addressing was refused.");
            var loaded = Field.LoadField(document, textures); LoadTimings.Lap("load_field");
            if (loaded != Error.Ok) throw new InvalidOperationException($"Field {FieldId} from the disc did not load: {loaded}");
            // The VRAM the loader built stays the field's one live word store (scripts, strips, palettes, movies write it).
            Vram = XenoVramPictures.ForDisc(Field, data.Textures, textures);
            Field.PrepareEnvironment(); LoadTimings.Lap("environment");
            if (Field.SetAmbientLight(Colors.White, false) != Error.Ok) throw new InvalidOperationException("Cannot light the disc field.");
            State = new XenoFieldState(FieldId, 0, DiscMenuCatalogs.For(disc)) { PartySpriteBanks = loop.FieldPartySpriteBanks };
            State.Control.Field = loop.FieldWord; // 80078070: retain the saved/destination graphics bits; only archive reads mask them.
            State.ControlledEntity = 0; // 80070ac8: field init makes actor 0 the controlled actor until 16 binds the party
            // New Game starts from the kernel's initial game state on the disc (XenoNewGame).
            var world = loop.Campaign ??= XenoNewGame.Create(disc);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            var sound = _sound = assets.Sound(disc);
            sound.EnterField(); // 80077f18/80077f20 slots, 80085890 common field set
            Host = new XenoFieldHost(Field, world, State)
            {
                Sound = sound, Drawings = new FieldSpriteDrawings(archive, Vram, assets), Vram = Vram, SceneData = data, SceneTextures = textures, FieldFile = number => loop.Disc.DirectoryFile(XenoDisc.FileTableDirectory, number - 2), Overlay = XenoDisc.Unpack(disc.DirectoryFile(FieldVram.OverlayDirectory, FieldVram.OverlayFile)),
                Entrances = FieldSceneSource.Entrances(archive.Script), Directories = disc.Directories, Walkmesh = new FieldWalkmesh(archive.Walkmesh), DialogueBlock = assets.FieldDialogue(disc, FieldId, archive.Dialogue), TriggerBlock = archive.Triggers, ArchiveField = FieldId, KernelNames = XenoNames.Load(disc), Arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable()),
            };
            Host.PreparePartySpriteBanks();
            State.RandomEncounters = FieldEncounters.ForSection(archive.Encounters);
            ScreenPicture = XenoScreenPicture.ForDisc(Field, Host, Vram); LoadTimings.Lap("host");
            // 80074108 draws the field compass every frame unless 800b21d1 hides it (fe 52 / fe 51, the control hold): the one
            // compass owner over the disc's compass art (FieldDiscDocument).
            if (Field.ScreenLayer == null) Field.CreateScreenLayer();
            // Retail draws the 3D and the screen parts (dialogue, compass, screen picture, fader) into one 320x224 frame
            // buffer. The field's 3D shows that frame with square pixels over the viewport's height (FieldProjection), so the
            // screen layer takes the same frame: 320 x 224 pixels shown 320:224 (the layer's 4:3 shape times 15/14).
            Field.DialoguePixelAspect = 320f / 224 / (4f / 3);
            Compass = FieldCompass.Install(Field, document, textures);
            State.Menus.Resume = world.Resume; // the save record's resume words are the campaign's
            // After a full-screen movie the field's texture stream is read into VRAM again (80070488 / 80070508).
            Movies = new FieldMovieLoop(State.ScriptMovie, sound, new FieldMovieScreen(this, file => loop.FieldMovieSource(this, file), sound, Vram, ScreenPicture), State.Pictures, () => FieldVram.UploadStream(Vram.Words, archive.TextureStream));
            Interpreter = FieldInterpreter.ForArchive(archive, new FieldVariableBank(new ScriptVariables(0, FieldVariableBank.Split), State.Variables), Host);   // 800c3a68, the field's own bank
            Host.Interpreter = Interpreter;
            Host.PortraitFile = file => DialoguePortraitPictures.File(disc, file);
            var kernelNames = Host.KernelNames;
            Host.Text = new FieldTextSource(XenoFont.Load(disc), XenoDisc.Unpack(disc.DirectoryFile(1, 5)),
                slot => XenoText.Encode(XenogearsAssets.NameResolver(world, kernelNames)(slot) ?? throw new InvalidOperationException($"Name slot {slot} has no name.")), world.PartyIdentity, FieldTextSource.ButtonMap(disc.Executable()), LabelRaster.Fallback(disc));
            // 800775a4: the field load's text palette (80033698(0x100, 0xf0)); the windows' packets draw over the field through
            // the one GPU-packet presenter (MenuFramePresenter) on a 320 x 224 canvas in the scene's dialogue layer.
            FieldWindowPackets.UploadTextPalette(Vram.Words, disc.Executable());
            _windowPresenter = new MenuFramePresenter { Vram = Vram.Words };
            Vram.Words.Written += (x, y, width, height) => { if (_windowWrites.Count < 64) _windowWrites.Add(new Rect2I(x, y, width, height)); else _windowWritesOverflow = true; };
            _windowCanvas = MenuFramePresenter.Canvas(); _windowCanvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft); _windowCanvas.Position = Vector2.Zero; _windowCanvas.Size = MenuFramePresenter.Frame;
            Field.DialogueLayer.AddChild(_windowCanvas);
            Host.WindowsDrawn += ShowWindows;
            world.Variables.Write(2, loop.FieldEntry);
            Interpreter.Variables.Load(world.Variables); // 80070b94: field init loads the bank from the save record
            int entryTicks = State.Control.TransitionTicks; // 800a5eb4: 800afd14 as field init left it, kept over the startup scripts
            InterpreterCreated?.Invoke(Interpreter);
            LoadTimings.Lap("text_windows");
            Interpreter.Start(); LoadTimings.Lap("start_scripts");
            Host.FieldLoopRunning = true; // 80078164: the field loop runs after init
            // 800a5ed0: after field init (80070cc8 runs the startup scripts, 800a28d4 -> 800a1ec8) a pending music change
            // is requested (80085b20); 75 in a startup script names the field's music this way.
            if (sound.PendingMusic == -1) sound.RequestMusic(sound.RequestedMusic);
            var change = loop.FieldChange is { Phase: FieldChangeOverlay.Stage.Loading } leaving ? leaving : null;
            // 80078d44 -> 80079118: a start of the field main loop (from another game mode, or after a battle) runs the record
            // step once after field init; a field change inside the loop (80078540 -> 800a5c40) does not.
            if (change == null) Interpreter.RecordFrame();
            // The particle pass stops over the load: the field mode's start (80078d64) until its main loop's start frames
            // have run (8007923c); a field change (800a5c84) until the new field's first frames have run (800a63b4: the
            // fade in's frames in the fading styles, four otherwise). Style 6 neither stops nor resumes it (800a5c7c,
            // 800a63ac).
            SuspendParticles(change == null ? FieldControl.MainLoopStartFrames(Host.ResultByte, (int)loop.BattleReturnMode) : change.Mode == 6 ? 0 : change.Mode is 0 or 2 or 4 ? entryTicks : 4);
            // 800a5f0c: the field fades in from black over those frames (80071e58). A field change's overlay draws that
            // fade itself (FieldChangeOverlay's entering stage); otherwise the scene's fader does.
            // A field change's routine (800a5c40) fades the new field in from black in modes 0, 2, 4 and 6 (80071e58, the
            // screen layer); 3 and 5 show it at once after the old frame, 1 fades from white (the overlay's entering stage).
            if ((change == null || change.Mode is 0 or 2 or 4 or 6) && State.Screen.FadeIn(entryTicks)) Host.ScreenChanged(0);
            loop.DiscFieldReady(this); LoadTimings.Lap("ready"); LoadTimings.Report($"field={FieldId}");
        }
        catch (Exception error) { loop.FieldFailed($"Cannot run field {FieldId} from the disc: {error}"); }
    }

    /// <summary>
    /// One field frame (80078aac): camera, scripts (800a2030), the music step (80078b5c); then a requested movie starts
    /// the movie loop (800789a8). While the loop runs, each frame runs what its state allows (<see cref="FieldMovieFrame"/>)
    /// and one pass of the loop. <paramref name="buttons"/> is the held pad word (800afe9c, original layout).
    /// </summary>
    public void Tick(int buttons) { var blanks = new int[System.Math.Max(2, FrameVblanks)]; System.Array.Fill(blanks, buttons); Tick(blanks); }

    /// <summary>One field frame with the pad word each vertical blank of it saw (<paramref name="blanks"/>, oldest first): the
    /// pad's vsync step (8003634c) runs on every blank with that blank's buttons, so a press shorter than the frame still
    /// reaches the frame's gathering (80074700) as retail's interrupt sees it.</summary>
    public void Tick(int[] blanks)
    {
        int Blank(int index) => blanks.Length == 0 ? 0 : blanks[System.Math.Min(index, blanks.Length - 1)];
        if (Movies.Running)
        {
            // The pad's vsync step (8003634c) twice per pass. State 1's frame (80075910) gathers the pad (80074700) before
            // its vertical-blank wait (80075954), so the loop's own pad read (800a8014) gathers the second poll.
            switch (Movies.FieldWork)
            {
                case FieldMovieFrame.Scripts:                                // 800a7ec4 -> 80073f50 (buffer swap), 80075910: actor 0 only (800a2054), dialogue windows
                    State.Input.Poll(Blank(0));
                    State.Input.BeginFrame(); DrawBuffer ^= 1; State.Pictures.BeginFrame(); Interpreter.Frame(); Host.DialogueFrame();
                    State.Input.Poll(Blank(1)); break;
                case FieldMovieFrame.Field: State.Input.Poll(Blank(0)); State.Input.Poll(Blank(1)); FieldFrame(); break;   // 80077dac + 8007554c
                default: State.Input.Poll(Blank(0)); State.Input.Poll(Blank(1)); break;
            }
            State.Input.Pressed = 0;
            Movies.Frame(() => { State.Input.BeginFrame(); return State.Input.FrameRepeat; });   // 80074700, then 800c3900
            return;
        }
        for (int blank = 0; blank < FrameVblanks; blank++) State.Input.Poll(Blank(blank)); // the pad's vsync step (8003634c), once per vertical blank of the frame
        // 800a5884: the screen picture's four still frames run inside 800a5924; nothing else of the field advances.
        if (ScreenPicture.Frozen) { ScreenPicture.EndTick(); return; }
        FieldFrame();
        Movies.Begin(DrawBuffer);
    }

    /// <summary>
    /// The field loop's menu step: the L2 + R2 Gear swap (80078870..80078934), then 800789b8 serves a pending request on a frame whose draw buffer is 0 while the controlled
    /// body neither jumps nor falls; otherwise 80078a40 lets the menu button (800c3900 bit 0x10) raise the main menu.
    /// </summary>
    private void MenuFrame()
    {
        var menus = State.Menus; int controlled = Host.ControlledActor;
        uint body = (uint)controlled < (uint)Interpreter.Entities.Length ? Interpreter.Entities[controlled].Flags0 : 0;
        // 80078870..80078934: L2 + R2 (FieldMenus.GearButton) -> 800ace90, the party boards or leaves its Gears.
        if ((uint)controlled < (uint)Interpreter.Entities.Length && menus.GearButton(ref LiveCampaign.GearBodyByte, State.Control, _sound.PendingMusic != 0 || Host.FieldBusy, Host.Buttons, Host.PlayerControlTicked, Host.PartyGearGraphics, body, Host.Actor(controlled).Material))
            Interpreter.GearToggle();
        if (menus.Dispatchable(DrawBuffer, body)) { GetNode<TitleLoop>("/root/TitleLoop").ServeDiscMenu(this); return; }
        menus.Button(State.Input.FrameRepeat, State.MenuDisabled, Host.PlayerControlTicked);
    }

    /// <summary>Vertical blanks the next field frame lasts: the movie loop's pass waits two (VSync(2)); otherwise the field
    /// frame's own wait, 2 + [800b217c] (<see cref="XenoFieldHost.FrameVblanks"/>). The title loop runs one <see cref="Tick"/>
    /// per that many blanks of its 60 Hz clock.</summary>
    public int FrameVblanks => Movies.Running ? 2 : Host.FrameVblanks;

    /// <summary>The bytes a field change reads for this field (800a5c40): its archive in field init (directory 4 entry
    /// 182 + 2n) and its texture stream after it (80070488: the next entry).</summary>
    public (int Archive, int Stream) DiscReadBytes()
    {
        var disc = GetNode<TitleLoop>("/root/TitleLoop").Disc;
        int entry = disc.Directories[XenoDisc.FileTableDirectory] + FieldId * 2 + 182;
        return (Math.Max(0, disc.Entries[entry].Size), Math.Max(0, disc.Entries[entry + 1].Size));
    }

    /// <summary>The running campaign (after Continue the title field's host still holds New Game's).</summary>
    private XenoWorld LiveCampaign => GetNode<TitleLoop>("/root/TitleLoop").Campaign ?? Host.World;

    /// <summary>
    /// 80078abc, the head of every exit of the field main loop (the battle launch 8007848c, the exits 800785a4 / 800785cc /
    /// 80078668 / 800786ec): 800798bc writes the body byte 80059179 (<see cref="FieldMenus.StoreVariant"/>). (The field's
    /// variable bank shares its RAM with the battle module's BSS, which the module switch zeroes: see
    /// <see cref="XenoWorld.AbilityTargetMask"/>.)
    /// </summary>
    private void LeaveMainLoop()
    {
        var world = LiveCampaign; int controlled = Host.ControlledActor;
        int material = (uint)controlled < (uint)Interpreter.Entities.Length ? Host.Actor(controlled).Material : 0;
        State.Menus.StoreVariant(ref world.GearBodyByte, Host.PartyGearGraphics, material);
    }

    private MenuFramePresenter _windowPresenter = null!;
    private Wol.Engine.Ui.ScreenPolygonCanvas _windowCanvas = null!;
    /// <summary>The dialogue windows' canvas (checks hide it to capture the field alone).</summary>
    public Wol.Engine.Ui.ScreenPolygonCanvas WindowCanvas => _windowCanvas;
    private readonly System.Collections.Generic.List<Rect2I> _windowWrites = new();
    private bool _windowWritesOverflow;

    /// <summary>The windows' packets of the frame (8008004c) through the GPU-packet presenter; the decoded pictures that read
    /// words written since the last frame are dropped (the text strips load every character step; the frames, portraits and
    /// palettes they do not touch stay decoded).</summary>
    private void ShowWindows(FieldWindowFrame frame)
    {
        if (_windowWritesOverflow) _windowPresenter.Invalidate();
        else foreach (var written in _windowWrites) _windowPresenter.Invalidate(written.Position.X, written.Position.Y, written.Size.X, written.Size.Y);
        _windowWrites.Clear(); _windowWritesOverflow = false;
        var shown = _windowCanvas.Show(_windowPresenter.Polygons(frame.Drawn()), MenuFramePresenter.Frame);
        if (shown != Error.Ok) throw new InvalidOperationException($"The dialogue windows' packets did not draw: {shown}.");
    }

    public override void _ExitTree() { _windowPresenter?.Dispose(); }

    /// <summary>800adb08: the draw buffer index, 0 at field start (80070ab0), toggled by each frame's swap (80077dac -> 80073fe0 -> 80073f50).</summary>
    public int DrawBuffer { get; private set; }

    private bool _leftMode;
    private int _archiveField = -1, _archiveBlanks;
    /// <summary>
    /// 800784f4: before a field change the main loop reads the destination's archive (8001b484 -> 8001b53c: directory 4
    /// file 0xb8 + 2 x field, 800295d8 mode 0x80) while this field keeps running, and leaves only on a frame whose check
    /// finds the drive idle (80078504: 800286cc). 8001b484 notes the field (8004f330 / 8004f334), so field init's own read
    /// (800777dc) finds it loaded and does not read it again. The drive reads 150 sectors a second
    /// (<see cref="FieldChangeOverlay.DiscBlanks"/>); each frame spends its own blanks (2 + 800b217c). Not for the world
    /// map (its exit is 80078558's).
    /// </summary>
    private bool ArchiveReading(FieldDestination destination)
    {
        if (destination.WorldMap != null || (destination.Field & 0x3fff) == TitleLoop.WorldMapField) return false;
        int field = destination.Field & 0x3fff;
        if (_archiveField != field)
        {
            var disc = GetNode<TitleLoop>("/root/TitleLoop").Disc;
            int entry = disc.Directories[XenoDisc.FileTableDirectory] + field * 2 + 182;
            _archiveField = field; _archiveBlanks = FieldChangeOverlay.DiscBlanks(Math.Max(0, disc.Entries[entry].Size));
            return true;   // the first check starts the read (8001b484 returns -1)
        }
        if (_archiveBlanks <= 0) return false;
        _archiveBlanks -= FrameVblanks; return _archiveBlanks > 0;
    }

    /// <summary>800a915c: the particle pass stops (800adb34 = 1); 800a91f0 resumes it after <paramref name="frames"/> field
    /// frames (none: at once; -1: not here).</summary>
    private void SuspendParticles(int frames)
    {
        State.Control.ParticlesSuspended = frames != 0; State.Control.ParticleResumeFrames = frames > 0 ? frames : -1;
    }

    private void FieldFrame()
    {
        State.Input.BeginFrame(); // 80074700
        DrawBuffer ^= 1;
        State.Pictures.BeginFrame(); // 80073f50: the swap clears the next ordering table (no fe d4 sprite linked yet)
        Interpreter.RecordFrame(); // 80077dac -> 800a31e8: the record step (resume words, clock, Gear places, published words)
        // The frame's draw 8007554c -> 800739c0: the actors and their scripts (8008110c -> 800a2030), the view headings from
        // the camera as it stands (80073a4c, 80073a80), then the camera's step (80073ae4 -> 80073230), then the facings.
        Interpreter.Frame();
        Interpreter.ActorFrame(); // 8008110c after 800a2030: every actor's walk / animation through the one mover
        Host.DrawnViewHeading(); // 800739c0 -> 80073a4c after 8008110c: 800af98e
        Host.CameraFrame(); // 80073ae4 -> 80073230 after the view headings; then 80071cb4 / 80074108 in the draw
        Interpreter.FacingPass(); // 800739c0 -> 80073c84: facing +0x108 eases; the drawn objects face it
        Host.DialogueFrame(); // 800756ac / 800756c4: the windows after the scripts
        if (Compass != null) { Compass.Visible = !State.CompassHidden; Compass.PointerWorldHeading = Host.Camera.Actor >= 0 && Host.Camera.Actor < Interpreter.Entities.Length ? (short)(Host.Actor(Host.Camera.Actor).Direction106 + 0x400) * Mathf.Tau / 4096 : null; } // 800742ec..800742f4: +0x106 + 0x400 // 800b21d1 as the frame's draw finds it; the pointer's actor 800b233e
        Host.ScreenBounds(); // the actor draw pass (80075b44): +4 bit 0x200 off screen
        Host.SpriteFrame(); // 800752c8 -> 80075360: each sprite object's program runs (80023210), the drawings show its frame
        Interpreter.DrawPass(); // 80075c54: field entity +0x40..+0x48 = the drawn position
        Host.ParticleFrame(DrawBuffer); // 80075614 -> 800a9688: the particle groups after the draw pass, before the mecha slots
        Host.RigFrame(); // 8007554c: after the draw pass 800752c8 (80075b44 hands each rig its actor's place), 8007520c -> 801e7d14 runs the mecha slots
        State.Pictures.Frame(Host); // the draw (800757f0 / 800757f8): texture strips, then the palette upload
        var flushed = Vram.Flush(); if (flushed != Error.Ok) throw new InvalidOperationException($"The field's VRAM pictures did not update: {flushed}.");
        ScreenPicture.EndTick(); // 800782e4 -> 800a5924 after the frame's scripts and draw
        Interpreter.SoundSources.Frame(Interpreter); // 8007557c -> 80086908: positional sounds after the scripts
        MenuFrame();
        Host.KernelRandom(); // 80078b5c's head (80078b64): one rand() per main-loop frame, its value unused
        _sound.FieldFrame(); // field main loop 80078aac -> 80078b5c: the music step
        Host.Control.CountStartFrame(); // 80078b5c's tail: 800adc18
        State.Screen.Warp.Frame(); // 80075638 -> 800a4dac: the distortion's parameters and phases
        Host.ScreenWarpFrame(); // 800a4dac's draw: the scene's wave takes this frame's parameters and phases
        Field.AdvancePresentation(); // the frame's draw (800756f0): the scene's jobs (camera moves, fader, windows) step once
        State.Control.CountParticleResume(); // 8007923c / 800a63b4 -> 800a91f0 after the start frames
        if (State.Control.DrawHeld && Field.Visible) Field.Visible = false; // 800adb05: 800752c8 draws nothing more of this field
        State.Input.Pressed = 0; // 80074754 builds the pressed word per frame: this frame's edges are spent
        // The field main loop leaves when 800adbec is clear (80079514): the transition owner holds the destination.
        // 80078494..80078520: it also waits for the music step (8004f308 == 0) and the fader's frames (800b2118 == 0).
        // The destination is known from the request on (12 / 98): its disc data is decoded on a worker meanwhile (FieldPreload),
        // while the field waits for its music and fader and then leaves.
        if (State.Transition.Phase != FieldTransitionPhase.Idle && State.Transition.Destination is { WorldMap: null } next && (next.Field & 0x3fff) != TitleLoop.WorldMapField)
            FieldPreload.Begin(GetNode<TitleLoop>("/root/TitleLoop").Disc, next.Field & 0x3fff);
        if (State.Transition.Phase == FieldTransitionPhase.Ready && _sound.PendingMusic == 0 && (short)State.Screen.Effects[0].Ticks == 0 && !ArchiveReading(State.Transition.Destination))
        {
            var destination = State.Transition.Destination;
            if (!_leftMode) { _leftMode = true; Interpreter.StoreRecord(); LeaveMainLoop(); } // 80078530: the field change stores the record (800a30fc), not the whole step
            // 800a5c40: the field leaves in the style 12 chose (800b0048 / 800afd14; 2 over 0x20 frames by default).
            GetNode<TitleLoop>("/root/TitleLoop").BeginDiscFieldChange(Field, ScreenPicture.Current, destination, archiveRead: _archiveField >= 0);
        }
        var loop = GetNode<TitleLoop>("/root/TitleLoop");
        // 80078558..800786ec (FieldControl.MainLoopExit): on a frame whose draw buffer is 1 with nothing busy (80078bc8: no
        // music change pending, 8004f308) the main loop leaves with reason 1 (56: the world map), 2 (fe bf: the Battling
        // program) or 3 (fe 83: 8007954c hands 800b0064 to the next game mode).
        if (!_leftMode)
            switch (State.Control.MainLoopExit(DrawBuffer, _sound.PendingMusic != 0 || Host.FieldBusy))
            {
                case 1: _leftMode = true; LeaveMainLoop(); Interpreter.RecordFrame(); loop.LeaveForWorldMap(this); return;   // 80078abc, then 80078acc: the exit runs the record step once more
                case 2: _leftMode = true; LeaveMainLoop(); Interpreter.RecordFrame(); loop.LeaveForBattling(this); return;
                case 3: _leftMode = true; LeaveMainLoop(); Interpreter.RecordFrame(); loop.LeaveFieldMode(this, State.Control.NextMode); return;
            }
        // A launch this frame (71 / fe 84, 800adb88): the main loop leaves the field for the battle mode after the frame.
        if (State.BattleHandoff.Active is { } battle && loop.DiscBattleRequest == null) { LeaveMainLoop(); Interpreter.RecordFrame(); loop.StartDiscBattle(battle); }   // 8007848c -> 80078abc, 80078acc
    }

    /// <summary>The field kept beneath a battle or the Battling program starts its main loop again (8004f30c set: field
    /// init restores the snapshot 800a3f4c took): the lifecycle words are -1 once more and 800adb88 is clear. The kept field
    /// is out of the scene tree here (it re-enters after), so the title loop hands in its battle return mode.</summary>
    public void Restarted(BattleReturnMode returnMode)
    {
        // 80077f80..80077fac: with 8004f30c set the restarted field keeps the slot drawings 8006fabc (only a fresh field
        // init fills them with ff); 800780f4 8001b044 then reads those retained drawings back (8001b07c -> 8001b158(0):
        // file 8006fabc[slot] + 5 for each slot not ff) and 800780fc 8001b3a8 decodes them into the slot buffers. Nothing
        // on this path restages the slots from the party list (8001ad4c / 8001aeb8 read +1d34): the running sprite
        // programs keep their cursors into the same drawings they started from.
        Host.RestorePartySpriteBanks();
        Host.Control.Restart();
        SuspendParticles(FieldControl.MainLoopStartFrames(Host.ResultByte, (int)returnMode)); // 80078d64 .. 8007923c
        _leftMode = false;
        Interpreter.RecordFrame(); // 80078d44 -> 80079118: the restarted main loop's record step (publishes the battle's result byte as variable 0x46)
    }
}
