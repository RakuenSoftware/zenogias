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
    /// <summary>Sprite setups requested by scripts (80076ac0). Drawing them is the sprite lane's (its bank decoder feeds
    /// FieldScene's character binding); until it is merged they are kept here and the actor has no picture.</summary>
    public readonly System.Collections.Generic.List<(int Actor, FieldSpriteSetup Setup)> Sprites = new();
    public void ActorSprite(int actor, in FieldSpriteSetup setup) => Sprites.Add((actor, setup));
    /// <summary>The game's one sound service (<see cref="XenogearsAssets.Sound"/>).</summary>
    public required IFieldSound Sound { get; init; }
    /// <summary>800adb1c: the transition owner has a field change request.</summary>
    public bool FieldChangeRequested => Field.Transition.Phase != FieldTransitionPhase.Idle;
    /// <summary>8008a558: disc reads complete synchronously at runtime, so the reader is never busy.</summary>
    public bool DiscBusy => false;
    /// <summary>800adbdc: the field runs until its exit (80079514); the disc field view lives exactly that long.</summary>
    public bool FieldRunning => true;
}
