using Godot;
using System;
using System.Threading.Tasks;
using Wol.Engine;
using Xeno.Combat;

namespace Xeno;

/// <summary>Battles on the disc path (<see cref="DiscFields"/>): start, the field retained beneath a resuming battle, and the
/// return to the field.</summary>
public partial class TitleLoop
{
    /// <summary>The disc path's running battle (<see cref="DiscBattleView"/>) and the request it was started with.</summary>
    public DiscBattleView? DiscBattle;
    public BattleHandoff? DiscBattleRequest { get; private set; }
    public int DiscBattleFormation => DiscBattleRequest?.Formation ?? -1;
    private (DiscFieldView View, int Field, int Entry, int Hz, double Accumulator)? _discSuspendedField;

    /// <summary>
    /// The one entry point for a battle on the disc path: the field's battle requests (71 / fe 84, through the field's
    /// <see cref="BattleHandoffState"/>, picked up by <see cref="DiscFieldView.Tick"/>) and field random encounters
    /// (80079288) hand their <see cref="BattleHandoff"/> here. A resuming battle keeps its field suspended beneath it
    /// (the script continues after the launch instruction); otherwise the field is replaced and the battle returns to
    /// <see cref="BattleHandoff.Return"/>. The party is the live campaign's.
    /// </summary>
    public void StartDiscBattle(in BattleHandoff request)
    {
        if (!DiscFields) throw new InvalidOperationException("Disc battles run only on the disc path (--disc-fields).");
        if (DiscBattleRequest != null || _discSuspendedField != null) throw new InvalidOperationException("A disc battle is already active.");
        bool retain = request.Resume && IsInstanceValid(DiscField);
        if (request.Resume && !retain) throw new InvalidOperationException($"Battle {request.Field}.{request.Formation} resumes its field, but no disc field is running.");
        if (retain) _discSuspendedField = (DiscField!, FieldId, FieldEntry, SceneTickHz, SceneTickAccumulator);
        RetireTitle(); DiscField = null; DiscBattle = null; DiscBattleRequest = request; FieldId = request.Field & 0x3fff; FieldView = null; SceneTickAccumulator = 0; Paused = true;
        _ = _scenes.ChangeScene("res://scenes/field/disc_battle.tscn", 0, mode: retain ? SceneManager.SceneChangeMode.Suspend : SceneManager.SceneChangeMode.Replace);
    }

    public void DiscBattleReady(DiscBattleView view)
    {
        DiscBattle = view; SceneTickHz = DiscBattleView.BattleHz; SceneTickAccumulator = 0; Audio.PresentationHz = SceneTickHz; Paused = false;
    }

    /// <summary>
    /// The battle has ended (its result program finished): the field reads the result byte as variable 0x46 (800a3148);
    /// a lost battle (end byte 0x81) goes to the title; a resuming battle hands control back to its retained field;
    /// otherwise the field the request named is loaded.
    /// </summary>
    public void DiscBattleReturned(BattleExit exit)
    {
        var request = DiscBattleRequest ?? throw new InvalidOperationException("A disc battle returned without its request.");
        (Campaign ?? throw new InvalidOperationException("A battle return has no campaign.")).Variables.Write(BattleEncounter.FieldResultVariable, (int)exit);
        DiscBattle = null; DiscBattleRequest = null; Paused = true;
        if (exit == BattleExit.GameOver) { _discSuspendedField = null; _startupAction = "title.return"; _titleAfterDefeat = true; ReturnToTitle(); return; }
        if (request.Resume) { _ = ResumeDiscField(); return; }
        var destination = request.Return ?? throw new InvalidOperationException($"Battle {request.Field}.{request.Formation} has no field to return to.");
        ChangeField(destination.Field, destination.Entry, destination.WorldMap);
    }

    private async Task ResumeDiscField()
    {
        try
        {
            var saved = _discSuspendedField ?? throw new InvalidOperationException("The battle has no retained field.");
            while (_scenes.IsTransitioning) await ToSignal(_scenes, SceneManager.SignalName.TransitionFinished);
            if (!saved.View.State.BattleHandoff.Return(global::Xeno.BattleReturnMode.Reveal)) throw new InvalidOperationException("The retained field rejected its battle return.");
            // The field main loop starts again (80077fc8..80077fe4): 800adbdc and its lifecycle words are -1 once more.
            var control = saved.View.Host.Control; control.Running = -1; control.Prepared = -1;
            control.BattleRequested = false; // retail initialises the field again after a battle (800707e8 clears 800adb88)
            _discSuspendedField = null;
            await _scenes.ChangeScene("", 0, mode: SceneManager.SceneChangeMode.Resume);
            if (Failure != "") return;
            DiscField = saved.View; FieldId = saved.Field; FieldEntry = saved.Entry; SceneTickHz = saved.Hz; SceneTickAccumulator = saved.Accumulator;
            Audio.PresentationHz = SceneTickHz; Paused = false;
        }
        catch (Exception error) { FieldFailed("Disc battle return failed: " + error); }
    }
}
