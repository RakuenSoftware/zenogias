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
    /// <summary>Actors that asked for 80076ac0's default graphics (sprite bank 0 model 0). The sprite lane draws them; until
    /// its bank decoder is merged they are listed here and have no picture.</summary>
    public readonly System.Collections.Generic.List<int> DefaultGraphics = new();
    public void DefaultActorGraphics(int actor) => DefaultGraphics.Add(actor);
}
