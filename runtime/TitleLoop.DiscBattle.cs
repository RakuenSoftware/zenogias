// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Threading.Tasks;
using Wol.Engine;
using Xeno.Combat;

namespace Xeno;

/// <summary>Battles: start, the field retained beneath a resuming battle, and the
/// return to the field.</summary>
public partial class TitleLoop
{
    /// <summary>The disc path's running battle (<see cref="DiscBattleView"/>) and the request it was started with.</summary>
    public DiscBattleView? DiscBattle;
    public BattleHandoff? DiscBattleRequest { get; private set; }
    public int DiscBattleFormation => DiscBattleRequest?.Formation ?? -1;
    /// <summary>OP24 re-enters the battle module without returning the held field/map music (800594f8 stays clear).</summary>
    public bool DiscBattleMusicContinues { get; private set; }
    private (DiscFieldView View, int Field, int Entry, int Hz, double Accumulator)? _discSuspendedField;
    /// <summary>The world map retained beneath its random battle: the map keeps its owner (timers, fade, party place) as
    /// retail keeps them in the block 80075460 saves to 8005a4e4 when the battle starts (80072a58) and 8007565c restores
    /// on the return (80072424).</summary>
    private (WorldMapView View, int Field, int Entry, int Hz, double Accumulator)? _discSuspendedMap;

    /// <summary>
    /// The one entry point for a battle on the disc path: the field's battle requests (71 / fe 84, through the field's
    /// <see cref="BattleHandoffState"/>, picked up by <see cref="DiscFieldView.Tick"/>) and field random encounters
    /// (80079288) hand their <see cref="BattleHandoff"/> here. A resuming battle keeps its field suspended beneath it
    /// (the script continues after the launch instruction); otherwise the field is replaced and the battle returns to
    /// <see cref="BattleHandoff.Return"/>. The party is the live campaign's.
    /// </summary>
    public void StartDiscBattle(in BattleHandoff request)
    {
        if (DiscBattleRequest != null || _discSuspendedField != null || _discSuspendedMap != null) throw new InvalidOperationException("A disc battle is already active.");
        // The world map's random battle (80071774) resumes the map scene it was chosen in.
        bool map = request.Resume && IsInstanceValid(WorldMapView) && FieldId == WorldMapField && WorldMapView!.Tasks != null;
        bool retain = request.Resume && (map || IsInstanceValid(DiscField));
        if (request.Resume && !retain) throw new InvalidOperationException($"Battle {request.Field}.{request.Formation} resumes its field, but no disc field is running.");
        if (map) _discSuspendedMap = (WorldMapView!, FieldId, FieldEntry, SceneTickHz, SceneTickAccumulator);
        else if (retain) _discSuspendedField = (DiscField!, FieldId, FieldEntry, SceneTickHz, SceneTickAccumulator);
        FieldPartySpriteBanks.InvalidateMode();
        _fieldWord = FieldWord;
        DiscField = null; DiscBattle = null; DiscBattleRequest = request; DiscBattleMovie = null; DiscBattleMusicContinues = false; FieldId = request.Field & 0x3fff; WorldMapView = null; SceneTickAccumulator = 0; Paused = true;
        _ = EnterDiscBattle(request, retain ? SceneManager.SceneChangeMode.Suspend : SceneManager.SceneChangeMode.Replace);
    }

    /// <summary>The battle program's entry routine (800b8098, <see cref="BattleEntryTransition"/>) in the request's entry mode
    /// (8005954c) over the scene change: it draws the screen the field or map last showed, so that frame is read back
    /// first, and its pieces draw from the campaign's one generator (8003fa38) before the battle's own start. Retail
    /// steps the routine while the disc loads the battle and waits for both (800b7bd0): the battle starts once the scene
    /// is ready and the routine has run its frames. A headless run has no frame and changes scene at once.</summary>
    private BattleEntryOverlay? _discBattleEntry;
    /// <summary>Diagnostics: the campaign as each battle is entered, before the entry's own state is set up.</summary>
    public Action<XenoWorld, BattleHandoff>? DiscBattleEntering;
    private async Task EnterDiscBattle(BattleHandoff request, SceneManager.SceneChangeMode mode)
    {
        try
        {
            // The entry's logic side runs headless or drawn alike: the standard routine's pieces (800b7424) and their
            // rand() before the battle's own start (the loader reads them past a short bank).
            if (Campaign is { } entering) { DiscBattleEntering?.Invoke(entering, request); Xeno.Combat.BattleEntryCapture.Begin(entering, Disc, request.Entry); }
            var pieces = Campaign?.EntryCapture;
            if (DisplayServer.GetName() != "headless" && Campaign is { } campaign)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (DiscBattleRequest != request || Failure != "") return;
                using var image = ViewportCapture.Take(GetViewport());
                _discBattleEntry = new BattleEntryOverlay(new BattleEntryTransition(request.Entry, pieces), ImageTexture.CreateFromImage(image));
                _discBattleEntry.Completed += DiscBattleEntryCompleted; AddChild(_discBattleEntry);
            }
            await _scenes.ChangeScene("res://scenes/field/disc_battle.tscn", 0, mode: mode);
        }
        catch (Exception error) { FieldFailed("Disc battle entry failed: " + error); }
    }
    private void DropDiscBattleEntry()
    {
        if (_discBattleEntry is { } entry && IsInstanceValid(entry)) { entry.Completed -= DiscBattleEntryCompleted; entry.QueueFree(); }
        _discBattleEntry = null;
    }
    private void DiscBattleEntryCompleted()
    {
        _discBattleEntry = null;
        if (Failure == "" && IsInstanceValid(DiscBattle)) Paused = false;
    }

    /// <summary>Battle event op 27's request (8004fe44..8004fe47, 80062514; 800d3338 = 1), read by the battle mode's exit.</summary>
    public (int Mode, int Selector, int SkipLock, int LastFrame)? DiscBattleMovie;

    public void DiscBattleReady(DiscBattleView view)
    {
        DiscBattle = view; SceneTickHz = DiscBattleView.BattleHz; SceneTickAccumulator = 0; Audio.PresentationHz = SceneTickHz;
        // The battle waits for its entry routine (800b7bd0); the routine starts now that the battle is loaded.
        if (_discBattleEntry is { } entry && IsInstanceValid(entry)) { entry.Loaded = true; return; }
        Paused = false;
    }

    /// <summary>
    /// The battle has ended (its result program finished): the result byte 800594d0, which the field reads as variable 0x46
    /// (800a3148);
    /// a lost battle (end byte 0x81) goes to the title; a resuming battle hands control back to its retained field;
    /// otherwise the field the request named is loaded.
    /// </summary>
    public void DiscBattleReturned(BattleExit exit)
    {
        var request = DiscBattleRequest ?? throw new InvalidOperationException("A disc battle returned without its request.");
        var finished = DiscBattle ?? throw new InvalidOperationException("A disc battle returned without its scene owner.");
        var next = ChainedBattle.Next(request, finished.Encounter.State.Script?.Chain, exit);
        // 800594d0 = the result. Nothing writes variable 0x46 here: the field main loop's start after the battle
        // (80078d44 -> 80079118, DiscFieldView.Restarted or a new field's start) runs the record step, which publishes the
        // byte as variable 0x46 (800a314c), and every record step after it does again.
        var campaign = Campaign ?? throw new InvalidOperationException("A battle return has no campaign.");
        campaign.ResultByte = (int)exit & 0xff;
        GD.Print($"XENO_DISC_BATTLE_RETURN battle={request.Field}.{request.Formation} exit={exit} ({(int)exit:x})");
        DiscBattle = null; DiscBattleRequest = null; DiscBattleMusicContinues = false; Paused = true; DropDiscBattleEntry();
        if (exit == BattleExit.GameOver) { _discSuspendedField = null; _discSuspendedMap = null; _startupAction = "title.return"; ReturnToTitle(); return; }
        // 8001b77c..8001b808: with 800d3338 set (battle event op 27) the battle mode leaves for game mode 6, the movie, which
        // then enters the field mode from the record's resume words.
        if (DiscBattleMovie is { } movie)
        {
            DiscBattleMovie = null; _discSuspendedField = null; _discSuspendedMap = null;
            Boot = new XenoBootProgram(Disc, movie.Mode, movie.Selector, movie.SkipLock, movie.LastFrame);
            GD.Print($"XENO_BOOT battle_movie file={Boot.MovieFile} plays={Boot.Plays} last={Boot.FinalFrame} next_mode={Boot.Next}");
            if (!Boot.Plays) { FieldFailed($"Battle movie {movie.Selector} is not on the disc."); return; }
            _ = _scenes.ChangeScene("res://scenes/movie/boot.tscn", 0); return;
        }
        // 8001b790..8001b7cc: OP24 selects battle mode again before the original field/map can resume.
        // Replace only the current battle: the first launch's suspended owner and return destination remain intact.
        if (next is { } chained)
        {
            finished.PreserveMusicOnExit = true;
            DiscBattleRequest = chained; DiscBattleMusicContinues = true; SceneTickAccumulator = 0;
            GD.Print($"XENO_DISC_BATTLE_CHAIN battle={chained.Field}.{chained.Formation} entry={(int)chained.Entry} resume={chained.Resume}");
            _ = EnterDiscBattle(chained, SceneManager.SceneChangeMode.ReplaceActive);
            return;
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
            saved.View.Restarted(BattleReturnMode); // retail initialises the field again after a battle (8004f30c set: 80077fc8.., 800707e8)
            _discSuspendedField = null;
            await _scenes.ChangeScene("", 0, mode: SceneManager.SceneChangeMode.Resume);
            if (Failure != "") return;
            _fieldWord = saved.View.State.Control.Field;
            DiscField = saved.View; FieldId = saved.Field; FieldEntry = saved.Entry; SceneTickHz = saved.Hz; SceneTickAccumulator = saved.Accumulator;
            Audio.PresentationHz = SceneTickHz; Paused = false;
        }
        catch (Exception error) { FieldFailed("Disc battle return failed: " + error); }
    }

    private (DiscFieldView View, int Field, int Entry, int Hz, double Accumulator)? _discBattlingField;

    /// <summary>
    /// 8007954c reason 2 (80079634), after fe bf cleared 800adbe8 and the field main loop left (800785e8..80078660, which
    /// counts 8004f310 and snapshots the field, 800a3f4c): the record's +0x2320 = variable 2 (+0x1932) and +0x2322 = the
    /// field's music (8004f324), then game mode 4, the Battling program (8001996c(4)), with 8004f30c counted so the field
    /// resumes when the program returns. The field stays beneath the program; its request is fe bf's
    /// (<see cref="BattlingHandoffState"/>) and <see cref="ActiveBattling"/> is what BattlingMode starts from.
    /// </summary>
    public void LeaveForBattling(DiscFieldView view)
    {
        if (view != DiscField) return;
        try
        {
            var world = Campaign ?? throw new InvalidOperationException("fe bf left for the Battling program without a campaign.");
            var request = view.State.Battling.Active ?? throw new InvalidOperationException("800adbe8 is clear but fe bf left no Battling request.");
            if (ActiveBattling != null || _discBattlingField != null || DiscBattleRequest != null) throw new InvalidOperationException("The Battling program cannot start while a bout or a battle is active.");
            world.Resume.StoreLeaving(view.Interpreter.RecordEntryCopy, view.Host.Sound.RequestedMusic);   // 80079644..80079658: the record's +0x1932
            _discBattlingField = (view, FieldId, FieldEntry, SceneTickHz, SceneTickAccumulator);
            _fieldWord = view.State.Control.Field;
            DiscField = null; WorldMapView = null; ActiveBattling = request; SceneTickAccumulator = 0; Paused = true;
            _ = EnterBattling();
        }
        catch (Exception error) { FieldFailed("Leaving for the Battling program failed: " + error.Message); }
    }

    /// <summary>The program left (state 3, 80085d44) with its result: the kept field starts its main loop again
    /// (<see cref="DiscFieldView.Restarted"/>) and fe c0 reads the result byte 80050622.</summary>
    private async Task ResumeDiscFieldFromBattling(byte result)
    {
        try
        {
            var saved = _discBattlingField ?? throw new InvalidOperationException("The Battling program has no kept field.");
            while (_scenes.IsTransitioning) await ToSignal(_scenes, SceneManager.SignalName.TransitionFinished);
            if (!saved.View.State.Battling.Return(result)) throw new InvalidOperationException("The kept field rejected the Battling result.");
            saved.View.Restarted(BattleReturnMode);
            _discBattlingField = null; ActiveBattling = null;
            await _scenes.ChangeScene("", 0, mode: SceneManager.SceneChangeMode.Resume);
            if (Failure != "") return;
            _fieldWord = saved.View.State.Control.Field;
            DiscField = saved.View; FieldId = saved.Field; FieldEntry = saved.Entry; SceneTickHz = saved.Hz; SceneTickAccumulator = saved.Accumulator;
            Audio.PresentationHz = SceneTickHz; Paused = false;
        }
        catch (Exception error) { FieldFailed("Return from the Battling program failed: " + error); }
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
            var state = saved.View.State ?? throw new InvalidOperationException("The retained map has no scene state.");
            if (!state.BattleHandoff.Finish(state.BattleHandoff.Receipt)) throw new InvalidOperationException("The retained map rejected its battle return.");
            WorldMapView = saved.View; FieldId = saved.Field; FieldEntry = saved.Entry; SceneTickHz = saved.Hz; SceneTickAccumulator = saved.Accumulator;
            Audio.PresentationHz = SceneTickHz; Paused = false;
        }
        catch (Exception error) { FieldFailed("Disc battle return to the world map failed: " + error); }
    }
}
