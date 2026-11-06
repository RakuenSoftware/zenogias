using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wol.Engine;
using Wol.Engine.Events;
using Wol.Engine.Audio;
using Wol.Engine.Display;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

/// <summary>Game presentation adapter. All translated disc control flow executes in WoL.</summary>
public partial class TitleLoop : Node
{
    [Signal] public delegate void NewGameRequestedEventHandler();
    public const string Preferences = "user://settings.cfg";
    public WorldEventRuntime? Runtime;
    public GDictionary State = new(), ActiveMovie = new(), FieldWorld = new(), NextField = new(), BattleRequest = new();
    public HashSet<string> Presented = new();
    private WorldEventRuntime? _presentationRuntime;
    private GDictionary _menuCommand = new();
    private readonly Queue<GDictionary> _presentationCommands = new();
    private readonly HashSet<string> _queuedPresentationIds = new();
    private readonly Queue<(string Id, bool Interrupt)> _presentationCancellations = new();
    private readonly Dictionary<string, GArray> _battleSlotPaths = new();
    // Reusable synchronous presentation inputs, never character/stat records.
    private readonly GDictionary _tickPositions = new(), _tickFacts = new(), _tickExtents = new(), _tickHeights = new(), _tickScales = new(), _tickDialogues = new();
    private readonly Dictionary<string, GDictionary> _tickCoordinates = new();
    public GArray FieldCompletions = new();
    public bool Paused, TitleConfirmConsumed, PresentationPrepared, FramePresentation;
    public int SoundMode, FieldId = -1, FieldEntry, SceneTickHz = 60;
    public float Volume = 1;
    public bool Stereo => SoundMode != 2;
    public readonly AudioEffectStereoEnhance SoundWidth = new();
    public string Failure = "";
    public FieldView? FieldView;
    public AudioDirector Audio = null!;
    public ShopMenu Shop = null!;
    public AcceptDialog? FailureDialog;
    public CanvasLayer? MovieOverlay;
    public double SceneTickAccumulator;
    public long TickInputAllocatedBytes, TickPresentationAllocatedBytes;
    internal static readonly GArray PersistentWorldRoots = new() { "roster", "actors", "character_stats", "party", "party_frame_mask", "available_party", "gold", "inventory", "inventory_slots", "mounted", "assigned_gears", "random_seed" };
    private static readonly StringName EventEnabledMeta = "event_enabled";
    internal static readonly GDictionary RosterScalarViews = new()
    {
        ["mounted"] = new GDictionary { ["property"] = "mounted", ["default"] = false },
        ["assigned_gears"] = new GDictionary { ["property"] = "assigned_gear", ["default"] = -1 },
    };
    private static readonly string[] ActorEquipmentFields = { "weapon_id", "accessory_0", "accessory_1", "accessory_2" };
    // Native dictionary keys are immutable; command polling reuses their owners.
    private static readonly Variant TitleKey__event_cancelled = "_event_cancelled";
    private static readonly Variant TitleKey_action = "action";
    private static readonly Variant TitleKey_actor = "actor";
    private static readonly Variant TitleKey_actor_tick = "actor_tick";
    private static readonly Variant TitleKey_adapter_command_usec = "adapter_command_usec";
    private static readonly Variant TitleKey_adapter_event_usec = "adapter_event_usec";
    private static readonly Variant TitleKey_adapter_field_usec = "adapter_field_usec";
    private static readonly Variant TitleKey_adapter_present_usec = "adapter_present_usec";
    private static readonly Variant TitleKey_adapter_samples = "adapter_samples";
    private static readonly Variant TitleKey_additional_presented = "additional_presented";
    private static readonly Variant TitleKey_animations = "animations";
    private static readonly Variant TitleKey_args = "args";
    private static readonly Variant TitleKey_asset = "asset";
    private static readonly Variant TitleKey_await = "await";
    private static readonly Variant TitleKey_battle_frames = "battle.frames";
    private static readonly Variant TitleKey_battle_slots = "battle_slots";
    private static readonly Variant TitleKey_buttons = "buttons";
    private static readonly Variant TitleKey_command_id = "command_id";
    private static readonly Variant TitleKey_complete = "complete";
    private static readonly Variant TitleKey_completed = "completed";
    private static readonly Variant TitleKey_controlled_actor = "controlled_actor";
    private static readonly Variant TitleKey_dialogues = "dialogues";
    private static readonly Variant TitleKey_direction = "direction";
    private static readonly Variant TitleKey_enabled = "enabled";
    private static readonly Variant TitleKey_entities = "entities";
    private static readonly Variant TitleKey_entry = "entry";
    private static readonly Variant TitleKey_error = "error";
    private static readonly Variant TitleKey_events = "events";
    private static readonly Variant TitleKey_extra_amv_next = "extra_amv_next";
    private static readonly Variant TitleKey_facts = "facts";
    private static readonly Variant TitleKey_field = "field";
    private static readonly Variant TitleKey_field_encounter_input = "field.encounter_input";
    private static readonly Variant TitleKey_filled = "filled";
    private static readonly Variant TitleKey_frame = "frame";
    private static readonly Variant TitleKey_frame_extents = "frame_extents";
    private static readonly Variant TitleKey_frame_header_extent = "frame_header_extent";
    private static readonly Variant TitleKey_frame_header_height = "frame_header_height";
    private static readonly Variant TitleKey_frame_heights = "frame_heights";
    private static readonly Variant TitleKey_frame_scales = "frame_scales";
    private static readonly Variant TitleKey_frames = "frames";
    private static readonly Variant TitleKey_handoff_id = "handoff_id";
    private static readonly Variant TitleKey_id = "id";
    private static readonly Variant TitleKey_input = "input";
    private static readonly Variant TitleKey_key = "key";
    private static readonly Variant TitleKey_loop = "loop";
    private static readonly Variant TitleKey_message = "message";
    private static readonly Variant TitleKey_mode = "mode";
    private static readonly Variant TitleKey_new_game = "new_game";
    private static readonly Variant TitleKey_ok = "ok";
    private static readonly Variant TitleKey_outbox = "outbox";
    private static readonly Variant TitleKey_pending = "pending";
    private static readonly Variant TitleKey_position = "position";
    private static readonly Variant TitleKey_positions = "positions";
    private static readonly Variant TitleKey_requested = "requested";
    private static readonly Variant TitleKey_requests = "requests";
    private static readonly Variant TitleKey_result = "result";
    private static readonly Variant TitleKey_resume = "resume";
    private static readonly Variant TitleKey_return_field = "return_field";
    private static readonly Variant TitleKey_source_extent = "source_extent";
    private static readonly Variant TitleKey_source_height = "source_height";
    private static readonly Variant TitleKey_source_scale = "source_scale";
    private static readonly Variant TitleKey_state = "state";
    private static readonly Variant TitleKey_stream = "stream";
    private static readonly Variant TitleKey_target = "target";
    private static readonly Variant TitleKey_ticks = "ticks";
    private static readonly Variant TitleKey_type = "type";
    private static readonly Variant TitleKey_world = "world";
    private static readonly Variant TitleKey_x = "x";
    private static readonly Variant TitleKey_y = "y";
    private static readonly Variant TitleKey_z = "z";
    private string _startupAction = "boot";
    private bool _titleExtraAmvNext;
    private XenogearsAssets _assets = null!;
    private SceneManager _scenes = null!;
    private (WorldEventRuntime Runtime, GDictionary State, HashSet<string> Presented, GArray Completions, FieldView View, int Field, int Entry, int Hz, double Accumulator, bool Prepared)? _suspendedField;
    public void FieldFailed(string detail)
    {
        Failure = detail; Paused = true; if (IsInstanceValid(FieldView)) FieldView!.Field.SetPhysicsProcess(false); GD.PushError(detail);
        if (DisplayServer.GetName() == "headless") return;
        if (FailureDialog == null)
        {
            FailureDialog = new AcceptDialog { Title = "Scene could not continue" }; FailureDialog.GetOkButton().Text = "Return to title"; FailureDialog.Confirmed += ReturnToTitle; FailureDialog.Canceled += ReturnToTitle; AddChild(FailureDialog);
        }
        FailureDialog.DialogText = "This development build cannot continue this scene yet.\n\n" + detail; FailureDialog.PopupCentered(new Vector2I(720, 180));
    }
    public void ReturnToTitle()
    {
        if (IsInstanceValid(Shop)) Shop.Close();
        CloseSaveSlots(); _loadedCheckpoint = new(); _menuCommand.Dispose(); _menuCommand = new();

        for (int channel = 0; channel < 8; channel++) Audio.PresentCommand(new() { ["type"] = "sound.stop", ["args"] = new GDictionary { ["channel"] = channel } });
        Audio.PresentCommand(new() { ["type"] = "music.stop", ["args"] = new GDictionary() });
        _suspendedField = null; State = new(); FieldWorld.Clear(); Presented.Clear(); FieldCompletions.Clear(); NextField.Clear(); BattleRequest.Clear(); ActiveMovie.Clear(); FieldId = -1; FieldEntry = 0; FieldView = null; Failure = ""; Paused = false; TitleConfirmConsumed = false; SceneTickAccumulator = 0; Runtime = null;
        if (MovieOverlay != null) { MovieOverlay.QueueFree(); MovieOverlay = null; }
        _ = _scenes.ChangeScene("res://scenes/startup.tscn", 0);
    }
    public void ChangeField(int id, int entry = 0)
    {
        using var previousWorld = State.GetValueOrDefault("world", new GDictionary()).AsGodotDictionary();
        FieldWorld = new() { ["vars"] = previousWorld.GetValueOrDefault("vars", new GDictionary()).AsGodotDictionary().Duplicate(true) };
        string transfer = WorldRules.MoveRoots(previousWorld, FieldWorld, PersistentWorldRoots); if (transfer != "") { FieldFailed(transfer); return; }
        FieldId = id; FieldEntry = entry; BattleRequest.Clear(); FieldView = null; PresentationPrepared = false; State = new(); Presented.Clear(); FieldCompletions.Clear(); Paused = true;
        _ = _scenes.ChangeScene("res://scenes/field/field.tscn", 0);
    }
    public void StartBattle(GDictionary request)
    {
        bool returning = request.GetValueOrDefault("resume", false).AsBool();
        if (returning && (_suspendedField != null || Runtime == null || !IsInstanceValid(FieldView) || !request.ContainsKey("handoff_id"))) { FieldFailed("Returning battle has no available field invocation."); return; }
        string asset = $"battle.{FieldId}.{request["asset"].AsInt32()}";
        if (!_assets.ResolvedAssets.ContainsKey(asset)) { FieldFailed("Missing installed battle " + asset); return; }
        if (returning) _suspendedField = (Runtime!, State, Presented, FieldCompletions, FieldView!, FieldId, FieldEntry, SceneTickHz, SceneTickAccumulator, PresentationPrepared);
        using var previousWorld = State.GetValueOrDefault("world", new GDictionary()).AsGodotDictionary();
        FieldWorld = new() { ["vars"] = previousWorld.GetValueOrDefault("vars", new GDictionary()).AsGodotDictionary().Duplicate(true) };
        string transfer = WorldRules.MoveRoots(previousWorld, FieldWorld, PersistentWorldRoots); if (transfer != "") { FieldFailed(transfer); return; }
        BattleRequest = request.Duplicate(true); FieldView = null; PresentationPrepared = false; State = new(); Presented = new(); FieldCompletions = new(); Paused = true;
        _ = _scenes.ChangeScene("res://scenes/field/field.tscn", 0, returning ? SceneManager.SceneChangeMode.Suspend : SceneManager.SceneChangeMode.Replace);
    }
    public async Task FinishBattle()
    {
        try
        {
            if (_suspendedField is not { } saved || !BattleRequest.GetValueOrDefault("resume", false).AsBool()) { FieldFailed("Battle has no retained field invocation to resume."); return; }
            Paused = true;
            while (_scenes.IsTransitioning) await ToSignal(_scenes, SceneManager.SignalName.TransitionFinished);
            var results = State["world"].AsGodotDictionary(); var fieldWorld = saved.State["world"].AsGodotDictionary();
            string transfer = WorldRules.MoveRoots(results, fieldWorld, PersistentWorldRoots); if (transfer != "") { FieldFailed(transfer); return; }
            foreach (var pair in results.GetValueOrDefault("vars", new GDictionary()).AsGodotDictionary()) if (int.Parse(pair.Key.AsString()) < 0x400) fieldWorld["vars"].AsGodotDictionary()[pair.Key] = pair.Value;
            string handoff = BattleRequest["handoff_id"].AsString(); Runtime = saved.Runtime; State = saved.State; Presented = saved.Presented; FieldCompletions = saved.Completions; FieldView = saved.View; FieldId = saved.Field; FieldEntry = saved.Entry; SceneTickHz = saved.Hz; SceneTickAccumulator = saved.Accumulator; PresentationPrepared = saved.Prepared;
            BattleRequest = new(); _suspendedField = null; Audio.PresentationHz = SceneTickHz;
            var result = Runtime.CompleteCommand(State, handoff); if (!result["ok"].AsBool()) { FieldFailed(result["error"].AsString()); return; } State = Runtime!.CurrentState!;
            await _scenes.ChangeScene("", 0, SceneManager.SceneChangeMode.Resume);
            if (Failure == "") Paused = false;
        }
        catch (Exception error) { FieldFailed("Battle return failed: " + error.Message); }
    }
    public void FieldReady(FieldView view)
    {
        int progress = FieldWorld.GetValueOrDefault("vars", new GDictionary()).AsGodotDictionary().GetValueOrDefault("0", 0).AsInt32();
        string key = BattleRequest.Count == 0 ? $"field.{FieldId}.events" : $"battle.{FieldId}.{BattleRequest["asset"].AsInt32()}.cinematic";
        string path = _assets.ResolvedAssets.GetValueOrDefault(key + "." + progress, _assets.ResolvedAssets.GetValueOrDefault(key, "")).AsString();
        if (path == "") { FieldFailed("The installed field events need rebuilding: " + FieldId); return; }
        using var program = _assets.EventContent(_assets.ResolvedAssets.ContainsKey(key + "." + progress) ? key + "." + progress : key);
        if (program.Count == 0 || program.GetValueOrDefault("errors", new GArray()).AsGodotArray().Count > 0) { FieldFailed("The installed field event catalog is incomplete."); return; }
        using var world = program["world"].AsGodotDictionary().Duplicate(true);
        if (program.GetValueOrDefault("source", new GDictionary()).AsGodotDictionary().GetValueOrDefault("normal_encounter", false).AsBool() && !FieldWorld.ContainsKey("party")) { FieldFailed("Encounter has no live party roster."); return; }
        if (BattleRequest.Count > 0)
        {
            world["vars"] = FieldWorld.GetValueOrDefault("vars", new GDictionary()).AsGodotDictionary().Duplicate(true); if (!world.ContainsKey("input")) world["input"] = new GDictionary { ["buttons"] = 0 }; var entities = new GDictionary(); world["entities"] = entities;
            foreach (var actor in world["gear_positions"].AsGodotDictionary().Keys) entities[actor] = new GDictionary { ["enabled"] = false };
            foreach (var character in view.Document.GetValueOrDefault("characters", new GArray()).AsGodotArray()) entities[character.AsGodotDictionary()["id"].AsInt32().ToString()] = new GDictionary { ["enabled"] = true };
            if (!program["actions"].AsGodotDictionary().ContainsKey("input.buttons")) program["actions"].AsGodotDictionary()["input.buttons"] = Json.ParseString("""{"effects":[{"op":"copy","path":["input","buttons"],"scope":"facts","value_path":["buttons"]}]}""");
        }
        using var configuration = program.GetValueOrDefault("configuration", new GDictionary()).AsGodotDictionary();
        configuration["reference_roots"] = new GArray { new GArray { "roster", "actors", "character_stats", "battle_slots" } };
        Runtime = new WorldEventRuntime(program["catalog"].AsGodotArray(), program["actions"].AsGodotDictionary(), new(), 3, configuration, new Wol.Engine.Combat.CommandExecutor(new Xeno.Combat.XenogearsCombatRules()));
        if (Runtime.Errors.Count > 0) { FieldFailed(string.Join("; ", Runtime.Errors)); return; }
        foreach (var pair in FieldWorld.GetValueOrDefault("vars", new GDictionary()).AsGodotDictionary()) if (int.Parse(pair.Key.AsString()) < 0x400) world["vars"].AsGodotDictionary()[pair.Key] = pair.Value;
        if (FieldWorld.GetValueOrDefault("inventory").VariantType == Variant.Type.Dictionary && world.GetValueOrDefault("inventory").VariantType == Variant.Type.Dictionary)
        {
            using var inventory = FieldWorld["inventory"].AsGodotDictionary();
            foreach (var entry in world["inventory"].AsGodotDictionary()) if (!inventory.ContainsKey(entry.Key)) inventory[entry.Key] = entry.Value;
        }
        if (FieldWorld.GetValueOrDefault("inventory").VariantType == Variant.Type.Dictionary && !FieldWorld.ContainsKey("inventory_slots") && world.ContainsKey("inventory_slots"))
        {
            using var slots = world["inventory_slots"].AsGodotDictionary().Duplicate(true);
            foreach (var bank in slots.Values) { using var entries = bank.AsGodotArray(); for (int index = 0; index < entries.Count; index++) entries[index] = -1; }
            foreach (var entry in FieldWorld["inventory"].AsGodotDictionary()) if (entry.Value.AsInt32() > 0 && int.TryParse(entry.Key.AsString(), out int encoded) && encoded is >= 0 and < 1280)
            {
                using var bank = slots[(encoded / 256).ToString()].AsGodotArray();
                for (int index = 0; index < bank.Count; index++) if (bank[index].AsInt32() < 0) { bank[index] = encoded; break; }
            }
            FieldWorld["inventory_slots"] = slots;
        }
        bool incomingEntities = FieldWorld.ContainsKey("actors"), incomingCharacters = FieldWorld.ContainsKey("character_stats");
        string transfer = WorldRules.MoveRoots(FieldWorld, world, PersistentWorldRoots); if (transfer != "") { FieldFailed(transfer); return; }
        if (!incomingEntities && incomingCharacters) world["actors"] = new GDictionary();
        // Character lookup tables are addresses only. Active/inactive rosters
        // own the records in both fields and combat; scene entry never clones
        // stats or imports fresh templates over existing live characters.
        using var actorRegistry = world.GetValueOrDefault("actors", new GDictionary()).AsGodotDictionary();
        using var characterRecords = world.GetValueOrDefault("character_stats", new GDictionary()).AsGodotDictionary();
        world["actors"] = actorRegistry;
        foreach (var entry in characterRecords)
        {
            string id = entry.Key.AsString(); using var record = entry.Value.AsGodotDictionary();
            if (!record.ContainsKey("$ref") && !actorRegistry.ContainsKey(id)) actorRegistry[id] = record;
            if (!actorRegistry.ContainsKey(id)) { FieldFailed("Missing live character record: " + id); return; }
            using var actorValue = WorldRules.At(world, new GArray { "actors", id }); using var actor = actorValue.AsGodotDictionary();
            if (!record.ContainsKey("$ref")) foreach (string equipmentKey in ActorEquipmentFields) if (!actor.ContainsKey(equipmentKey) && record.TryGetValue(equipmentKey, out var initialEquipment)) actor[equipmentKey] = initialEquipment;
        }
        world["character_stats"] = characterRecords;
        string rosterError = WorldRules.ReconcileRoster(world, new GArray { "roster" }, new GArray { "party" }, new GArray { "character_stats" }, new GArray { new GArray { "actors" }, new GArray { "character_stats" } }, 3, RosterScalarViews);
        if (rosterError != "") { FieldFailed(rosterError); return; }
        world["vars"].AsGodotDictionary()["2"] = FieldEntry;
        var initial = program.GetValueOrDefault("source", new GDictionary()).AsGodotDictionary().GetValueOrDefault("initial_progress");
        if (initial.VariantType != Variant.Type.Nil && initial.AsInt32() != world["vars"].AsGodotDictionary().GetValueOrDefault("0", 0).AsInt32()) { FieldFailed("The installed scene does not match the current story progress."); return; }
        SceneTickHz = program.GetValueOrDefault("presentation_hz", 60).AsInt32(); if (SceneTickHz is not (30 or 60)) { FieldFailed("Unsupported installed scene clock."); return; }
        SceneTickAccumulator = 0;
        if (!Mathf.IsEqualApprox(view.Field.PresentationHz, SceneTickHz)) { FieldFailed("Installed event/presentation clocks disagree."); return; }
        Audio.PresentationHz = SceneTickHz;
        foreach (var pair in world.GetValueOrDefault("entities", new GDictionary()).AsGodotDictionary())
        {
            string actor = pair.Key.AsString(); var entity = pair.Value.AsGodotDictionary(); if (!entity.ContainsKey("position") || !view.Field.Actors.ContainsKey(actor)) continue;
            var point = view.Field.Actors[actor].Position; entity["position"] = new GDictionary { ["x"] = point.X, ["y"] = point.Y, ["z"] = point.Z };
        }
        if (_loadedCheckpoint.Count > 0) { world["checkpoint"] = _loadedCheckpoint; _loadedCheckpoint = new(); }
        State = Runtime.InitialState(world); FieldView = view; view.Field.InteractionTargets = program.GetValueOrDefault("interactions", new GDictionary()).AsGodotDictionary().Duplicate(true); view.Field.InteractionRequested += FieldInteractionRequested; Paused = false;
        var result = Runtime.Dispatch(State, BattleRequest.Count == 0 ? "field.enter" : "battle.enter");
        if (!result["ok"].AsBool()) { FieldFailed("Cannot enter " + key + ": " + result["error"]); return; }
        State = Runtime!.CurrentState!; PresentCommands();
    }
    public void FieldCommandCompleted(string id, GDictionary facts)
    {
        var receipt = new GDictionary { ["id"] = id, ["facts"] = facts };
        if (_suspendedField is { } saved && saved.Presented.Contains(id)) saved.Completions.Add(receipt);
        else if (Presented.Contains(id)) FieldCompletions.Add(receipt);
    }
    public void FieldInteractionRequested(string actor, bool contact)
    {
        string key = actor + (contact ? ".3" : ".2");
        if (Paused || Failure != "" || !State.GetValueOrDefault("world", new GDictionary()).AsGodotDictionary().GetValueOrDefault("requests", new GDictionary()).AsGodotDictionary().ContainsKey(key)) return;
        var world = State["world"].AsGodotDictionary(); var request = world["requests"].AsGodotDictionary()[key].AsGodotDictionary();
        if (request["requested"].AsInt32() != request["completed"].AsInt32() || !world["entities"].AsGodotDictionary()[actor].AsGodotDictionary()["enabled"].AsBool()) return;
        var result = Runtime!.Dispatch(State, "field.interact." + key, validatedInput: true); if (!result["ok"].AsBool()) { FieldFailed(result["error"].AsString()); return; }
        State = Runtime!.CurrentState!; PresentCommands();
    }
    public override void _Ready()
    {
        _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); _scenes = GetNode<SceneManager>("/root/SceneManager"); Audio = new AudioDirector(); AddChild(Audio); Audio.CommandCompleted += FieldCommandCompleted; Shop = new ShopMenu(); AddChild(Shop);
        using var config = new ConfigFile(); if (config.Load(Preferences) == Error.Ok)
        {
            _assets.EnhanceSprites = config.GetValue("xeno", "enhance_sprites", true).AsBool();
            SoundMode = Math.Clamp(config.GetValue("audio", "mode", 0).AsInt32(), 0, 2); Volume = Mathf.Clamp(config.GetValue("audio", "volume", 1f).AsSingle(), 0, 1);
        }
        AudioServer.AddBusEffect(0, SoundWidth); ApplyAudio();
    }
    public override void _ExitTree()
    {
        Paused = true;
        if (_presentationRuntime != null) { _presentationRuntime.CommandEmitted -= CommandEmitted; _presentationRuntime.CommandRetired -= CommandRetired; }
        while (_presentationCommands.TryDequeue(out var command)) command.Dispose();
        foreach (var point in _tickCoordinates.Values) point.Dispose(); _tickCoordinates.Clear();
        foreach (var path in _battleSlotPaths.Values) path.Dispose(); _battleSlotPaths.Clear();
        _menuCommand.Dispose();
        _tickPositions.Dispose(); _tickFacts.Dispose(); _tickExtents.Dispose(); _tickHeights.Dispose(); _tickScales.Dispose(); _tickDialogues.Dispose();
    }
    public void Start()
    {
        if (State.Count > 0 || _assets.Failure != "") return; SceneTickHz = _assets.EventProgram.GetValueOrDefault("presentation_hz", 60).AsInt32(); SceneTickAccumulator = 0; Audio.PresentationHz = SceneTickHz;
        Runtime = new WorldEventRuntime(_assets.EventProgram["catalog"].AsGodotArray(), _assets.EventProgram["actions"].AsGodotDictionary());
        if (Runtime.Errors.Count > 0) { Failure = string.Join("; ", Runtime.Errors); GD.PushError(Failure); return; }
        using var world = _assets.EventProgram["world"].AsGodotDictionary().Duplicate(true); world["extra_amv_next"] = _titleExtraAmvNext;
        State = Runtime.InitialState(world); string action = _startupAction; _startupAction = "boot"; var result = Runtime.Dispatch(State, action);
        if (!result["ok"].AsBool()) { Failure = result["error"].AsString(); GD.PushError(Failure); return; }
        State = Runtime!.CurrentState!; PresentCommands();
    }
    public override void _PhysicsProcess(double delta)
    {
        TickInputAllocatedBytes = 0; TickPresentationAllocatedBytes = 0;
        if (Paused || Failure != "" || State.Count == 0 || GetTree().Paused) return; SceneTickAccumulator += delta * SceneTickHz; var runtime = Runtime!; var metrics = runtime.Diagnostics; GDictionary result; long fieldStarted, eventsStarted;
        if (SceneTickAccumulator < 1 - .000001) return; SceneTickAccumulator -= 1; long inputAllocated = GC.GetAllocatedBytesForCurrentThread(); fieldStarted = metrics.Count > 0 ? (long)Time.GetTicksUsec() : 0; using var operations = new GArray(); var operationRecords = new Godot.Collections.Array<GDictionary>(operations);
        int buttons = (Input.IsActionPressed("ui_accept") ? 0x20 : 0) | (Input.IsActionPressed("ui_cancel") ? 0x40 : 0) | (Input.IsActionPressed("field_jump") ? 0x80 : 0) | (BattleRequest.Count > 0 && Input.IsActionPressed("battle_medium") ? 0x10 : 0) | (Input.IsActionPressed("ui_up") ? 0x1000 : 0) | (Input.IsActionPressed("ui_right") ? 0x2000 : 0) | (Input.IsActionPressed("ui_down") ? 0x4000 : 0) | (Input.IsActionPressed("ui_left") ? 0x8000 : 0);
        if (IsInstanceValid(FieldView))
        {
            Audio.AdvancePresentation(); if (PresentationPrepared) PresentationPrepared = false; else FieldView!.Field.AdvancePresentation(); FieldView!.Visible = true;
            foreach (var value in FieldCompletions)
            {
                using var completionValue = value; using var completion = value.AsGodotDictionary(); using var completionId = completion[TitleKey_id]; using var completionFacts = completion[TitleKey_facts];
                using var operation = new GDictionary { [TitleKey_complete] = completionId, [TitleKey_facts] = completionFacts };
                if (completion.TryGetValue(TitleKey_additional_presented, out var additional)) { using var additionalValue = additional; operation[TitleKey_additional_presented] = additional; }
                operationRecords.Add(operation);
            }
            FieldCompletions.Clear();
            var positions = _tickPositions; positions.Clear(); var positionRecords = new Godot.Collections.Dictionary<Variant, GDictionary>(positions); using var positionWorldValue = State[TitleKey_world]; using var positionWorld = positionWorldValue.AsGodotDictionary(); using var positionEntities = positionWorld[TitleKey_entities].AsGodotDictionary();
            // Navigation consumes combatant positions, not pooled effect actors.
            using var positionSlots = BattleRequest.Count > 0 && positionWorld.ContainsKey(TitleKey_battle_slots) ? positionWorld[TitleKey_battle_slots].AsGodotDictionary() : null;
            using var positionIds = (GArray)(positionSlots ?? positionEntities).Keys;
            foreach (var actor in positionIds)
            {
                using var actorId = actor;
                if (positionSlots != null)
                {
                    string slotKey = actor.AsString();
                    if (!_battleSlotPaths.TryGetValue(slotKey, out var path)) { path = new() { TitleKey_battle_slots, actor }; path.MakeReadOnly(); _battleSlotPaths.Add(slotKey, path); }
                    using var combatantValue = WorldRules.At(positionWorld, path); using var combatant = combatantValue.AsGodotDictionary();
                    if (!combatant[TitleKey_filled].AsBool()) continue;
                }
                if (!FieldView.Field.Actors.TryGetValue(actor.AsString(), out var node)) { FieldFailed("Missing field actor " + actor); return; }
                string pointId = actor.AsString();
                if (!_tickCoordinates.TryGetValue(pointId, out var coordinates)) { coordinates = new GDictionary(); _tickCoordinates.Add(pointId, coordinates); }
                var point = node.Position; coordinates[TitleKey_x] = point.X; coordinates[TitleKey_y] = point.Y; coordinates[TitleKey_z] = point.Z; positionRecords[actor] = coordinates;
            }
            var tickFacts = _tickFacts; tickFacts.Clear(); tickFacts[TitleKey_actor_tick] = FieldView.Field.ActorPresentationTick; var factTables = new Godot.Collections.Dictionary<Variant, GDictionary>(tickFacts); factTables[TitleKey_positions] = positions;
            if (BattleRequest.Count > 0 && runtime.Actions.ContainsKey(TitleKey_battle_frames))
            {
                var extents = _tickExtents; var heights = _tickHeights; var scales = _tickScales; extents.Clear(); heights.Clear(); scales.Clear(); using var slots = positionWorld[TitleKey_battle_slots].AsGodotDictionary(); using var frameRecords = positionWorld["battle_frames"].AsGodotDictionary();
                using var frameSlots = (GArray)slots.Keys;
                foreach (var slot in frameSlots)
                {
                    using var slotId = slot;
                    string slotKey = slot.AsString();
                    if (!_battleSlotPaths.TryGetValue(slotKey, out var path)) { path = new() { TitleKey_battle_slots, slot }; path.MakeReadOnly(); _battleSlotPaths.Add(slotKey, path); }
                    using var combatantValue = WorldRules.At(positionWorld, path); using var combatant = combatantValue.AsGodotDictionary();
                    using var dimensions = frameRecords[slot].AsGodotDictionary();
                    string pose = slot.AsString(); Variant extent = dimensions[TitleKey_frame_header_extent], height = dimensions[TitleKey_frame_header_height];
                    while (combatant[TitleKey_filled].AsBool() && FieldView.Field.ActorAttachments.TryGetValue(pose, out var attachment)) pose = attachment[TitleKey_target].AsString();
                    if (combatant[TitleKey_filled].AsBool() && FieldView.Field.CurrentCharacterFrames.TryGetValue(pose, out var frame))
                    {
                        if (frame.TryGetValue(TitleKey_source_extent, out var authoredExtent)) extent = authoredExtent;
                        if (frame.TryGetValue(TitleKey_source_height, out var authoredHeight)) height = authoredHeight;
                    }
                    extents[slot] = extent; heights[slot] = height; scales[slot] = combatant[TitleKey_source_scale];
                }
                factTables[TitleKey_frame_extents] = extents; factTables[TitleKey_frame_heights] = heights; factTables[TitleKey_frame_scales] = scales;
            }
            if (runtime.Actions.ContainsKey(TitleKey_field_encounter_input))
            {
                var dialogues = _tickDialogues; dialogues.Clear(); foreach (string actor in FieldView.Field.Dialogues.Keys) dialogues[actor] = true;
                tickFacts[TitleKey_buttons] = buttons; tickFacts[TitleKey_controlled_actor] = FieldView.Field.PlayerId; factTables[TitleKey_dialogues] = dialogues;
            }
            using var tickOperation = new GDictionary { [TitleKey_action] = BattleRequest.Count == 0 ? "field.tick" : "battle.tick" };
            new Godot.Collections.Dictionary<Variant, GDictionary>(tickOperation)[TitleKey_facts] = tickFacts; operationRecords.Add(tickOperation);
        }
        using var inputWorldValue = State[TitleKey_world]; using var world = inputWorldValue.AsGodotDictionary(); using var inputState = world[TitleKey_input].AsGodotDictionary(); int previous = inputState[TitleKey_buttons].AsInt32();
        if (previous != buttons)
        {
            using var inputFacts = new GDictionary { [TitleKey_buttons] = buttons }; using var inputOperation = new GDictionary { [TitleKey_action] = "input.buttons" };
            new Godot.Collections.Dictionary<Variant, GDictionary>(inputOperation)[TitleKey_facts] = inputFacts; operationRecords.Add(inputOperation);
        }
        TickInputAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - inputAllocated;
        eventsStarted = metrics.Count > 0 ? (long)Time.GetTicksUsec() : 0; result = runtime.AdvanceTicks(State, before: operations, validatedInput: true);
        if (!result[TitleKey_ok].AsBool()) { FieldFailed(result[TitleKey_error].AsString()); result.Dispose(); return; }
        using var resultStateValue = result[TitleKey_state]; var previousState = State; State = runtime.CurrentState!; previousState.Dispose(); result.Dispose();
        if (IsInstanceValid(FieldView) && FieldView!.Field.InteractionTargets.Count > 0)
        {
            using var updatedWorldValue = State[TitleKey_world]; using var updatedWorld = updatedWorldValue.AsGodotDictionary(); using var updatedEntities = updatedWorld[TitleKey_entities].AsGodotDictionary();
            using var interactionIds = (GArray)FieldView.Field.InteractionTargets.Keys;
            foreach (var actor in interactionIds)
            {
                using var actorId = actor; using var entityValue = updatedEntities[actor]; using var entity = entityValue.AsGodotDictionary(); bool enabled = entity[TitleKey_enabled].AsBool(); var node = FieldView.Field.Actors[actor.AsString()];
                if (node.GetMeta(EventEnabledMeta, true).AsBool() != enabled) node.SetMeta(EventEnabledMeta, enabled);
            }
        }
        long presentationAllocated = GC.GetAllocatedBytesForCurrentThread(), presentationStarted = metrics.Count > 0 ? (long)Time.GetTicksUsec() : 0; FramePresentation = true; PresentCommands(); FramePresentation = false;
        TickPresentationAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - presentationAllocated;
        if (metrics.Count > 0)
        {
            metrics[TitleKey_adapter_samples] = metrics.GetValueOrDefault(TitleKey_adapter_samples, 0).AsInt64() + 1; metrics[TitleKey_adapter_field_usec] = metrics.GetValueOrDefault(TitleKey_adapter_field_usec, 0).AsInt64() + eventsStarted - fieldStarted;
            metrics[TitleKey_adapter_event_usec] = metrics.GetValueOrDefault(TitleKey_adapter_event_usec, 0).AsInt64() + (presentationStarted - eventsStarted); metrics[TitleKey_adapter_present_usec] = metrics.GetValueOrDefault(TitleKey_adapter_present_usec, 0).AsInt64() + (long)Time.GetTicksUsec() - presentationStarted;
        }
        if (GetTree().CurrentScene is TitleScreen title) title.SetMenuVisible(MenuCommand().Count > 0);

    }
    public override void _Input(InputEvent @event)
    {
        if (IsInstanceValid(Shop) && Shop.IsOpen) return;
        int button = @event.IsAction("ui_accept") ? 0x20 : BattleRequest.Count == 0 ? 0 : @event.IsAction("ui_cancel") ? 0x40 : @event.IsAction("field_jump") ? 0x80 : @event.IsAction("battle_medium") ? 0x10 : @event.IsAction("ui_up") ? 0x1000 : @event.IsAction("ui_right") ? 0x2000 : @event.IsAction("ui_down") ? 0x4000 : @event.IsAction("ui_left") ? 0x8000 : 0;
        if (Failure != "" || button == 0 || State.Count == 0) return;
        int held = State["world"].AsGodotDictionary()["input"].AsGodotDictionary()["buttons"].AsInt32();
        using var result = Runtime!.Dispatch(State, "input.buttons", new() { ["buttons"] = @event.IsPressed() ? held | button : held & ~button }, validatedInput: true);
        if (!result["ok"].AsBool()) { Failure = result["error"].AsString(); GD.PushError(Failure); return; }
        var previousState = State; State = Runtime!.CurrentState!; previousState.Dispose();
        if (FieldId < 0 && !Paused && ActiveMovie.Count == 0 && @event.IsPressed() && MenuCommand().Count == 0) { TitleConfirmConsumed = true; GetViewport().SetInputAsHandled(); }
        else if (TitleConfirmConsumed) { GetViewport().SetInputAsHandled(); if (!@event.IsPressed()) TitleConfirmConsumed = false; }
    }
    public GDictionary MenuCommand() => _menuCommand;

    public void MenuActivity() { var command = MenuCommand(); if (command.Count == 0) return; var result = Runtime!.DeferCommand(State, command["id"].AsString(), 601); if (result["ok"].AsBool()) State = Runtime!.CurrentState!; }
    public void MenuSelected(int resultCode)
    {
        var command = MenuCommand(); if (command.Count == 0) return; var result = Runtime!.CompleteCommand(State, command["id"].AsString(), new() { ["menu_result"] = resultCode });
        if (!result["ok"].AsBool()) { Failure = result["error"].AsString(); GD.PushError(Failure); return; }
        State = Runtime!.CurrentState!; PresentCommands();
    }
    public void MovieFinished()
    {
        if (ActiveMovie.Count == 0) return; string id = ActiveMovie["id"].AsString(); ActiveMovie = new(); var result = Runtime!.CompleteCommand(State, id);
        if (!result["ok"].AsBool()) { Failure = result["error"].AsString(); GD.PushError(Failure); return; }
        State = Runtime!.CurrentState!;
        if (MovieOverlay != null)
        {
            MovieOverlay.QueueFree(); MovieOverlay = null; Paused = false;
            if (IsInstanceValid(FieldView)) FieldView!.Visible = true;
            PresentCommands(); return;
        }
        bool restore = true;
        foreach (var value in State["outbox"].AsGodotArray()) if (value.AsGodotDictionary()["type"].AsString() is "game.handoff" or "title.show" or "movie.play") { restore = false; break; }
        PresentCommands(); if (restore) _ = _scenes.ChangeScene("res://scenes/title/title.tscn", 0);
    }
    private void CommandEmitted(GDictionary command)
    {
        string type = command[TitleKey_type].AsString();
        if (type == "wait") return;
        if (type == "menu.open") { _menuCommand.Dispose(); using var menuLease = (Variant)command; _menuCommand = menuLease.AsGodotDictionary(); }
        string id = command[TitleKey_id].AsString();
        if (Presented.Contains(id) || !_queuedPresentationIds.Add(id)) return;
        using var lease = (Variant)command; _presentationCommands.Enqueue(lease.AsGodotDictionary());
    }
    private void CommandRetired(string id, bool cancelled)
    {
        if (_menuCommand.Count > 0 && _menuCommand[TitleKey_id].AsString() == id) { _menuCommand.Dispose(); _menuCommand = new(); }
        if (cancelled) _presentationCancellations.Enqueue((id, Presented.Contains(id)));
        _queuedPresentationIds.Remove(id); Presented.Remove(id);
    }
    public void PresentCommands()
    {
        if (!ReferenceEquals(_presentationRuntime, Runtime))
        {
            if (_presentationRuntime != null) { _presentationRuntime.CommandEmitted -= CommandEmitted; _presentationRuntime.CommandRetired -= CommandRetired; }
            while (_presentationCommands.TryDequeue(out var abandoned)) abandoned.Dispose();
            _queuedPresentationIds.Clear(); _presentationCancellations.Clear(); _menuCommand.Dispose(); _menuCommand = new();
            _presentationRuntime = Runtime!; _presentationRuntime.CommandEmitted += CommandEmitted; _presentationRuntime.CommandRetired += CommandRetired;
            _presentationRuntime.ReplayPresentationCommands();
        }
        while (_presentationCancellations.TryDequeue(out var cancelled))
        {
            if (cancelled.Interrupt && IsInstanceValid(FieldView))
            {
                using var cancellation = new GDictionary { [TitleKey_type] = "presentation.cancel_wait", [TitleKey_args] = new GDictionary { [TitleKey_command_id] = cancelled.Id } };
                FieldView!.Field.PresentCommand(cancellation); Audio.PresentCommand(cancellation);
            }
            bool queued = false; foreach (var receipt in FieldCompletions) if (receipt.AsGodotDictionary()[TitleKey_id].AsString() == cancelled.Id) { queued = true; break; }
            if (!queued) FieldCompletions.Add(new GDictionary { [TitleKey_id] = cancelled.Id, [TitleKey_facts] = new GDictionary() });
        }
        if (_presentationCommands.Count == 0) return;
        using var acknowledged = new GArray(); var acknowledgedIds = new Godot.Collections.Array<string>(acknowledged); var diagnostics = Runtime!.Diagnostics; bool diagnostic = diagnostics.Count > 0; var handoffs = new List<string>(); var requestedBattle = new GDictionary(); string requestedShop = "";
        int pendingCount = _presentationCommands.Count;
        for (int packet = 0; packet < pendingCount; packet++)
        {
            using var command = _presentationCommands.Dequeue();
            var text = new Godot.Collections.Dictionary<Variant, string>(command); string id = text[TitleKey_id], type = text[TitleKey_type];
            if (!_queuedPresentationIds.Remove(id) || !Presented.Add(id)) continue;
            using var argumentsValue = command[TitleKey_args]; using var args = argumentsValue.AsGodotDictionary(); bool blocking = command[TitleKey_await].AsBool();
            long commandStarted = diagnostic ? (long)Time.GetTicksUsec() : 0;
            switch (type)
            {
                case "music.play":
                case "music.stop":
                case "music.fade":
                case "music.tempo":
                case "sound.play":
                case "sound.stop":
                case "sound.volume":
                case "sound.pan":
                case "sound.wait":
                    {
                        var native = command.Duplicate(true); if (type is "music.play" or "sound.play")
                        {
                            string family = type == "music.play" ? "music" : "sound"; var asset = args[TitleKey_asset]; string identifier = asset.VariantType is Variant.Type.Int or Variant.Type.Float ? asset.AsInt32().ToString() : asset.AsString();
                            if (family == "music" && identifier == "255" || family == "sound" && identifier == "0") native[TitleKey_type] = family + ".stop";
                            else { var stream = _assets.AudioAsset(family, identifier); if (stream == null) { FieldFailed("Missing installed audio " + family + "/" + identifier); return; } var parameters = native[TitleKey_args].AsGodotDictionary(); parameters[TitleKey_stream] = stream; parameters[TitleKey_loop] = stream.Loop; parameters[TitleKey_key] = family + "/" + identifier; }
                        }
                        var error = Audio.PresentCommand(native); if (error != Error.Ok) { FieldFailed("Audio command " + type + ": " + error); return; }
                        break;
                    }
                case "movie.play":
                    if (FieldId < 0) _titleExtraAmvNext = State[TitleKey_world].AsGodotDictionary().GetValueOrDefault(TitleKey_extra_amv_next, false).AsBool();
                    ActiveMovie = command.Duplicate(true);
                    if (FieldId >= 0 && IsInstanceValid(FieldView))
                    {
                        Paused = true; FieldView!.Visible = false; MovieOverlay = new CanvasLayer { Layer = 100 }; AddChild(MovieOverlay);
                        MovieOverlay.AddChild(GD.Load<PackedScene>("res://scenes/movie/boot.tscn").Instantiate());
                    }
                    else _ = _scenes.ChangeScene("res://scenes/movie/boot.tscn", 0);
                    break;
                case "title.show": _ = _scenes.ChangeScene("res://scenes/title/title.tscn", 0); break;
                case "menu.open": if (GetTree().CurrentScene is TitleScreen title) title.SetMenuVisible(true); break;
                case "screen.fade":
                    if (IsInstanceValid(FieldView)) { var error = FieldView!.PresentCommand(command); if (error != Error.Ok) { FieldFailed("Field fade: " + error); return; } }
                    else if (GetTree().CurrentScene is TitleScreen screen) screen.FadeScreen(args[TitleKey_direction].AsString(), args[TitleKey_ticks].AsInt32()); break;
                case "game.handoff": EmitSignal(SignalName.NewGameRequested); NextField = new() { [TitleKey_field] = 4, [TitleKey_entry] = 0, [TitleKey_new_game] = true }; break;
                case "field.change": case "field.exit": NextField = args.Duplicate(true); if (blocking) handoffs.Add(id); break;
                case "worldmap.enter": NextField = new() { [TitleKey_field] = args[TitleKey_return_field].AsInt32() & 0x3fff, [TitleKey_entry] = args[TitleKey_position].AsInt32() }; if (blocking) handoffs.Add(id); break;
                case "battle.error": FieldFailed(args[TitleKey_message].AsString()); return;
                case "battle.play": requestedBattle = args.Duplicate(true); requestedBattle[TitleKey_handoff_id] = id; break;
                case "battle.script_return": if (BattleRequest.Count == 0) { FieldFailed("Battle return has no owning field handoff."); return; } if (args.GetValueOrDefault(TitleKey_result, 1).AsInt32() == 0x81) { _startupAction = "title.return"; ReturnToTitle(); return; } if (BattleRequest.GetValueOrDefault(TitleKey_resume, false).AsBool()) { _ = FinishBattle(); return; } NextField = new() { [TitleKey_field] = BattleRequest[TitleKey_return_field], [TitleKey_entry] = BattleRequest[TitleKey_entry] }; if (blocking) handoffs.Add(id); break;
                case "shop.open": requestedShop = id; break;
                case "game.menu": if (args.GetValueOrDefault(TitleKey_mode, 0).AsInt32() != 1) { FieldFailed("The normal game menu is not implemented yet."); return; } OpenSaveSlots(true, id); break;
                case "music.ready": FieldCommandCompleted(id, new()); break;
                default:
                    if (!IsInstanceValid(FieldView)) { FieldFailed("Unimplemented presentation command: " + type); return; }
                    var result = FieldView!.PresentCommand(command); if (result != Error.Ok) { FieldFailed($"Field {FieldId} command {type} {args}: {result}"); return; }
                    break;
            }
            if (diagnostic)
            {
                if (!diagnostics.ContainsKey(TitleKey_adapter_command_usec)) diagnostics[TitleKey_adapter_command_usec] = new GDictionary();
                var timings = diagnostics[TitleKey_adapter_command_usec].AsGodotDictionary(); timings[type] = timings.GetValueOrDefault(type, 0).AsInt64() + (long)Time.GetTicksUsec() - commandStarted;
            }
            if (!blocking) acknowledgedIds.Add(id);
        }
        if (acknowledged.Count > 0)
        {
            using var additional = acknowledged.Slice(1);
            if (FramePresentation && IsInstanceValid(FieldView) && ActiveMovie.Count == 0 && NextField.Count == 0 && requestedBattle.Count == 0 && handoffs.Count == 0) FieldCompletions.Add(new GDictionary { [TitleKey_id] = acknowledged[0], [TitleKey_facts] = new GDictionary(), [TitleKey_additional_presented] = additional });
            else { using var result = Runtime!.CompleteCommand(State, acknowledged[0].AsString(), new(), additional, validatedInput: true); if (!result[TitleKey_ok].AsBool()) { FieldFailed(result[TitleKey_error].AsString()); return; } var previous = State; State = Runtime!.CurrentState!; previous.Dispose(); }
        }
        foreach (string id in handoffs) { using var result = Runtime!.CompleteCommand(State, id, validatedInput: true); if (!result[TitleKey_ok].AsBool()) { FieldFailed(result[TitleKey_error].AsString()); return; } var previous = State; State = Runtime!.CurrentState!; previous.Dispose(); }
        if (requestedBattle.Count > 0) { StartBattle(requestedBattle); return; }
        if (NextField.Count > 0) { var destination = NextField.Duplicate(true); NextField.Clear(); if (destination.GetValueOrDefault(TitleKey_new_game, false).AsBool()) State.Clear(); ChangeField(destination[TitleKey_field].AsInt32(), destination.GetValueOrDefault(TitleKey_entry, 0).AsInt32()); return; }
        if (requestedShop != "" && Shop.Open(requestedShop) != Error.Ok) FieldFailed("Cannot open installed merchant session.");
    }
    public void ApplyAudio() { SoundWidth.PanPullout = new[] { 1f, 1.5f, 0f }[SoundMode]; AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb(Math.Max(Volume, .0001f))); AudioServer.SetBusMute(0, Volume == 0); }
    public void SavePreferences()
    {
        GetNode<DisplaySettings>("/root/DisplaySettings").SavePreferences(); using var config = new ConfigFile(); config.Load(Preferences); config.SetValue("audio", "mode", SoundMode); config.SetValue("audio", "volume", Volume); config.SetValue("content", "packs", _assets.EnabledPacks); config.SetValue("xeno", "enhance_sprites", _assets.EnhanceSprites); var result = config.Save(Preferences); if (result != Error.Ok) GD.PushWarning("Could not save settings: " + result);
    }
}
