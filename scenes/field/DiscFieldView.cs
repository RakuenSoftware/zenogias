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
                Entrances = FieldSceneSource.Entrances(archive.Script), EncounterTable = archive.Encounters, DialogueBlock = archive.Dialogue, KernelNames = XenoNames.Load(disc), Arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable()),
            };
            State.Control.Field = loop.FieldId;
            Interpreter = FieldInterpreter.ForArchive(archive, new FieldVariableBank(world.Variables, State.Variables), Host);
            Host.Interpreter = Interpreter;
            Host.PortraitFile = file => DialoguePortraitPictures.File(disc, file);
            var kernelNames = Host.KernelNames;
            Host.Text = new FieldTextSource(XenoFont.Load(disc), XenoDisc.Unpack(disc.DirectoryFile(1, 5)),
                slot => XenoText.Encode(XenogearsAssets.NameResolver(world, kernelNames)(slot) ?? throw new InvalidOperationException($"Name slot {slot} has no name.")), world.PartyIdentity);
            world.Variables.Write(2, loop.FieldEntry);
            Interpreter.Start();
            // 800a5ed0: after field init (80070cc8 runs the startup scripts, 800a28d4 -> 800a1ec8) a pending music change
            // is requested (80085b20); 75 in a startup script names the field's music this way.
            if (sound.PendingMusic == -1) sound.RequestMusic(sound.RequestedMusic);
            loop.DiscFieldReady(this);
        }
        catch (Exception error) { loop.FieldFailed($"Cannot run field {FieldId} from the disc: {error}"); }
    }

    /// <summary>One field frame of scripts (800a2030).</summary>
    public void Tick()
    {
        Host.CameraFrame();
        Interpreter.Frame();
        Host.DialogueFrame(); // 800756ac / 800756c4: the windows after the scripts
        Host.ScreenBounds(); // the actor draw pass (80075b44): +4 bit 0x200 off screen
        Interpreter.SoundSources.Frame(Interpreter); // 8007557c -> 80086908: positional sounds after the scripts
        _sound.FieldFrame(); // field main loop 80078aac -> 80078b5c: the music step
        // The field main loop leaves when 800adbec is clear (80079514): the transition owner holds the destination.
        if (State.Transition.Phase == FieldTransitionPhase.Ready)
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
