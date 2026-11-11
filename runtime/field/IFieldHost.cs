namespace Xeno.Field;

/// <summary>
/// Everything a field opcode handler reaches outside the interpreter. The interpreter owns only the script state
/// (slots, PCs, call stacks, the per-frame budget); every other word is owned elsewhere and reached through this
/// interface, which the runtime implements by routing to the existing owners:
/// <list type="bullet">
/// <item>engine actors, motion, camera, dialogue windows, sound and the scene lifecycle: the wol-engine field scene
/// (actors and their placement/animation, camera rig, dialogue presenter, sound host, transitions);</item>
/// <item>typed game state (party, roster, items, money, names, gears): <c>XenoWorld</c>, the one campaign state;</item>
/// <item>field-local state of the running field (encounters, triggers, party actor mapping): <c>XenoFieldState</c>.</item>
/// </list>
/// The variable bank is passed separately (<see cref="FieldVariableBank"/>, a router over the same two owners).
/// Opcode families are added by giving their handlers the host members they need; a member is added here only
/// when a retail handler is implemented against it, with the handler address in its comment.
/// </summary>
public interface IFieldHost
{
    /// <summary>
    /// Whether the actor's field entity takes part in script scheduling this frame: field entity +0x58 &amp; 0xf00
    /// non-zero (800a20a4). Actors outside that state keep their slots but do not run.
    /// </summary>
    bool ActorScheduled(int actor);

    /// <summary>
    /// Field change in progress (800adb1c set) with one of 800adbe0/800adbe4/800adbec still clear: the frame's
    /// script loop stops before the next actor (800a20d4) and a running script stops after its instruction (800a1f94).
    /// </summary>
    bool ScriptsSuspended { get; }

    /// <summary>800adb74 == 1 (a movie in the field): the frame's script loop runs actor 0 only (800a2054).</summary>
    bool FirstActorOnly { get; }

    /// <summary>
    /// 800b21cc: while set, actors that are mapped to a party slot (8005a444..8005a44c) are not run (800a215c).
    /// </summary>
    bool PartyActorsSuspended { get; }

    /// <summary>
    /// The field actor of party slot 0..2 (8005a444 + 4*slot), 0xff when the slot is empty. Actor operands 0xff, 0xfe
    /// and 0xfd name party slots 0, 1 and 2 (8009cdb4).
    /// </summary>
    int PartyActor(int slot);

    /// <summary>
    /// After an actor's entry-0 script ran at field start without setting up its graphics (800a2f40), retail
    /// gives it the default setup 80076ac0(actor, 0, [800afb1c] model 0, 0, 0, 0x80, 0) and flag 0x800 in +4.
    /// </summary>
    void DefaultActorGraphics(int actor);
}

/// <summary>A minimal host with no engine behind it (every actor scheduled, nothing suspended): for scripts and tests that only use the interpreter's own opcodes.</summary>
public class UnboundFieldHost : IFieldHost
{
    private readonly int[] _party;
    public UnboundFieldHost(params int[] party) { _party = party.Length == 3 ? party : [0xff, 0xff, 0xff]; }
    public virtual bool ActorScheduled(int actor) => true;
    public virtual bool ScriptsSuspended => false;
    public virtual bool FirstActorOnly => false;
    public virtual bool PartyActorsSuspended => false;
    public virtual int PartyActor(int slot) => _party[slot];
    public virtual void DefaultActorGraphics(int actor) { }
}
