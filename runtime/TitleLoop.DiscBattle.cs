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
    /// <summary>The world map retained beneath its random battle: the map keeps its owner (timers, fade, party place) as
    /// retail keeps them in the block 80075460 saves to 8005a4e4 when the battle starts (80072a58) and 8007565c restores
    /// on the return (80072424).</summary>
    private (FieldView View, int Field, int Entry, int Hz, double Accumulator)? _discSuspendedMap;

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
        if (DiscBattleRequest != null || _discSuspendedField != null || _discSuspendedMap != null) throw new InvalidOperationException("A disc battle is already active.");
        // The world map's random battle (80071774) resumes the map scene it was chosen in.
        bool map = request.Resume && IsInstanceValid(FieldView) && FieldId == WorldMapField && FieldView!.WorldMapTasks != null;
        bool retain = request.Resume && (map || IsInstanceValid(DiscField));
        if (request.Resume && !retain) throw new InvalidOperationException($"Battle {request.Field}.{request.Formation} resumes its field, but no disc field is running.");
        if (map) _discSuspendedMap = (FieldView!, FieldId, FieldEntry, SceneTickHz, SceneTickAccumulator);
        else if (retain) _discSuspendedField = (DiscField!, FieldId, FieldEntry, SceneTickHz, SceneTickAccumulator);
        RetireTitle(); DiscField = null; DiscBattle = null; DiscBattleRequest = request; DiscBattleMovie = null; FieldId = request.Field & 0x3fff; FieldView = null; SceneTickAccumulator = 0; Paused = true;
        _ = _scenes.ChangeScene("res://scenes/field/disc_battle.tscn", 0, mode: retain ? SceneManager.SceneChangeMode.Suspend : SceneManager.SceneChangeMode.Replace);
    }

    /// <summary>Battle event op 27's request (8004fe44..8004fe47, 80062514; 800d3338 = 1), read by the battle mode's exit.</summary>
    public (int Mode, int Selector, int SkipLock, int LastFrame)? DiscBattleMovie;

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
        GD.Print($"XENO_DISC_BATTLE_RETURN battle={request.Field}.{request.Formation} exit={exit} ({(int)exit:x})");
        DiscBattle = null; DiscBattleRequest = null; Paused = true;
        if (exit == BattleExit.GameOver) { _discSuspendedField = null; _discSuspendedMap = null; _startupAction = "title.return"; _titleAfterDefeat = true; ReturnToTitle(); return; }
        // 8001b77c..8001b808: with 800d3338 set (battle event op 27) the battle mode leaves for game mode 6, the movie, which
        // then enters the field mode from the record's resume words.
        if (DiscBattleMovie is { } movie)
        {
            DiscBattleMovie = null; _discSuspendedField = null; _discSuspendedMap = null;
            Boot = new XenoBootProgram(DiscFieldView.Discs(DiscRoot).Disc(1), movie.Mode, movie.Selector, movie.SkipLock, movie.LastFrame);
            GD.Print($"XENO_BOOT battle_movie file={Boot.MovieFile} plays={Boot.Plays} last={Boot.FinalFrame} next_mode={Boot.Next}");
            if (!Boot.Plays) { FieldFailed($"Battle movie {movie.Selector} is not on the disc."); return; }
            _ = _scenes.ChangeScene("res://scenes/movie/boot.tscn", 0); return;
        }
        if (request.Resume) { _ = _discSuspendedMap != null ? ResumeDiscMap() : ResumeDiscField(); return; }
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

    /// <summary>The map scene comes back from beneath its battle: the owner's request is finished (encounters enabled again,
    /// the fade restarts, the held map piece resumes: 800723dc, 800723a4..800726bc) and the map ticks again.</summary>
    private async Task ResumeDiscMap()
    {
        try
        {
            var saved = _discSuspendedMap ?? throw new InvalidOperationException("The battle has no retained map.");
            while (_scenes.IsTransitioning) await ToSignal(_scenes, SceneManager.SignalName.TransitionFinished);
            _discSuspendedMap = null;
            await _scenes.ChangeScene("", 0, mode: SceneManager.SceneChangeMode.Resume);
            if (Failure != "") return;
            var state = saved.View.ScriptState ?? throw new InvalidOperationException("The retained map has no scene state.");
            if (!state.BattleHandoff.Finish(saved.View.ScriptEvents!, state.BattleHandoff.Receipt)) throw new InvalidOperationException("The retained map rejected its battle return.");
            FieldView = saved.View; FieldId = saved.Field; FieldEntry = saved.Entry; SceneTickHz = saved.Hz; SceneTickAccumulator = saved.Accumulator;
            Audio.PresentationHz = SceneTickHz; Paused = false;
        }
        catch (Exception error) { FieldFailed("Disc battle return to the world map failed: " + error); }
    }
}
