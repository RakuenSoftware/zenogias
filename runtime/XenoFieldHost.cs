using Wol.Engine.World;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The field interpreter's host in the game: every member routes to an existing owner. Script variables are the
/// banks of <see cref="XenoWorld"/> and <see cref="XenoFieldState"/> (through <see cref="FieldVariableBank"/>);
/// field-local words (party actors, transitions) are <see cref="XenoFieldState"/>'s; presentation is the engine's
/// <see cref="FieldScene"/>. Family lanes add members to <see cref="IFieldHost"/> and implement them here.
/// </summary>
public sealed class XenoFieldHost : IFieldHost
{
    public XenoFieldHost(FieldScene scene, XenoWorld world, XenoFieldState field)
    {
        Scene = scene; World = world; Field = field;
    }

    public FieldScene Scene { get; }
    public XenoWorld World { get; }
    public XenoFieldState Field { get; }

    /// <summary>800adb1c: a field change is in progress (the transition owner has a request).</summary>
    public bool ScriptsSuspended => Field.Transition.Phase != FieldTransitionPhase.Idle;
    /// <summary>800adb74 == 1: a field movie plays (the movie owner is active).</summary>
    public bool FirstActorOnly => Field.Movie.Active != null;
    /// <summary>800b21cc; no script sets it yet on the disc path.</summary>
    public bool PartyActorsSuspended => false;
    public int PartyActor(int slot) => Field.PartyActors[slot];
    /// <summary>The field's input owner: held (masked by d5's enable mask) and accumulated words.</summary>
    public int Buttons => Field.Input.Buttons;
    public int AccumulatedButtons { get => Field.Input.Accumulated; set => Field.Input.Accumulated = value; }
    /// <summary>Sprite setups requested by scripts (80076ac0), in order.</summary>
    public readonly System.Collections.Generic.List<(int Actor, FieldSpriteSetup Setup)> Sprites = new();
    /// <summary>The field's sprite drawings (the one sprite-bank decoder over the archive's banks and the field VRAM).</summary>
    public FieldSpriteDrawings? Drawings { get; set; }
    public void ActorSprite(int actor, in FieldSpriteSetup setup) { Sprites.Add((actor, setup)); Drawings?.Bind(Scene, actor, setup); }
    /// <summary>80062590: the campaign's party (XenoWorld, the one roster).</summary>
    public int PartyCharacter(int slot) => World.PartyIdentity(slot);
    /// <summary>d6: the engine's dialogue transition length (FieldScene.SetDialogueTransition); the mode word has no other reader yet.</summary>
    public int DialogueTransitionMode { get; private set; }
    public void DialogueTransition(int mode, int ticks) { DialogueTransitionMode = mode; if (ticks >= 0) Scene.SetDialogueTransition(ticks); }
    // ---- dialogue windows: the retail records (FieldDialogueWindows) bound to the engine's dialogue presenter ----

    public FieldDialogueWindows DialogueWindows { get; } = new();
    /// <summary>The field's dialogue block (archive section 7, 800adbf0).</summary>
    public byte[] DialogueBlock { get; set; } = [];
    /// <summary>Kernel name slots (directory 16 file 1) for name controls; entered names come from XenoWorld.Names.</summary>
    public string[] KernelNames { get; set; } = [];
    /// <summary>Decoded message to engine message (the one text decoder, the dialogue loader); set by the field view.</summary>
    public System.Func<Xeno.Disc.TextMessage, DialogueMessage>? Messages { get; set; }
    /// <summary>800adb2c / 800afd04 / 800adb64: their owners (field change, menus) do not hold dialogue on the disc path yet.</summary>
    public bool DialogueSuppressed => false;
    /// <summary>800286cc: the disc path streams nothing while a field runs.</summary>
    public bool DialogueDiscBusy => false;
    /// <summary>8009c154: portraits are not loaded asynchronously here; the window opens with the portrait id in its request.</summary>
    public bool DialoguePortraitReady(int portrait) => true;
    /// <summary>800af98c from the scene camera's yaw (4096 per turn).</summary>
    public int CameraAngle => (int)System.Math.Round(Scene.Camera.GlobalRotation.Y / System.Math.Tau * 4096) & 0xfff;
    /// <summary>8007f814: the actor's point <paramref name="lift"/> source units off the ground, on the 320x224 screen.</summary>
    public (int X, int Y) ActorScreenPoint(int actor, int lift)
    {
        if (!Scene.Actors.TryGetValue(actor.ToString(), out var node)) return (160, 112);
        var point = Scene.Camera.UnprojectPosition(node.GlobalPosition + Godot.Vector3.Up * (-lift / 64f));
        var size = Scene.GetViewport().GetVisibleRect().Size;
        return ((int)(point.X * 320 / size.X), (int)(point.Y * 224 / size.Y));
    }

    /// <summary>8007f8dc: the record takes owner and anchor (8007fda8/8007fdb8) and the engine shows the message.</summary>
    public void OpenDialogueWindow(in FieldDialogueRequest request)
    {
        var window = DialogueWindows[request.Window];
        window.Owner = (short)request.Owner; window.Actor = (short)request.Anchor; window.Closing = 0; window.State = 1;
        var text = Xeno.Disc.XenoText.Message(DialogueBlock, request.Message, XenogearsAssets.NameResolver(World, KernelNames));
        var message = Messages?.Invoke(text) ?? XenogearsAssets.Dialogue(text);
        var style = new DialogueStyle(new(request.X, request.Y), new(request.Width * 4 + 16, request.Height * 14 + 8), new(8, 8));
        var opened = Scene.OpenDialogue(request.Owner.ToString(), message, style);
        if (opened != Godot.Error.Ok) throw new System.InvalidOperationException($"Dialogue window {request.Window} for actor {request.Owner} did not open: {opened}");
    }

    /// <summary>A handler set the record's state to 0: the presenter closes it and the record is free again.</summary>
    public void DialogueWindowClosing(int index)
    {
        var window = DialogueWindows[index];
        Scene.CloseDialogue(window.Owner.ToString());
        Free(window);
    }

    /// <summary>Once per field frame before the scripts: records whose engine window the player closed are freed.</summary>
    public void SyncDialogueWindows()
    {
        foreach (var window in DialogueWindows.Windows)
            if (window.Age != 0xffff && !Scene.Dialogues.ContainsKey(window.Owner.ToString())) Free(window);
    }

    private static void Free(FieldDialogueWindow window) { window.Age = 0xffff; window.Owner = -1; window.Actor = -1; window.State = 0; window.Flags = 0; }
}
