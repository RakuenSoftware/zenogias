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

    /// <summary>The script-written field camera registers (800af880..800afa10). Camera opcodes change them and then
    /// call <see cref="CameraChanged"/>, which hands the change to the engine's field camera.</summary>
    FieldCamera Camera { get; }
    /// <summary>A camera opcode changed <paramref name="change"/> in <see cref="Camera"/>.</summary>
    void CameraChanged(CameraChange change);
    /// <summary>The goal the drawn point eases toward: target 800af8c0, eye 800af8b0 (read by 60/64/ab, ad/ae).</summary>
    Fixed3 CameraGoal(CameraFocus focus);
    /// <summary>The drawn point: target 800af890, eye 800af880 (read by fe a8 / fe a9; ac's snap writes them).</summary>
    Fixed3 CameraDrawn(CameraFocus focus);
    /// <summary>A track of the part still runs: target 800af93e, eye 800af960 nonzero (read by ef, 8008fa38).</summary>
    bool CameraMoving(CameraFocus focus);
    /// <summary>The follow camera the frame update keeps (heading 800af9e6, pitch 800af9fc, distance 800af9f8,
    /// zoom 800af9fe), read by 99 and fe 6d into the snapshot.</summary>
    CameraFollow CameraFollow { get; }
    /// <summary>The screen colour effects (800b20fc, f1); <see cref="ScreenChanged"/> hands a started layer to the engine.</summary>
    FieldScreen Screen { get; }
    void ScreenChanged(int layer);
    /// <summary>e7 changed the clear colour (<see cref="FieldScreen.BackgroundRed"/>..).</summary>
    void BackgroundChanged();
    /// <summary>Light and depth-cue words (<see cref="FieldLighting"/>); <see cref="LightingChanged"/> hands them to the engine.</summary>
    FieldLighting Lighting { get; }
    void LightingChanged(bool fog);
    /// <summary>Kernel ratan2 8004b32c over the boot executable's octant table (f3).</summary>
    Xeno.Battling.BattlingArctangent Arctangent { get; }
    /// <summary>98 / 12 wait while one of 800adb2c (set), 8004f308 (-1) or 800adb90 (set) says the field is busy.</summary>
    bool FieldBusy { get; }
    /// <summary>800adb70: a movie start is requested (98 waits for it).</summary>
    bool MovieRequested { get; }
    /// <summary>800af98c: the view heading the frame update derives from the goals (ratan2(target - eye) - 0x400, 80073a64).</summary>
    int CameraViewHeading { get; }
    /// <summary>The controlled actor's (800b226c) script entity +0x106 direction (4096 per turn).</summary>
    int ControlledDirection { get; }
    /// <summary>98 / 12 cleared 800adbec: the field leaves for <see cref="FieldControl.Field"/> at entry variable 2.</summary>
    void FieldChangeRequested();
    /// <summary>Field lifecycle and control words (<see cref="FieldControl"/>).</summary>
    FieldControl Control { get; }
    /// <summary>800b21d0: the menu button does not open the main menu (fe 4f clears, fe 50 / fe 54 set, fe 53 clears).</summary>
    bool MenuDisabled { get; set; }
    /// <summary>800b21d1: the compass is not drawn (fe 51 clears, fe 52 / fe 54 set, fe 53 clears).</summary>
    bool CompassHidden { get; set; }
    /// <summary>The position of an actor (its entity +0x20/+0x24/+0x28 through 800afb10 + 0x5c*actor, +0x4c), read by 62/66.</summary>
    Fixed3 ActorPosition(int actor);
    /// <summary>8009cd18: the actor has an open dialogue window (one of the four windows at 800c2aa0, stride 0x498,
    /// whose owner +0x0e is the actor and whose +0x06 is 0).</summary>
    bool DialogueWindowOpen(int actor);
    /// <summary>f4 with operand 0 (8009bf14): starts closing the actor's open dialogue window (window +0x0c = 0).</summary>
    void CloseDialogueWindow(int actor);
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
    public FieldCamera Camera { get; } = new();
    public readonly System.Collections.Generic.List<CameraChange> CameraChanges = new();
    /// <summary>Records the change; a snap puts the drawn point on the track start, as ac does (800af890 / 800af880).</summary>
    public virtual void CameraChanged(CameraChange change)
    {
        CameraChanges.Add(change);
        if (change == CameraChange.TargetSnap) TargetDrawn = Camera.TargetStart;
        if (change == CameraChange.EyeSnap) EyeDrawn = Camera.EyeStart;
    }
    public Fixed3 TargetGoal, EyeGoal, TargetDrawn, EyeDrawn;
    public int Zoom = 0x1000;
    public virtual Fixed3 CameraGoal(CameraFocus focus) => focus == CameraFocus.Target ? TargetGoal : EyeGoal;
    public virtual Fixed3 CameraDrawn(CameraFocus focus) => focus == CameraFocus.Target ? TargetDrawn : EyeDrawn;
    public virtual bool CameraMoving(CameraFocus focus) => Camera.Ticks(focus) != 0;
    public virtual CameraFollow CameraFollow => new(Camera.Heading, Camera.Pitch, Camera.Distance, Zoom);
    public FieldScreen Screen { get; } = new();
    public FieldControl Control { get; } = new();
    public bool FieldBusy { get; set; }
    public bool MovieRequested { get; set; }
    public int CameraViewHeading { get; set; }
    public int ControlledDirection { get; set; }
    public int FieldChanges;
    public virtual void FieldChangeRequested() => FieldChanges++;
    public Xeno.Battling.BattlingArctangent? Ratan2;
    public Xeno.Battling.BattlingArctangent Arctangent => Ratan2 ?? throw new System.InvalidOperationException("The test host has no ratan2 table.");
    public FieldLighting Lighting { get; } = new();
    public virtual void LightingChanged(bool fog) { }
    public bool MenuDisabled { get; set; }
    public bool CompassHidden { get; set; }
    public virtual void ScreenChanged(int layer) { }
    public virtual void BackgroundChanged() { }
    public readonly System.Collections.Generic.Dictionary<int, Fixed3> Positions = new();
    public virtual Fixed3 ActorPosition(int actor) => Positions.TryGetValue(actor, out var position) ? position : throw new System.ArgumentOutOfRangeException(nameof(actor), $"Actor {actor} has no position.");
    public readonly System.Collections.Generic.HashSet<int> OpenWindows = new();
    public virtual bool DialogueWindowOpen(int actor) => OpenWindows.Contains(actor);
    public virtual void CloseDialogueWindow(int actor) => OpenWindows.Remove(actor);
}
