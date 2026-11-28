// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;
using Godot;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The title on the disc path: field 490's own script. It waits for confirm (31), raises the load screen (fe 57, menu
/// request 2 = module 7, file 2599) and waits for it (fe 87); the screen's result (800594d0: 0 New Game, 2 a save was
/// loaded) is applied by the menu service's tail (<see cref="FieldMenuDispatch.End"/>), then variable 0x46 picks the
/// movie and fe 83 leaves the field mode for game mode 1 (the field overlay), which enters the save record's resume field
/// and entry (80078044..80078084). The load screen here is typed: New Game, or Continue over the native save slots.
/// </summary>
public partial class TitleLoop
{
    /// <summary>The title field (retail boots the field mode into it: field 490 holds the title script).</summary>
    public const int TitleField = 490;
    private CanvasLayer? _discLoadLayer;
    private DiscFieldView? _discLoadOwner;

    /// <summary>Game mode 6 while its boot movie runs (<see cref="MovieView"/> plays it); null otherwise.</summary>
    public XenoBootProgram? Boot { get; private set; }

    /// <summary>
    /// The disc path's start. At power-on the executable runs game mode 6 (<see cref="XenoBootProgram"/>): the boot movie,
    /// then game mode 1, the field mode, in the save record's field (the kernel's initial record: 490, the title). A lost
    /// battle (the battle mode's end byte 0x81, 8001b7d0..8001b808) selects field 490 directly, without game mode 6.
    /// </summary>
    private void StartDiscTitle()
    {
        bool powerOn = _startupAction == "boot"; _startupAction = "boot";
        FieldPartySpriteBanks.Retire();
        Campaign = null;
        if (powerOn)
        {
            var boot = new XenoBootProgram(Disc);
            GD.Print($"XENO_BOOT mode={XenoBootProgram.Mode} movie_file={boot.MovieFile} plays={boot.Plays} next_mode={XenoBootProgram.NextMode}");
            // Power-on: the launch splash is followed straight by the movie, with no "Loading…" label between.
            if (boot.Plays) { Boot = boot; _ = _scenes.ChangeScene("res://scenes/movie/boot.tscn", 0, showLoading: false); return; }
        }
        EnterDiscFieldMode();
    }

    /// <summary>The boot movie's loop left (800763bc returned): 80073b8c stops the decoder and 80073b9c..80073bac enter game
    /// mode 8004fe46.</summary>
    public void BootFinished(XenoBootProgram boot)
    {
        if (Boot != boot) return;
        GD.Print($"XENO_BOOT movie_end skipped={boot.Skipped} next_mode={XenoBootProgram.NextMode}");
        Boot = null;
        if (boot.Next != 1) { FieldFailed($"Game mode {boot.Next} after the boot movie has no disc-path program."); return; }
        // Game mode 1 starts from the save record's resume words (80078044..80078084): the kernel's initial record at power-on,
        // the campaign's record after a battle's movie (battle event op 26 wrote them).
        if (Campaign == null) { EnterDiscFieldMode(); return; }
        if (Campaign.Resume.Field < 0 || Campaign.Resume.Entry < 0) { FieldFailed("The save record has no resume field after the movie."); return; }
        ChangeField(Campaign.Resume.Field, Campaign.Resume.Entry);
    }

    /// <summary>Game mode 1 (8001808c entry 1, 80077e88) from power-on: the field and variable 2 from the save record's
    /// +0x231a / +0x2320 (80078044..80078084), here the kernel's initial record.</summary>
    private void EnterDiscFieldMode()
    {
        var disc = Disc;
        ChangeField(XenoNewGame.InitialField(disc), XenoNewGame.InitialEntry(disc));
    }

    /// <summary>
    /// 8007954c reason 3 after fe 83: game mode (800b0064 &amp; 0x7f) from the executable's mode table (8001808c). Mode 1 is
    /// the field overlay, whose start (80078044..80078084) takes the field from the save record's +0x231a and variable 2
    /// from +0x2320.
    /// </summary>
    public void LeaveFieldMode(DiscFieldView view, int mode)
    {
        if (view != DiscField) return;
        try
        {
            if ((mode & 0x80) != 0) throw new NotSupportedException($"fe 83 game mode {mode:x}: 8001bb50 (bit 0x80) is not implemented.");
            var world = Campaign ?? throw new InvalidOperationException("fe 83 left the field mode without a campaign.");
            switch (mode & 0x7f)
            {
                case 1:
                    FieldPartySpriteBanks.Retire();
                    if (world.Resume.Field < 0 || world.Resume.Entry < 0) throw new InvalidOperationException("The save record has no resume field.");
                    ChangeField(world.Resume.Field, world.Resume.Entry);
                    break;
                case 3:
                    // Game mode 3 is the world map (80070cfc), as after 56 (LeaveForWorldMap): it starts from the record's
                    // resume words (+0x231a the map, +0x231e the entry point, +0x231c the camera word, +0x2320 the mode); a
                    // record saved from the map's menu carries +0x1836, so the arrival resumes at the saved place.
                    if ((world.Resume.Field & 0x3fff) != WorldMapField) throw new NotSupportedException($"fe 83 game mode 3 with resume field {world.Resume.Field:x}: only the world map {WorldMapField:x} has a program.");
                    DiscSound().LeaveField();   // 80085988: the field mode's end unregisters the common field set
                    ChangeField(world.Resume.Field, world.Resume.Position, new WorldMapArrival(world.Resume.Camera, world.Resume.Entry));
                    break;
                default:
                    throw new NotSupportedException($"fe 83 game mode {mode & 0x7f} (8001808c entry {mode & 0x7f}) has no disc-path program yet (resume field {world.Resume.Field:x}).");
            }
        }
        catch (Exception error) { FieldFailed("Leaving the field mode failed: " + error.Message); }
    }

    /// <summary>
    /// 8007954c reason 1 (after 56): the field mode ends and game mode 3, the world map (80070cfc), starts from the save
    /// record's resume words: +0x231a the map (0x400), +0x231e the entry point, +0x231c the camera heading, +0x2320 the
    /// travel mode. The disc path hands this to the one world-map owner (WorldMapView, WorldMapTasks).
    /// </summary>
    public void LeaveForWorldMap(DiscFieldView view)
    {
        if (view != DiscField) return;
        try
        {
            var world = Campaign ?? throw new InvalidOperationException("56 left for the world map without a campaign.");
            var resume = world.Resume;
            if ((resume.Field & 0x3fff) != WorldMapField) throw new NotSupportedException($"56 named map {resume.Field:x}: only the world map {WorldMapField:x} has a program.");
            // 80085988: the field mode's end unregisters the common field set (id 0); a map cutscene registers its own
            // set (map file b+6), which the driver refuses while one with the same id is registered (80038428, error 15h).
            DiscSound().LeaveField();
            ChangeField(resume.Field, resume.Position, new WorldMapArrival(resume.Camera, resume.Entry));
        }
        catch (Exception error) { FieldFailed("Leaving for the world map failed: " + error.Message); }
    }

    /// <summary>Attract showings of the title's movie since launch (validator report).</summary>
    public int AttractShowings { get; private set; }
    /// <summary>The movie each attract showing played ("eldridge" or "star_of_tears"), in order.</summary>
    public System.Collections.Generic.List<string> AttractMovies { get; } = new();

    /// <summary>
    /// The disc and directory 0x19 file a field movie request plays from (the field movie loop's file + 2, 800a72f0, on
    /// the running disc). One port rule on top of retail (the owner's decision of 2026-11-12): the title's attract
    /// showings alternate Eldridge and Star of Tears (disc 2's movie, <see cref="MovieView.TitleMovies"/>), Eldridge first.
    /// The title script (field 490) raises Eldridge (fe 60, file 13 + 2) from two places: after the load screen chose New
    /// Game (pc 00c0 / 00cf) and when the title sat idle (pc 0104, after its count-down 007a..0094 jumps to 00ef). The load
    /// screen's result freezes the save record (800b02c8, <see cref="FieldControl.RecordFrozen"/>, 80079ee4 / 80079f3c), so
    /// a request for Eldridge in the title field with the record not frozen is an attract showing; New Game's Eldridge is
    /// played as retail plays it and does not turn the rotation. The rotation's one state is <see cref="_titleExtraAmvNext"/>
    /// : false plays Eldridge next.
    /// </summary>
    public (Disc.XenoDisc Disc, int File) FieldMovieSource(DiscFieldView view, int file)
    {
        var discs = DiscFieldView.Discs(DiscRoot);
        var opening = MovieView.TitleMovies["opening_movie"];
        bool attract = view.FieldId == TitleField && file == opening.File && !view.State.Control.RecordFrozen;
        if (!attract) return (Disc, file);
        bool stars = _titleExtraAmvNext; _titleExtraAmvNext = !stars;
        var (disc, played) = stars ? MovieView.TitleMovies["stars_movie"] : opening;
        string name = stars ? "star_of_tears" : "eldridge";
        AttractMovies.Add(name);
        GD.Print($"DISC_TITLE attract_movie showing={++AttractShowings} movie={name} disc={disc} file={played}");
        return (discs.Disc(disc), played);
    }

    /// <summary>Menu request 2 (module 7): the load screen over the title field.</summary>
    private void OpenDiscLoadScreen(DiscFieldView view)
    {
        _discLoadOwner = view;
        _discLoadLayer = new CanvasLayer { Layer = 90 }; AddChild(_discLoadLayer);
        var screen = GD.Load<PackedScene>("res://scenes/title/title.tscn").Instantiate<TitleScreen>();
        screen.LoadScreen = true; _discLoadLayer.AddChild(screen);
        screen.SetMenuVisible(true);
        GD.Print("DISC_MENUS load_screen open slots=" + SaveSlotSummary());
    }

    private string SaveSlotSummary()
    {
        int used = 0; for (int slot = 0; slot < SaveSlots; slot++) if (Occupied(slot)) used++;
        return $"{used}/{SaveSlots}";
    }

    public bool DiscLoadScreenOpen => _discLoadLayer != null;

    /// <summary>The load screen returns its result (800594d0): 0 New Game, 2 a save was loaded.</summary>
    public void DiscLoadSelected(int result)
    {
        // 801c6388: New Game checks disc word 0; Continue checks the restored record's variable 0xa4.
        int required = result == 2 ? checked((int)(Campaign ?? throw new InvalidOperationException("Continue restored no campaign.")).Variables.Read(XenoMemoryCard.DiscWord - XenoSaveRecord.Variables, false) + 1) : 1;
        RequireDisc(required, () => CompleteDiscLoadSelected(result));
    }

    private void CompleteDiscLoadSelected(int result)
    {
        var view = _discLoadOwner; if (view == null || !IsInstanceValid(view)) return;
        view.Host.ResultByte = result; // 800594d0
        // A new game's file starts at 0:00:00 (the play-time counter is word 0 of the memory-card file).
        if (result == 0 && Campaign != null) Campaign.PlayTime = 0;
        GD.Print($"DISC_MENUS load_screen closed result={result}");
        _discLoadLayer?.QueueFree(); _discLoadLayer = null; _discLoadOwner = null;
        DiscMenuClosed(view);
    }

    /// <summary>Continue: the slot's memory-card file replaces the save record (801cb304: the file read, its sum checked,
    /// 801e4d10 the record restored over the running one, here New Game's image, with its Gears recalculated); the title
    /// field's script continues on its own bank (80079f20.. writes variables 0x46 and 4 there and +0x2320 into the loaded record).</summary>
    private string LoadDiscSave(int slot)
    {
        var view = _discLoadOwner;
        if (view == null || !IsInstanceValid(view)) return "Continue is chosen on the title's load screen.";
        XenoWorld restored;
        try { restored = ReadCardFile(slot); }
        catch (Exception failure) when (failure is System.IO.IOException or System.IO.InvalidDataException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        { return "Could not read save: " + failure.Message; }
        if (restored.Resume.Field < 0 || restored.Resume.Entry < 0) return "The save has no resume field.";
        // 8005941c is a kernel word, not part of the save: a load keeps the running value (e.g. the lost battle's count).
        // 80059179 and 800c3d64 are RAM words outside the record as well (the title field's exit writes both again, 80078abc).
        if (Campaign != null) { restored.BattleCounter = Campaign.BattleCounter; restored.GearBodyByte = Campaign.GearBodyByte; }
        Campaign = restored;
        var menus = view.State.Menus; menus.Resume = restored.Resume; menus.RecordVariable = variable => restored.Variables.Read(variable, false);
        GD.Print($"DISC_MENUS loaded slot={slot + 1} file={XenoMemoryCard.FileName(slot)} field={restored.Resume.Field} entry={restored.Resume.Entry} play_time={restored.PlayTime}");
        CloseSaveSlots();
        DiscLoadSelected(2);
        return "";
    }

    /// <summary>A disc-path save: the campaign's save record (resume words written by 800a30fc while the field ran) as the
    /// slot's memory-card file. The world map saves from its menu too (80059171 = 1 there).</summary>
    private string WriteDiscSave(int slot)
    {
        var view = DiscField;
        bool map = view == null && IsInstanceValid(WorldMapView) && WorldMapView!.Tasks != null;
        if (Campaign == null || DiscBattle != null || view == null && !map) return "The party cannot save here.";
        // The resume words are the ones the field's last record step wrote (800a31e8 at the start of the frame that served
        // the menu); the menu itself does not run the step.
        // On the map the resume words are the ones 56 left (+0x231a the map, +0x231e, +0x2320) with the menu's +0x231c and
        // +0x1836 (WorldMapTasks.MenuOpening, 800758c0).
        try { WriteCardFile(slot); return ""; }
        catch (Exception failure) when (failure is System.IO.IOException or System.IO.InvalidDataException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        { return "Could not write save: " + failure.Message; }
    }
}
