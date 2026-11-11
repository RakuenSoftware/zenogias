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

    /// <summary>Validators only: called with each new interpreter before its startup scripts run (analysis skips of
    /// opcodes other lanes own are registered here and reported by the validator).</summary>
    public static Action<FieldInterpreter>? InterpreterCreated;

    /// <summary>The installed discs (copy install), opened once per process.</summary>
    public static XenoDiscSet Discs(string root) => _discs ??= XenoDiscSet.Open(root);

    public override void _Ready()
    {
        var loop = GetNode<TitleLoop>("/root/TitleLoop");
        try
        {
            FieldId = loop.FieldId;
            var disc = Discs(TitleLoop.DiscRoot).Disc(1);
            var archive = FieldArchive.Load(disc, FieldId);
            var data = FieldSceneSource.Load(disc, FieldId, new FieldSharedResources(disc));
            var (document, textures) = FieldDiscDocument.Build(data);
            // Retail's views are proper rotations of its y-down coordinates (look-at 80073750): draw mirrored.
            Field = new FieldScene { MirrorView = XenoHandedness.MirrorView }; AddChild(Field);
            var loaded = Field.LoadField(document, textures);
            if (loaded != Error.Ok) throw new InvalidOperationException($"Field {FieldId} from the disc did not load: {loaded}");
            Field.PrepareEnvironment();
            if (Field.SetAmbientLight(Colors.White, false) != Error.Ok) throw new InvalidOperationException("Cannot light the disc field.");
            using var program = System.Text.Json.JsonDocument.Parse($"{{\"source\":{{\"field\":{FieldId}}},\"world\":{{}}}}");
            State = new XenoFieldState(program.RootElement);
            // New Game starts from the kernel's initial game state on the disc (XenoNewGame).
            var world = loop.Campaign ??= XenoNewGame.Create(disc);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            var sound = _sound = assets.Sound(disc);
            sound.EnterField(); // 80077f18/80077f20 slots, 80085890 common field set
            Field.DialogueFont = assets.FontAsset(XenoFont.Load(disc));
            Host = new XenoFieldHost(Field, world, State)
            {
                Sound = sound, Drawings = new FieldSpriteDrawings(archive, data.Vram, assets), Overlay = XenoDisc.Unpack(disc.DirectoryFile(FieldVram.OverlayDirectory, FieldVram.OverlayFile)),
                Entrances = FieldSceneSource.Entrances(archive.Script), DialogueBlock = archive.Dialogue, KernelNames = XenoNames.Load(disc), Arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable()),
            };
            State.RandomEncounters = FieldEncounters.ForSection(archive.Encounters);
            State.Control.Field = loop.FieldId;
            Movies = new FieldMovieLoop(State.ScriptMovie, sound, new FieldMovieScreen(this, disc));
            Interpreter = FieldInterpreter.ForArchive(archive, new FieldVariableBank(world.Variables, State.Variables), Host);
            Host.Interpreter = Interpreter;
            Host.PortraitFile = file => DialoguePortraitPictures.File(disc, file);
            var kernelNames = Host.KernelNames;
            Host.Text = new FieldTextSource(XenoFont.Load(disc), XenoDisc.Unpack(disc.DirectoryFile(1, 5)),
                slot => XenoText.Encode(XenogearsAssets.NameResolver(world, kernelNames)(slot) ?? throw new InvalidOperationException($"Name slot {slot} has no name.")), world.PartyIdentity);
            world.Variables.Write(2, loop.FieldEntry);
            int entryTicks = State.Control.TransitionTicks; // 800a5eb4: 800afd14 as field init left it, kept over the startup scripts
            InterpreterCreated?.Invoke(Interpreter);
            Interpreter.Start();
            Host.FieldLoopRunning = true; // 80078164: the field loop runs after init
            // 800a5ed0: after field init (80070cc8 runs the startup scripts, 800a28d4 -> 800a1ec8) a pending music change
            // is requested (80085b20); 75 in a startup script names the field's music this way.
            if (sound.PendingMusic == -1) sound.RequestMusic(sound.RequestedMusic);
            // 800a5f0c: the field fades in from black over those frames (80071e58). A field change's overlay draws that
            // fade itself (FieldChangeOverlay's entering stage); otherwise the scene's fader does.
            if (State.Screen.FadeIn(entryTicks) && loop.FieldChange == null) Host.ScreenChanged(0);
            loop.DiscFieldReady(this);
        }
        catch (Exception error) { loop.FieldFailed($"Cannot run field {FieldId} from the disc: {error}"); }
    }

    /// <summary>
    /// One field frame (80078aac): camera, scripts (800a2030), the music step (80078b5c); then a requested movie starts
    /// the movie loop (800789a8). While the loop runs, each frame runs what its state allows (<see cref="FieldMovieFrame"/>)
    /// and one pass of the loop. <paramref name="buttons"/> is the held pad word (800afe9c, original layout).
    /// </summary>
    public void Tick(int buttons)
    {
        State.Input.SetButtons(buttons);
        if (Movies.Running)
        {
            switch (Movies.FieldWork)
            {
                case FieldMovieFrame.Scripts:                                // 800a7ec4 -> 80073f50 (buffer swap), 80075910: actor 0 only (800a2054), dialogue windows
                    DrawBuffer ^= 1; Interpreter.Frame(); Host.DialogueFrame(); break;
                case FieldMovieFrame.Field: FieldFrame(); break;            // 80077dac + 8007554c
            }
            int pressed = State.Input.Pressed; State.Input.Pressed = 0;
            Movies.Frame(pressed);
            return;
        }
        FieldFrame();
        Movies.Begin(DrawBuffer);
    }

    /// <summary>800adb08: the draw buffer index, 0 at field start (80070ab0), toggled by each frame's swap (80077dac -> 80073fe0 -> 80073f50).</summary>
    public int DrawBuffer { get; private set; }

    private void FieldFrame()
    {
        DrawBuffer ^= 1;
        Host.CameraFrame();
        Interpreter.Frame();
        Host.DialogueFrame(); // 800756ac / 800756c4: the windows after the scripts
        Host.ScreenBounds(); // the actor draw pass (80075b44): +4 bit 0x200 off screen
        Interpreter.SoundSources.Frame(Interpreter); // 8007557c -> 80086908: positional sounds after the scripts
        _sound.FieldFrame(); // field main loop 80078aac -> 80078b5c: the music step
        State.Screen.Warp.Frame(); // 80075638 -> 800a4dac: the distortion's parameters and phases (the engine draws it)
        Field.AdvancePresentation(); // the frame's draw (800756f0): the scene's jobs (camera moves, fader, windows) step once
        State.Input.Pressed = 0; // 80074754 builds the pressed word per frame: this frame's edges are spent
        // The field main loop leaves when 800adbec is clear (80079514): the transition owner holds the destination.
        // 80078494..80078520: it also waits for the music step (8004f308 == 0) and the fader's frames (800b2118 == 0).
        if (State.Transition.Phase == FieldTransitionPhase.Ready && _sound.PendingMusic == 0 && (short)State.Screen.Effects[0].Ticks == 0)
        {
            var destination = State.Transition.Destination;
            // 800a5c40: the field leaves in the style 12 chose (800b0048 / 800afd14; 2 over 0x20 frames by default).
            GetNode<TitleLoop>("/root/TitleLoop").BeginDiscFieldChange(Field, destination);
        }
        // A launch this frame (71 / fe 84, 800adb88): the main loop leaves the field for the battle mode after the frame.
        var loop = GetNode<TitleLoop>("/root/TitleLoop");
        if (State.BattleHandoff.Active is { } battle && loop.DiscBattleRequest == null) loop.StartDiscBattle(battle);
    }
}
