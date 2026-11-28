// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// The disc battle's on-screen interface: <see cref="BattleInterface"/> over the interface decoded from the disc at load
/// (<see cref="BattleInterfaceSource.Combat"/>: glyphs through the one VRAM loader, labels through the one font) drawn by the
/// shared <see cref="BattleHud"/> (command ring and lists, party window, Gear cockpit, target cursors).
/// </summary>
public partial class DiscBattleView
{
    /// <summary>Actor ids of the target cursors: 9000 + slot (one per combatant).</summary>
    public const int MarkerActorBase = 9000;
    private BattleInterface? _interface, _resultInterface;
    private BattleHud? _hud;
    private XenoFont? _font;
    private XenoDisc? _disc;
    private BattleResultScreen? _result;
    private int _held, _pressed;
    /// <summary>The HUD drawn as retail packets (<see cref="BattleHudFrame"/>) through the one packet presenter over the
    /// PlayStation's 320 x 224 frame.</summary>
    private BattleHudFrame? _hudFrame;
    private readonly MenuFramePresenter _hudPresenter = new();
    private CanvasLayer? _hudLayer;
    private Wol.Engine.Ui.ScreenPolygonCanvas? _hudCanvas;
    private readonly BattleHudMember[] _hudMembers = new BattleHudMember[3];
    private bool _hudOpened;
    private BattlePresentedAction _presentedAction;
    private BattleEncounter? _presentedEncounter;
    /// <summary>Only the current queue's actually presented labels, poses and effects; never prepared future rows.</summary>
    public BattlePresentedAction PresentedAction
    {
        get=>ReferenceEquals(_presentedEncounter,Encounter) && _presentedAction.QueueId==Encounter.State.Queue.Running?_presentedAction:default;
        private set{_presentedEncounter=Encounter;_presentedAction=value;}
    }
    /// <summary>The enemy set's name table (directory 13 file 2 * set from u16 +30h, the table 800c3ddc names).</summary>
    private byte[] _enemyNames = [];
    private BattleHudSource? _hudSource;
    /// <summary>The turn the labels last began (80071b94), the input count the Deathblow display was built for and the turn it
    /// belongs to.</summary>
    private long _labelTurn = -1, _deathblowTurn = -1;
    private int _deathblowInputs;
    /// <summary>The label the condition message is rendered into (80071964: 800d39c0, label 7), the message last rendered and
    /// whether it is shown.</summary>
    private const int MessageLabel = 7;
    private long _messageRendered;
    private bool _messageShown;
    private bool _hideLabelsNext;
    /// <summary>The command page of the previous frame's command step (-1 outside a command phase).</summary>
    private int _hudPage = -1;
    /// <summary>The packets of the HUD frame shown last (for validators).</summary>
    public Xeno.Menu.MenuOrderTable? HudFrame => _hudFrame?.Table;

    /// <summary>The victory result program (801e252c) on the result interface decoded from the disc (directory 18 file 0),
    /// one battle tick at a time with this tick's newly pressed buttons; true once the player closed it.</summary>
    private bool AdvanceResultScreen()
    {
        if (_result == null)
        {
            _resultInterface = new BattleInterface(Field, BattleInterfaceSource.Result(_disc!, _font!));
            _result = new BattleResultScreen(Field, _resultInterface);
        }
        bool closed = _result.Advance(Encounter, _pressed, out bool consumed);
        if (consumed) _pressed = 0;
        return closed;
    }

    /// <summary>Before the arena loads: the target cursor's model (boot executable 0xcf6c) and one cursor object per
    /// combatant, hidden until a selection shows it.</summary>
    private static void AddTargetMarkers(Godot.Collections.Dictionary document, BattleState state, XenoDisc disc)
    {
        var models = document["models"].AsGodotArray(); int model = models.Count;
        models.Add(FieldDiscDocument.Models([BattleInterfaceSource.TargetMarker(disc.Executable())], null)[0]);
        var objects = document["objects"].AsGodotArray();
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
            if (state[slot].Filled) objects.Add(new Godot.Collections.Dictionary { ["id"] = MarkerActorBase + slot, ["model"] = model, ["position"] = new Godot.Collections.Array { 0, 0, 0 }, ["sprite"] = false });
    }

    /// <summary>The combat interface of this battle's enemy set, then the HUD.</summary>
    private void StartInterface(XenoDisc disc, int enemySet)
    {
        _font = XenoFont.Load(disc); _disc = disc;
        var state = Encounter.State;
        _interface = new BattleInterface(Field, BattleInterfaceSource.Combat(disc, enemySet, _font));
        var markers = new string?[BattleState.SlotCount];
        for (int slot = 0; slot < BattleState.SlotCount; slot++) if (state[slot].Filled) markers[slot] = (MarkerActorBase + slot).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _hud = new BattleHud(Field, _interface, markers);
        // The combat interface's uploads (glyph sprites, each slot's portrait) into the battle's one VRAM.
        var party = new int[3];
        for (int slot = 0; slot < 3; slot++) party[slot] = state[slot].Filled ? state[slot].Character.Id : -1;
        _hudSource = BattleHudSource.Load(disc, Vram, party);
        _hudFrame = new BattleHudFrame(_hudSource) { Labels = _hudSource.Labels(), Deathblow = _hudSource.DeathblowDisplay() };
        var setFile = disc.DirectoryFile(13, enemySet * 2);
        _enemyNames = setFile.AsSpan(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(setFile.AsSpan(0x30))).ToArray();
        _hudPresenter.Vram = Vram;
        _hudLayer = new CanvasLayer { Layer = 1 }; AddChild(_hudLayer);
        // The world order table's front entry (the hit display) under the HUD: drawn after every other world entry.
        _worldFrontCanvas = MenuFramePresenter.Canvas(); _hudLayer.AddChild(_worldFrontCanvas);
        _hudCanvas = MenuFramePresenter.Canvas(); _hudLayer.AddChild(_hudCanvas);
        Playback.Interface = PresentAction;
    }

    /// <summary>The queued actions that draw on the interface or the camera instead of an effect program: the attack name
    /// (of the owner, or of the actor) shown at its row or removed, and the queued camera selection (800bc404 over the
    /// action's target mask) unless the battle event holds the camera (camera mode 2).</summary>
    private void PresentAction(BattleAction action)
    {
        var state = Encounter.State; int actor = state.Queue.Actor?.Slot ?? throw new InvalidOperationException("An interface action has no acting slot.");
        var queue=state.Queue;
        if(PresentedAction.QueueId!=queue.Running)PresentedAction=new(queue.Running,queue.Program,actor,queue.Actor!.Character,false,false,false,false,0);
        bool own=action.Owner==0;
        if(action.Kind==BattleActionKind.DefaultAnimation && own)PresentedAction=PresentedAction with{PoseShown=true};
        if(action.Kind==BattleActionKind.Attack)
        {
            var actual=own?state[actor]:state[action.Owner-1];
            int clear=Encounter.RecordRemovesPhysicalAccuracy(actual,action.DamageRecord)?action.TargetMask:0;
            PresentedAction=PresentedAction with{AttackShown=true,ActorAttackShown=PresentedAction.ActorAttackShown||own,AccuracyCleanseMask=PresentedAction.AccuracyCleanseMask|clear};
        }
        switch (action.Kind)
        {
            case BattleActionKind.ShowName:
                // 80078658 rendered the row's name into the label its record holds (+172h) when the plan was built; 80079e18
                // shows it. A row past the eighth label has none.
                if (_hudFrame?.Labels is { } labels && action.Label > 0) { labels.Name(action.Label, EnemyName(action.Name)); labels.Show(action.Label); if(own)PresentedAction=PresentedAction with{NameShown=true}; }
                break;
            case BattleActionKind.HideName:
                // 80079e4c(the record's +172h): the label rendered last when the hide row was built.
                if (_hudFrame?.Labels is { } shown && action.Label >= 0) shown.Hide(action.Label);
                break;
            case BattleActionKind.Camera:
                if (state.Script is { CameraMode: 2 }) break;
                FrameCamera(action.TargetMask); break;
        }
    }

    /// <summary>One frame of the interface: the command phase (ring, lists) unless an action plays or the battle ended, the
    /// enemy's attack name (queued by the AI's name request), then the status pieces.</summary>
    /// <summary>The HUD ticks (8008a9c0) of the current frame: one per vertical blank.</summary>
    private int _hudTicks = 1;
    private void PresentInterface()
    {
        if (_hud == null) return;
        PresentHitNumbers();
        var state = Encounter.State;
        if (_result != null) { _hud.Hide(state); _hudCanvas?.Show([], MenuFramePresenter.Frame); return; }
        // 80071a8c at the end of an enemy's turn: every label and both windows hidden.
        if (state.Queue.NameNext && state.Queue.Actor is { Slot: >= 3 }) { _hudFrame?.Labels?.HideAll(); state.Queue.NameNext = false; }
        // A sprite without a drawn frame stands at height 0 until its first frame shows.
        _hud.PresentStatus(Encounter, static _ => 0);
        _hud.PresentRigPulse(Encounter, slot => _gearBodies[slot] != null, GearTargetBack);
        ScaleTargetMarkers();
        PresentHudFrame();
    }

    /// <summary>Entry <paramref name="index"/> of the enemy set's name table (80033728 over 800c3ddc).</summary>
    private byte[] EnemyName(int index) => BattleInterfaceSource.Entry(_enemyNames, index) ?? throw new InvalidOperationException($"The enemy set has no name {index} (800c3ddc).");

    /// <summary>
    /// The interface events of the turn loop that change the HUD's labels and the Deathblow display:
    /// <list type="bullet">
    /// <item>80071b94, a turn's start: the label counter 800c3e8c back to 1; for an enemy's turn (not a reaction) whose
    /// placement byte lacks 80h and whose status +34h lacks 400h, its name (800c3e3d + slot = type + 1) as label 0 with window 5
    /// (80071d18..80071d88).</item>
    /// <item>800861d0 after each accepted on-foot attack input (the turn's input count grew), with the turn's codes, its
    /// trigger count +2e4h, the character's Deathblow word, loadout and the slot's command flags; 800800e8 clears the display
    /// (work2 + a8h) when the command phase ends.</item>
    /// </list>
    /// </summary>
    private void PresentInterfaceEvents()
    {
        if (_hudFrame == null || _hudSource == null) return;
        var state = Encounter.State; var cycle = state.Cycle;
        if (cycle.Stage == TurnStage.Active && cycle.Requested != _labelTurn)
        {
            _labelTurn = cycle.Requested; _hudFrame.Labels?.BeginTurn();
            var actor = (uint)cycle.Slot < BattleState.SlotCount ? state[cycle.Slot] : null;
            if (actor is { Filled: true } && cycle.Slot >= 3 && (actor.HiddenState & 0x80) == 0 && (actor.Character.Status34 & 0x400) == 0 && actor.EnemyType >= 0)
            {
                _hudFrame.Labels?.EnemyName(EnemyName(actor.EnemyType + 1));
                // 80071d8c..80071e0c: a turn the enemy cannot take is not played; 80071a8c hides the name after one frame.
                _hideLabelsNext = cycle.Kind == TurnKind.Skipped;
            }
        }
        else if (_hideLabelsNext) { _hudFrame.Labels?.HideAll(); _hideLabelsNext = false; }
        // 80071964: the condition message rendered into label 7; 80071ae0 shows it (window 4) and hides it.
        var message = state.Message;
        if (_hudFrame.Labels is { } labels)
        {
            if (message.Rendered != _messageRendered)
            {
                _messageRendered = message.Rendered;
                labels.Name(MessageLabel, BattleInterfaceSource.Entry(_hudSource.Messages, message.Text) ?? throw new InvalidOperationException($"The battle messages have no entry {message.Text} (80033728 over [800d39f0])."));
            }
            bool shown = message.Stage == BattleMessage.Step.Shown;
            if (shown != _messageShown) { _messageShown = shown; if (shown) labels.Show(MessageLabel); else labels.Hide(MessageLabel); }
        }
        var display = _hudFrame.Deathblow;
        if (display == null) return;
        if (display.Shown && (cycle.Requested != _deathblowTurn || cycle.Completed == cycle.Requested)) { display.Clear(); _deathblowInputs = 0; }
        if ((uint)cycle.Slot < 3 && cycle.Completed != cycle.Requested && state[cycle.Slot].Mounted)
        {
            // 80083edc: 80086f98 after each strength input of the Gear's attack page (+2e7h counts them).
            if (cycle.Requested != _deathblowTurn) { _deathblowTurn = cycle.Requested; _deathblowInputs = 0; display.BeginGearTurn(); }
            var actor = state[cycle.Slot]; var character = actor.Character; var masks = _hudSource.Ring.CommandMasks;
            var attacks = Encounter.GearAttacks.ToArray();
            for (; _deathblowInputs < Math.Min(state.GearStep, state.GearInputs.Length); _deathblowInputs++)
            {
                int target = actor.CurrentTarget;
                bool marked = (uint)target < BattleState.SlotCount && state[target].Filled && (state[target].Character.EntityFlags & 0x80) != 0;
                display.GearInput(state.GearInputs[_deathblowInputs], _deathblowInputs, state.GearTurnLevel, marked, character.Gear.Id, character.Abilities2,
                    k => (actor.CommandTable & masks[k]) != 0, row => (uint)row < (uint)attacks.Length ? attacks[row].Fuel : 0);
            }
        }
        if ((uint)cycle.Slot < 3 && cycle.Completed != cycle.Requested && !state[cycle.Slot].Mounted)
        {
            if (cycle.Requested != _deathblowTurn) { _deathblowTurn = cycle.Requested; _deathblowInputs = 0; }
            if (state.InputCount > _deathblowInputs)
            {
                var actor = state[cycle.Slot]; var character = actor.Character; var masks = _hudSource.Ring.CommandMasks;
                display.Input(state.InputCodes.AsSpan(0, state.InputCount), state.DeathblowsTriggered, character.Id, character.CommandLoadout, character.Abilities0,
                    k => (actor.CommandTable & masks[k]) != 0);
                _deathblowInputs = state.InputCount;
            }
        }
    }

    /// <summary>The party window of this frame as retail packets: each party slot from the live combatant, the HUD mode
    /// 800c3e4c (the battle event's, 1 without one) and 800c492a (the effect interpreter's sub 6ah).</summary>
    private void PresentHudFrame()
    {
        if (_hudFrame == null || _hudCanvas == null) return;
        var state = Encounter.State;
        PresentInterfaceEvents();
        // A list (Items 8008bed8, techniques, Special Options) clears the ring's work2 + cbh while it or its target selection
        // is open; the command-area gauge goes with it, the AP dividers (work2 + 97h) stay.
        bool listed = state.Selection.Stage is BattleSelectionStage.List or BattleSelectionStage.Targeting;
        for (int slot = 0; slot < 3; slot++)
        {
            var actor = state[slot];
            if (!actor.Filled) { _hudMembers[slot] = default; continue; }
            var character = actor.Character; var gear = character.Gear;
            // The slot's HUD state is its command phase: 8008023c sets it when the player's input begins (80080160), 800809a0
            // clears it when the command is given, before the action plays. An attack page's inputs play inside the phase
            // (80081b58 / 80083948 run the attack and yield frames until it ends), so the command area stays through them.
            bool attacking = state.Controls.AttackPage && state.Phase == BattlePhase.Player && state.Cycle.Kind == TurnKind.Command && state.Cycle.Requested != state.Cycle.Completed;
            bool turn = state.Cycle.Stage == TurnStage.Active && state.Cycle.Slot == slot && (Encounter.PlayerCanAct || attacking);
            _hudMembers[slot] = new(true, character.Id, actor.Mounted, actor.Mounted ? 2 : 1, actor.Hp, actor.MaxHp, character.ApStock, gear.Fuel, gear.MaxFuel,
                actor.Readiness, actor.ReadinessSaved, actor.Status7c, actor.Mounted ? gear.Status84 : character.Status84, actor.Mounted ? gear.Status86 : character.Status86, turn ? 1 : 0, turn && !listed);
        }
        // The turn loop's step before the frame's draw: the command area of the slot whose command phase is open.
        BattleCommandArea? area = null;
        int slotTurn = state.Cycle.Slot;
        if ((uint)slotTurn < 3 && _hudMembers[slotTurn].State != 0)
        {
            var actor = state[slotTurn]; var controls = state.Controls; int turnAp = actor.Character.ApPerTurn;
            // An attack input on an attack page moves it to page 64h / 65h (80081ef4 / 80083e70): the ring fades out.
            bool fading = controls.AttackPage && state.RemainingAp != turnAp;
            // The AP counter: the on-foot attack page's handler (80081b58) sets work2 + afh each time it runs, i.e. from the
            // frame after the page opened, while the page stays (a cancel clears it, 80081c48).
            bool counter = !actor.Mounted && controls.Menu == 5 && _hudPage == 5;
            area = new BattleCommandArea(controls.Menu, Encounter.CommandMapping.ToArray(), actor.CommandTable, fading, state.RemainingAp, turnAp, counter, Ring: !listed);
            _hudPage = controls.Menu;
        }
        else _hudPage = -1;
        _hudFrame.Command(area);
        PrepareCockpit(_hudFrame.Cockpit);
        int mode = state.Script?.CameraMode ?? 1;
        PresentLists(_hudFrame, mode);
        if (!_hudOpened)
        {
            // The battle opens in HUD mode 2 (80071180) and draws a frame (800716d8 at 80071238) before 80071304 sets mode 1:
            // 800764ec runs 80073538, which marks every idle
            // slot's AP parts drawable before the first command phase.
            _hudOpened = true;
            _hudFrame.Draw(_hudMembers.Select(m => m with { State = 0, Commanding = false }).ToArray(), 2, false);
        }
        var table = _hudFrame.Draw(_hudMembers, mode, Playback.Vm.Flag800c492a);
        // 8008a9c0(0) and (1) after the frame's draw, once per vertical blank (800be914, the catch-up 800be93c): the gauge
        // colours run (8008a144) in modes 1 and 2.
        if (mode != 0) { bool written = false; for (int tick = 0; tick < _hudTicks; tick++) written |= _hudFrame.Tick(); if (written) { _hudPresenter.Invalidate(); _hitsStale = true; } }
        var shown = _hudCanvas.Show(_hudPresenter.Polygons(table.Drawn()), MenuFramePresenter.Frame);
        if (shown != Error.Ok) throw new InvalidOperationException($"The battle HUD frame was refused by the canvas: {shown}.");
    }

    private void RetireInterface()
    {
        _interface?.Dispose(); _resultInterface?.Dispose(); _interface = _resultInterface = null; _hud = null;
        _hudPresenter.Dispose(); _hitPresenter.Dispose(); _hudFrame = null; _hudLayer?.QueueFree(); _hudLayer = null; _hudCanvas = null; _worldFrontCanvas = null;
    }
}
