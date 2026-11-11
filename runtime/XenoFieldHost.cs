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
    /// <summary>8009cd18 over the engine's dialogue owner: the actor's window is open while the scene shows it. The window's
    /// actor field is the actor itself until the anchored openers (d4/fc) record another.</summary>
    public bool DialogueWindowOpenFor(int actor) => Scene.Dialogues.ContainsKey(actor.ToString());
    public int DialogueWindow(int actor) => DialogueWindowOpenFor(actor) ? WindowActors.GetValueOrDefault(actor, actor) : -1;
    /// <summary>Window actor fields recorded by the openers (8009c5a8), by owner.</summary>
    public readonly System.Collections.Generic.Dictionary<int, int> WindowActors = new();
    /// <summary>80062590: the campaign's party (XenoWorld, the one roster).</summary>
    public int PartyCharacter(int slot) => World.PartyIdentity(slot);
    /// <summary>d6: the engine's dialogue transition length (FieldScene.SetDialogueTransition); the mode word has no other reader yet.</summary>
    public int DialogueTransitionMode { get; private set; }
    public void DialogueTransition(int mode, int ticks) { DialogueTransitionMode = mode; if (ticks >= 0) Scene.SetDialogueTransition(ticks); }
    /// <summary>f4 0 (8009bf14): the window closes (the scene's close records the answer and releases waits).</summary>
    public void CloseDialogueWindow(int actor) => Scene.CloseDialogue(actor.ToString());
}
