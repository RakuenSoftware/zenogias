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
    /// 80076ac0(actor, vram slot, sprite setup, clut bank, clut x, p6, p7): gives the actor its sprite drawing from
    /// member <see cref="FieldSpriteSetup.BankMember"/> of the archive's sprite-bank section and places it at the
    /// actor's position (800a0c94). Callers: bc (800a0d74), field start for actors whose entry 0 did not set up
    /// graphics (800a2f68), the 0b/16 initialisers.
    /// </summary>
    void ActorSprite(int actor, in FieldSpriteSetup setup);

    /// <summary>Pad-1 words as the field reads them: the held buttons (800afe9c, read by 31/e2 at 800961a4) and the
    /// buttons pressed since the last 33 (800afc6c, read by 32/e3, cleared by 33 at 80096204).</summary>
    int Buttons { get; }
    int AccumulatedButtons { get; set; }

    /// <summary>8009cd18: the actor's open dialogue window (one of the four window records at 800c26b0, stride 0x498, whose
    /// owner +0x3fe is the actor and whose +0x3f6 is 0); returns the window's actor field (+0x400, the field actor whose
    /// script entity +4 bit 0x200 9c waits on), or -1 when the actor has none.</summary>
    int DialogueWindow(int actor);
    /// <summary>f4 0 (8009bf14), 9c (8009bc78): starts closing the actor's open dialogue window (window +0x3fc = 0).</summary>
    void CloseDialogueWindow(int actor);
    /// <summary>80062590 + 4*slot: the character identity in party slot 0..2 (0xff empty); fe0d portraits 0xfd..0xff.</summary>
    int PartyCharacter(int slot);
    /// <summary>d6 (800925a0): the dialogue window transition mode (800b217c) and, for modes 0/1/2, its length in frames
    /// (800b21d6 = 8/6/4); <paramref name="ticks"/> is -1 when the mode leaves the length.</summary>
    void DialogueTransition(int mode, int ticks);
}

/// <summary>The arguments of 80076ac0 after the actor: VRAM slot, sprite-bank member, CLUT bank, CLUT x, and the two
/// trailing words (0x80 and 0/1 at every caller read so far).</summary>
public readonly record struct FieldSpriteSetup(int VramSlot, int BankMember, int ClutBank, int ClutX, int Scale, int Mode);

/// <summary>A minimal host with no engine behind it (every actor scheduled, nothing suspended): for scripts and tests that only use the interpreter's own opcodes.</summary>
public class UnboundFieldHost : IFieldHost
{
    private readonly int[] _party;
    public UnboundFieldHost(params int[] party) { _party = party.Length == 3 ? party : [0xff, 0xff, 0xff]; }
    public virtual bool ScriptsSuspended => false;
    public virtual bool FirstActorOnly => false;
    public virtual bool PartyActorsSuspended => false;
    public virtual int PartyActor(int slot) => _party[slot];
    public int Buttons { get; set; }
    public int AccumulatedButtons { get; set; }
    public readonly System.Collections.Generic.List<(int Actor, FieldSpriteSetup Setup)> Sprites = new();
    public virtual void ActorSprite(int actor, in FieldSpriteSetup setup) => Sprites.Add((actor, setup));
    /// <summary>Open windows: owner actor -> the window's actor field.</summary>
    public readonly System.Collections.Generic.Dictionary<int, int> OpenWindows = new();
    public virtual int DialogueWindow(int actor) => OpenWindows.TryGetValue(actor, out int window) ? window : -1;
    public virtual void CloseDialogueWindow(int actor) => OpenWindows.Remove(actor);
    public int[] PartyCharacters = [0xff, 0xff, 0xff];
    public virtual int PartyCharacter(int slot) => PartyCharacters[slot];
    public (int Mode, int Ticks) Transition = (0, 8);
    public virtual void DialogueTransition(int mode, int ticks) => Transition = (mode, ticks < 0 ? Transition.Ticks : ticks);
}
