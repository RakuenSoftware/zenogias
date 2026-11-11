using Godot;
using System;
using System.Collections.Generic;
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
        if (_result != null) { _hud.Hide(state); return; }
        if (state.Cycle.Stage == TurnStage.Finished || state.Queue.Playback.AwaitingPlayback) _hud.HideCommands();
        else _hud.PresentCommands(Encounter);
        if (state.Queue.NameNext && state.Queue.Actor is { Slot: >= 3 } named) { _interface!.DrawAttackName(named.Slot - 2, 0, false); state.Queue.NameNext = false; }
        // A sprite without a drawn frame stands at height 0 until its first frame shows.
        _hud.PresentStatus(Encounter, ref _impactShown, static _ => 0);
    }

    private void RetireInterface()
    {
        _interface?.Dispose(); _resultInterface?.Dispose(); _interface = _resultInterface = null; _hud = null;
    }
}
