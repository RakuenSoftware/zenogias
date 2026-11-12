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
/// shared <see cref="BattleHud"/> (command ring and lists, party window, Gear cockpit, hit numbers, target cursors).
/// </summary>
public partial class DiscBattleView
{
    /// <summary>Actor ids of the target cursors: 9000 + slot (one per combatant).</summary>
    public const int MarkerActorBase = 9000;
    private BattleInterface? _interface, _resultInterface;
    private BattleHud? _hud;
    private bool _impactShown;
    private long _impactRequest = -1;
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

    /// <summary>The combat interface of this battle's enemy set and the live party's Gears (Ether and Special Option texts
    /// are read per pilot), then the HUD.</summary>
    private void StartInterface(XenoDisc disc, int enemySet)
    {
        _font = XenoFont.Load(disc); _disc = disc;
        var state = Encounter.State; var pilots = new Dictionary<int, int>();
        for (int slot = 0; slot < 3; slot++) if (state[slot].Filled && state[slot].Character.Gear.Id >= 0) pilots[state[slot].Character.Gear.Id] = state[slot].Character.Id;
        _interface = new BattleInterface(Field, BattleInterfaceSource.Combat(disc, enemySet, pilots, _font));
        var markers = new string?[BattleState.SlotCount];
        for (int slot = 0; slot < BattleState.SlotCount; slot++) if (state[slot].Filled) markers[slot] = (MarkerActorBase + slot).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _hud = new BattleHud(Field, _interface, markers);
        // The combat interface's uploads (glyph sprites, each slot's portrait) into the battle's one VRAM.
        var party = new int[3];
        for (int slot = 0; slot < 3; slot++) party[slot] = state[slot].Filled ? state[slot].Character.Id : -1;
        _hudFrame = new BattleHudFrame(BattleHudSource.Load(disc, Vram, party));
        _hudPresenter.Vram = Vram;
        _hudLayer = new CanvasLayer { Layer = 1 }; AddChild(_hudLayer);
        _hudCanvas = MenuFramePresenter.Canvas(); _hudLayer.AddChild(_hudCanvas);
        Playback.Interface = PresentAction;
    }

    /// <summary>The queued actions that draw on the interface or the camera instead of an effect program: the attack name
    /// (of the owner, or of the actor) shown at its row or removed, and the queued camera selection (800bc404 over the
    /// action's target mask) unless the battle event holds the camera (camera mode 2).</summary>
    private void PresentAction(BattleAction action)
    {
        var state = Encounter.State; int actor = state.Queue.Actor?.Slot ?? throw new InvalidOperationException("An interface action has no acting slot.");
        switch (action.Kind)
        {
            case BattleActionKind.ShowName:
                if (_interface!.DrawAttackName((action.Owner > 0 ? action.Owner - 1 : actor) - 2, action.Name) != Error.Ok) throw new InvalidOperationException("Missing original attack label.");
                break;
            case BattleActionKind.HideName: _interface!.DrawAttackName((action.Owner > 0 ? action.Owner - 1 : actor) - 2, 0, false); break;
            case BattleActionKind.Camera:
                if (state.Script is { CameraMode: 2 }) break;
                FrameCamera(action.TargetMask); break;
        }
    }

    /// <summary>One frame of the interface: the command phase (ring, lists) unless an action plays or the battle ended, the
    /// enemy's attack name (queued by the AI's name request), then the status pieces.</summary>
    private void PresentInterface()
    {
        if (_hud == null) return;
        var state = Encounter.State;
        if (state.Queue.Playback.Requested != _impactRequest) { _impactRequest = state.Queue.Playback.Requested; _impactShown = false; }
        if (_result != null) { _hud.Hide(state); _hudCanvas?.Show([], MenuFramePresenter.Frame); return; }
        if (state.Cycle.Stage == TurnStage.Finished || state.Queue.Playback.AwaitingPlayback) _hud.HideCommands();
        else _hud.PresentCommands(Encounter);
        if (state.Queue.NameNext && state.Queue.Actor is { Slot: >= 3 } named) { _interface!.DrawAttackName(named.Slot - 2, 0, false); state.Queue.NameNext = false; }
        // A sprite without a drawn frame stands at height 0 until its first frame shows.
        _hud.PresentStatus(Encounter, ref _impactShown, static _ => 0);
        ScaleTargetMarkers();
        PresentHudFrame();
    }

    /// <summary>The party window of this frame as retail packets: each party slot from the live combatant, the HUD mode
    /// 800c3e4c (the battle event's, 1 without one) and 800c492a (the effect interpreter's sub 6ah).</summary>
    private void PresentHudFrame()
    {
        if (_hudFrame == null || _hudCanvas == null) return;
        var state = Encounter.State;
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
                actor.Readiness, actor.ReadinessSaved, actor.Status7c, actor.Mounted ? gear.Status84 : character.Status84, actor.Mounted ? gear.Status86 : character.Status86, turn ? 1 : 0, turn);
        }
        // The turn loop's step before the frame's draw: the command area of the slot whose command phase is open.
        BattleCommandArea? area = null;
        int slotTurn = state.Cycle.Slot;
        if ((uint)slotTurn < 3 && _hudMembers[slotTurn].Commanding)
        {
            var actor = state[slotTurn]; var controls = state.Controls; int turnAp = actor.Character.ApPerTurn;
            // An attack input on an attack page moves it to page 64h / 65h (80081ef4 / 80083e70): the ring fades out.
            bool fading = controls.AttackPage && state.RemainingAp != turnAp;
            // The AP counter: the on-foot attack page's handler (80081b58) sets work2 + afh each time it runs, i.e. from the
            // frame after the page opened, while the page stays (a cancel clears it, 80081c48).
            bool counter = !actor.Mounted && controls.Menu == 5 && _hudPage == 5;
            area = new BattleCommandArea(controls.Menu, Encounter.CommandMapping.ToArray(), actor.CommandTable, fading, state.RemainingAp, turnAp, counter);
            _hudPage = controls.Menu;
        }
        else _hudPage = -1;
        _hudFrame.Command(area);
        PrepareCockpit(_hudFrame.Cockpit);
        int mode = state.Script?.CameraMode ?? 1;
        if (!_hudOpened)
        {
            // The battle opens in HUD mode 2 (80071180) and draws a frame (800716d8 at 80071238) before 80071304 sets mode 1:
            // 800764ec runs 80073538, which marks every idle
            // slot's AP parts drawable before the first command phase.
            _hudOpened = true;
            _hudFrame.Draw(_hudMembers.Select(m => m with { State = 0, Commanding = false }).ToArray(), 2, false);
        }
        var table = _hudFrame.Draw(_hudMembers, mode, Playback.Vm.Flag800c492a);
        // 8008a9c0(0) and (1) after the frame's draw: the gauge colours run (8008a144) in modes 1 and 2.
        if (mode != 0) { bool written = _hudFrame.Tick(); written |= _hudFrame.Tick(); if (written) _hudPresenter.Invalidate(); }
        var shown = _hudCanvas.Show(_hudPresenter.Polygons(table.Drawn()), MenuFramePresenter.Frame);
        if (shown != Error.Ok) throw new InvalidOperationException($"The battle HUD frame was refused by the canvas: {shown}.");
    }

    private void RetireInterface()
    {
        _interface?.Dispose(); _resultInterface?.Dispose(); _interface = _resultInterface = null; _hud = null;
        _hudPresenter.Dispose(); _hudFrame = null; _hudLayer?.QueueFree(); _hudLayer = null; _hudCanvas = null;
    }
}
