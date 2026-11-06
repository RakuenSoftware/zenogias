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
    public GDictionary State = new(), ActiveMovie = new(), FieldWorld = new(), NextField = new(), BattleRequest = new(), FieldInteractions = new(), EventFrameTimings = new();
    public HashSet<string> Presented = new();
    public GArray FieldCompletions = new();
    public readonly List<int> FieldInputEdges = new();
    public bool Paused, TitleConfirmConsumed, PresentationPrepared, FramePresentation, BackgroundEvents = true;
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
    internal static readonly GArray PersistentWorldRoots = new() { "actors", "character_stats", "party", "party_frame_mask", "available_party", "gold", "inventory", "inventory_slots", "mounted", "assigned_gears", "random_seed" };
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
        Failure = detail; Paused = true; GD.PushError(detail);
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
        CloseSaveSlots(); _loadedCheckpoint = new();
        FieldInputEdges.Clear(); FieldInteractions.Clear();
        if (Runtime != null && Runtime.ClockTask != null) { Runtime.ClockTask!.GetAwaiter().GetResult(); Runtime.AdvanceTicks(new(), background: true); }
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
        BattleRequest = request.Duplicate(true); FieldView = null; PresentationPrepared = false; State = new(); Presented = new(); FieldCompletions = new(); FieldInteractions.Clear(); FieldInputEdges.Clear(); Paused = true;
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
            BattleRequest = new(); _suspendedField = null; FieldInteractions.Clear(); FieldInputEdges.Clear(); Audio.PresentationHz = SceneTickHz;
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
        configuration["reference_roots"] = new GArray { new GArray { "actors", "character_stats", "battle_slots" } };
        Runtime = new WorldEventRuntime(program["catalog"].AsGodotArray(), program["actions"].AsGodotDictionary(), new(), 3, configuration);
        var owner = Runtime;
        owner.ClockReady += () => { if (ReferenceEquals(Runtime, owner) && owner.ClockTask != null) _PhysicsProcess(0); };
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
        // Import legacy disc stat records into one entity registry. Existing
        // live entities win over installed initial-value templates. Character
        // and battle-slot paths are views of these records, never HP copies.
        using var actorRegistry = world.GetValueOrDefault("actors", new GDictionary()).AsGodotDictionary();
        using var characterRecords = world.GetValueOrDefault("character_stats", new GDictionary()).AsGodotDictionary();
        foreach (var entry in characterRecords)
        {
            string id = entry.Key.AsString(); using var record = entry.Value.AsGodotDictionary();
            if (!record.ContainsKey("$ref") && !actorRegistry.ContainsKey(id)) actorRegistry[id] = record;
            if (record.ContainsKey("$ref") && !actorRegistry.ContainsKey(id)) { FieldFailed("Missing live entity record: " + id); return; }
            if (!record.ContainsKey("$ref"))
            {
                using var actor = actorRegistry[id].AsGodotDictionary();
                foreach (string equipmentKey in ActorEquipmentFields) if (!actor.ContainsKey(equipmentKey) && record.TryGetValue(equipmentKey, out var initialEquipment)) actor[equipmentKey] = initialEquipment;
            }
        }
        world["actors"] = actorRegistry;
        using var characterViews = new GDictionary();
        foreach (var entry in characterRecords) characterViews[entry.Key] = new GDictionary { ["$ref"] = new GArray { "actors", entry.Key.AsString() } };
        world["character_stats"] = characterViews;
        world["vars"].AsGodotDictionary()["2"] = FieldEntry;
        var initial = program.GetValueOrDefault("source", new GDictionary()).AsGodotDictionary().GetValueOrDefault("initial_progress");
        if (initial.VariantType != Variant.Type.Nil && initial.AsInt32() != world["vars"].AsGodotDictionary().GetValueOrDefault("0", 0).AsInt32()) { FieldFailed("The installed scene does not match the current story progress."); return; }
        SceneTickHz = program.GetValueOrDefault("presentation_hz", 60).AsInt32(); if (SceneTickHz is not (30 or 60)) { FieldFailed("Unsupported installed scene clock."); return; }
        SceneTickAccumulator = 0; FieldInteractions.Clear(); FieldInputEdges.Clear();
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
        string key = actor + (contact ? ".3" : ".2"); if (BackgroundEvents && FieldId >= 0) { FieldInteractions[key] = new GDictionary { ["actor"] = actor, ["contact"] = contact }; return; }
        if (Paused || Failure != "" || !State.GetValueOrDefault("world", new GDictionary()).AsGodotDictionary().GetValueOrDefault("requests", new GDictionary()).AsGodotDictionary().ContainsKey(key)) return;
        var world = State["world"].AsGodotDictionary(); var request = world["requests"].AsGodotDictionary()[key].AsGodotDictionary();
        if (request["requested"].AsInt32() != request["completed"].AsInt32() || !world["entities"].AsGodotDictionary()[actor].AsGodotDictionary()["enabled"].AsBool()) return;
        var result = Runtime!.Dispatch(State, "field.interact." + key); if (!result["ok"].AsBool()) { FieldFailed(result["error"].AsString()); return; }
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
        if (Runtime?.ClockTask != null)
        {
            Runtime.ClockTask.GetAwaiter().GetResult();
            using var completed = Runtime.AdvanceTicks(new(), background: true);
        }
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
        if (Paused || Failure != "" || State.Count == 0 || GetTree().Paused) return; SceneTickAccumulator += delta * SceneTickHz; var runtime = Runtime!; var metrics = runtime.Diagnostics; GDictionary result; long fieldStarted, eventsStarted; bool completedWorker = runtime.ClockTask != null;
        if (runtime.ClockTask != null)
        {
            // A worker may span two physics steps within the same rendered
            // frame. Once the next source deadline arrives, finish that job
            // before starting another tick instead of waiting for a render-
            // thread continuation and stretching game time at lower FPS.
            if (SceneTickAccumulator >= 1 - .000001) runtime.ClockTask.GetAwaiter().GetResult();
            result = runtime.AdvanceTicks(new(), background: true); if (result.GetValueOrDefault(TitleKey_pending, false).AsBool()) { result.Dispose(); return; }
            fieldStarted = EventFrameTimings.GetValueOrDefault(TitleKey_field, 0).AsInt64(); eventsStarted = EventFrameTimings.GetValueOrDefault(TitleKey_events, 0).AsInt64();
        }
        else
        {
            if (SceneTickAccumulator < 1 - .000001) return; SceneTickAccumulator -= 1; fieldStarted = metrics.Count > 0 ? (long)Time.GetTicksUsec() : 0; var operations = new GArray();
            int buttons = (Input.IsActionPressed("ui_accept") ? 0x20 : 0) | (Input.IsActionPressed("ui_cancel") ? 0x40 : 0) | (Input.IsActionPressed("field_jump") ? 0x80 : 0) | (BattleRequest.Count > 0 && Input.IsActionPressed("battle_medium") ? 0x10 : 0) | (Input.IsActionPressed("ui_up") ? 0x1000 : 0) | (Input.IsActionPressed("ui_right") ? 0x2000 : 0) | (Input.IsActionPressed("ui_down") ? 0x4000 : 0) | (Input.IsActionPressed("ui_left") ? 0x8000 : 0);
            if (IsInstanceValid(FieldView))
            {
                Audio.AdvancePresentation(); if (PresentationPrepared) PresentationPrepared = false; else FieldView!.Field.AdvancePresentation(); FieldView!.Visible = true;
                var completed = FieldCompletions.Duplicate(true); FieldCompletions.Clear(); foreach (var value in completed) { var completion = value.AsGodotDictionary(); operations.Add(new GDictionary { [TitleKey_complete] = completion[TitleKey_id], [TitleKey_facts] = completion[TitleKey_facts], [TitleKey_additional_presented] = completion.GetValueOrDefault(TitleKey_additional_presented, new GArray()) }); }
                var positions = new GDictionary(); using var positionWorldValue = State[TitleKey_world]; using var positionWorld = positionWorldValue.AsGodotDictionary(); using var positionEntities = positionWorld[TitleKey_entities].AsGodotDictionary(); foreach (var actor in positionEntities.Keys)
                {
                    if (!FieldView.Field.Actors.TryGetValue(actor.AsString(), out var node)) { FieldFailed("Missing field actor " + actor); return; }
                    var point = node.Position; positions[actor] = new GDictionary { [TitleKey_x] = point.X, [TitleKey_y] = point.Y, [TitleKey_z] = point.Z };
                }
                var tickFacts = new GDictionary { [TitleKey_positions] = positions, [TitleKey_actor_tick] = FieldView.Field.ActorPresentationTick };
                if (BattleRequest.Count > 0 && runtime.Actions.ContainsKey(TitleKey_battle_frames))
                {
                    var extents = new GDictionary(); var heights = new GDictionary(); var scales = new GDictionary(); using var slots = positionWorld[TitleKey_battle_slots].AsGodotDictionary();
                    foreach (var slot in slots.Keys)
                    {
                        using var combatant = WorldRules.At(positionWorld, new() { "battle_slots", slot.AsString() }).AsGodotDictionary();
                        string pose = slot.AsString(); Variant extent = combatant[TitleKey_frame_header_extent], height = combatant[TitleKey_frame_header_height];
                        while (combatant[TitleKey_filled].AsBool() && FieldView.Field.ActorAttachments.TryGetValue(pose, out var attachment)) pose = attachment[TitleKey_target].AsString();
                        if (combatant[TitleKey_filled].AsBool() && FieldView.Field.Actors.TryGetValue(pose, out var body) && body.GetNodeOrNull<AnimatedSprite3D>("Sprite") is { } sprite && FieldView.Field.CharacterDefinitions.TryGetValue(pose, out var definition))
                        {
                            using var animations = definition[TitleKey_animations].AsGodotDictionary(); using var sequence = animations.GetValueOrDefault(sprite.Animation.ToString(), new GArray()).AsGodotArray();
                            if (sprite.Frame < sequence.Count)
                            {
                                using var sample = sequence[sprite.Frame].AsGodotDictionary(); using var frames = definition[TitleKey_frames].AsGodotDictionary(); using var frame = frames[sample[TitleKey_frame]].AsGodotDictionary();
                                if (frame.TryGetValue(TitleKey_source_extent, out var authoredExtent)) extent = authoredExtent;
                                if (frame.TryGetValue(TitleKey_source_height, out var authoredHeight)) height = authoredHeight;
                            }
                        }
                        extents[slot] = extent; heights[slot] = height; scales[slot] = combatant[TitleKey_source_scale];
                    }
                    tickFacts[TitleKey_frame_extents] = extents; tickFacts[TitleKey_frame_heights] = heights; tickFacts[TitleKey_frame_scales] = scales;
                }
                if (runtime.Actions.ContainsKey(TitleKey_field_encounter_input))
                {
                    var dialogues = new GDictionary(); foreach (string actor in FieldView.Field.Dialogues.Keys) dialogues[actor] = true;
                    tickFacts[TitleKey_buttons] = buttons; tickFacts[TitleKey_controlled_actor] = FieldView.Field.PlayerId; tickFacts[TitleKey_dialogues] = dialogues;
                }
                operations.Add(new GDictionary { [TitleKey_action] = BattleRequest.Count == 0 ? "field.tick" : "battle.tick", [TitleKey_facts] = tickFacts });
            }
            using var inputWorldValue = State[TitleKey_world]; using var world = inputWorldValue.AsGodotDictionary(); int previous = world[TitleKey_input].AsGodotDictionary()[TitleKey_buttons].AsInt32();
            foreach (int edge in FieldInputEdges) { if (edge != previous) operations.Add(new GDictionary { [TitleKey_action] = "input.buttons", [TitleKey_facts] = new GDictionary { [TitleKey_buttons] = edge } }); previous = edge; }
            FieldInputEdges.Clear();
            if (previous != buttons) operations.Add(new GDictionary { [TitleKey_action] = "input.buttons", [TitleKey_facts] = new GDictionary { [TitleKey_buttons] = buttons } });
            foreach (var pair in FieldInteractions)
            {
                var interaction = pair.Value.AsGodotDictionary(); var request = world.GetValueOrDefault(TitleKey_requests, new GDictionary()).AsGodotDictionary().GetValueOrDefault(pair.Key, new GDictionary()).AsGodotDictionary();
                if (request.Count > 0 && request[TitleKey_requested].AsInt32() == request[TitleKey_completed].AsInt32() && world[TitleKey_entities].AsGodotDictionary().GetValueOrDefault(interaction[TitleKey_actor], new GDictionary()).AsGodotDictionary().GetValueOrDefault(TitleKey_enabled, false).AsBool()) operations.Add(new GDictionary { [TitleKey_action] = "field.interact." + pair.Key.AsString() });
            }
            FieldInteractions.Clear(); eventsStarted = metrics.Count > 0 ? (long)Time.GetTicksUsec() : 0; EventFrameTimings = new() { [TitleKey_field] = fieldStarted, [TitleKey_events] = eventsStarted }; result = runtime.AdvanceTicks(State, before: operations, background: BackgroundEvents && FieldId >= 0, copyOnWorker: true, validatedInput: true); if (result.GetValueOrDefault(TitleKey_pending, false).AsBool()) { result.Dispose(); return; }
        }
        if (!result[TitleKey_ok].AsBool()) { FieldFailed(result[TitleKey_error].AsString()); result.Dispose(); return; }
        using var resultStateValue = result[TitleKey_state]; var previousState = State; State = runtime.CurrentState!; previousState.Dispose(); result.Dispose();
        if (IsInstanceValid(FieldView)) { using var updatedWorldValue = State[TitleKey_world]; using var updatedWorld = updatedWorldValue.AsGodotDictionary(); using var updatedEntities = updatedWorld[TitleKey_entities].AsGodotDictionary(); foreach (var pair in updatedEntities) { using var entity = pair.Value.AsGodotDictionary(); FieldView!.Field.Actors[pair.Key.AsString()].SetMeta("event_enabled", entity[TitleKey_enabled].AsBool()); } }
        long presentationStarted = metrics.Count > 0 ? (long)Time.GetTicksUsec() : 0; FramePresentation = true; PresentCommands(); FramePresentation = false;
        if (metrics.Count > 0)
        {
            metrics[TitleKey_adapter_samples] = metrics.GetValueOrDefault(TitleKey_adapter_samples, 0).AsInt64() + 1; metrics[TitleKey_adapter_field_usec] = metrics.GetValueOrDefault(TitleKey_adapter_field_usec, 0).AsInt64() + eventsStarted - fieldStarted;
            metrics[TitleKey_adapter_event_usec] = metrics.GetValueOrDefault(TitleKey_adapter_event_usec, 0).AsInt64() + (BackgroundEvents && FieldId >= 0 ? runtime.ClockJobUsec : presentationStarted - eventsStarted); metrics[TitleKey_adapter_present_usec] = metrics.GetValueOrDefault(TitleKey_adapter_present_usec, 0).AsInt64() + (long)Time.GetTicksUsec() - presentationStarted;
        }
        if (GetTree().CurrentScene is TitleScreen title) title.SetMenuVisible(MenuCommand().Count > 0);
        // A completed worker may land exactly on the next source deadline.
        // Start that due tick now, rather than adding another display interval.
        // The nested call starts one worker and returns pending immediately.
        if (completedWorker && BackgroundEvents && FieldId >= 0 && Runtime!.ClockTask == null && !Paused && Failure == "" && SceneTickAccumulator >= 1 - .000001) _PhysicsProcess(0);
    }
    public override void _Input(InputEvent @event)
    {
        if (IsInstanceValid(Shop) && Shop.IsOpen) return;
        int button = @event.IsAction("ui_accept") ? 0x20 : BattleRequest.Count == 0 ? 0 : @event.IsAction("ui_cancel") ? 0x40 : @event.IsAction("field_jump") ? 0x80 : @event.IsAction("battle_medium") ? 0x10 : @event.IsAction("ui_up") ? 0x1000 : @event.IsAction("ui_right") ? 0x2000 : @event.IsAction("ui_down") ? 0x4000 : @event.IsAction("ui_left") ? 0x8000 : 0;
        if (Failure != "" || button == 0 || State.Count == 0) return;
        int held = FieldInputEdges.Count > 0 ? FieldInputEdges[^1] : State["world"].AsGodotDictionary()["input"].AsGodotDictionary()["buttons"].AsInt32();
        if (BackgroundEvents && FieldId >= 0) { FieldInputEdges.Add(@event.IsPressed() ? held | button : held & ~button); return; }
        using var result = Runtime!.Dispatch(State, "input.buttons", new() { ["buttons"] = @event.IsPressed() ? held | button : held & ~button });
        if (!result["ok"].AsBool()) { Failure = result["error"].AsString(); GD.PushError(Failure); return; }
        var previousState = State; State = Runtime!.CurrentState!; previousState.Dispose();
        if (FieldId < 0 && !Paused && ActiveMovie.Count == 0 && @event.IsPressed() && MenuCommand().Count == 0) { TitleConfirmConsumed = true; GetViewport().SetInputAsHandled(); }
        else if (TitleConfirmConsumed) { GetViewport().SetInputAsHandled(); if (!@event.IsPressed()) TitleConfirmConsumed = false; }
    }
    public GDictionary MenuCommand() { foreach (var value in State.GetValueOrDefault("outbox", new GArray()).AsGodotArray()) { var command = value.AsGodotDictionary(); if (command["type"].AsString() == "menu.open") return command; } return new(); }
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
    public void PresentCommands()
    {
        var acknowledged = new GArray(); var handoffs = new List<string>(); var requestedBattle = new GDictionary(); string requestedShop = "";
        if (IsInstanceValid(FieldView))
        {
            using var cancellationWorldValue = State[TitleKey_world]; using var cancellationWorld = cancellationWorldValue.AsGodotDictionary();
            if (cancellationWorld.TryGetValue(TitleKey__event_cancelled, out var cancelledValue)) using (cancelledValue) using (var cancellations = cancelledValue.AsGodotDictionary())
            foreach (var cancelled in cancellations.Keys)
            {
                string cancelledId = cancelled.AsString();
                if (Presented.Contains(cancelledId))
                {
                    using var cancellation = new GDictionary { [TitleKey_type] = "presentation.cancel_wait", [TitleKey_args] = new GDictionary { [TitleKey_command_id] = cancelledId } };
                    FieldView!.Field.PresentCommand(cancellation); Audio.PresentCommand(cancellation);
                }
                bool queued = false; foreach (var receipt in FieldCompletions) if (receipt.AsGodotDictionary()[TitleKey_id].AsString() == cancelledId) { queued = true; break; }
                if (!queued) FieldCompletions.Add(new GDictionary { [TitleKey_id] = cancelledId, [TitleKey_facts] = new GDictionary() });
                Presented.Remove(cancelledId);
            }
        }
        using var outboxValue = State[TitleKey_outbox]; using var liveOutbox = outboxValue.AsGodotArray(); using var snapshot = liveOutbox.Duplicate(true);
        foreach (var record in new Godot.Collections.Array<GDictionary>(snapshot))
        {
            using var command = record; var text = new Godot.Collections.Dictionary<Variant, string>(command); string id = text[TitleKey_id], type = text[TitleKey_type]; if (Presented.Contains(id) || type == "wait") continue; Presented.Add(id); using var argumentsValue = command[TitleKey_args]; using var args = argumentsValue.AsGodotDictionary(); bool blocking = command[TitleKey_await].AsBool();
            var diagnostics = Runtime!.Diagnostics; long commandStarted = diagnostics.Count > 0 ? (long)Time.GetTicksUsec() : 0;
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
            if (diagnostics.Count > 0)
            {
                if (!diagnostics.ContainsKey(TitleKey_adapter_command_usec)) diagnostics[TitleKey_adapter_command_usec] = new GDictionary();
                var timings = diagnostics[TitleKey_adapter_command_usec].AsGodotDictionary(); timings[type] = timings.GetValueOrDefault(type, 0).AsInt64() + (long)Time.GetTicksUsec() - commandStarted;
            }
            if (!blocking) acknowledged.Add(id);
        }
        if (acknowledged.Count > 0)
        {
            var additional = acknowledged.Slice(1);
            if (FramePresentation && IsInstanceValid(FieldView) && ActiveMovie.Count == 0 && NextField.Count == 0 && requestedBattle.Count == 0 && handoffs.Count == 0) FieldCompletions.Add(new GDictionary { [TitleKey_id] = acknowledged[0], [TitleKey_facts] = new GDictionary(), [TitleKey_additional_presented] = additional });
            else { using var result = Runtime!.CompleteCommand(State, acknowledged[0].AsString(), new(), additional); if (!result[TitleKey_ok].AsBool()) { FieldFailed(result[TitleKey_error].AsString()); return; } var previous = State; State = Runtime!.CurrentState!; previous.Dispose(); }
        }
        foreach (string id in handoffs) { using var result = Runtime!.CompleteCommand(State, id); if (!result[TitleKey_ok].AsBool()) { FieldFailed(result[TitleKey_error].AsString()); return; } var previous = State; State = Runtime!.CurrentState!; previous.Dispose(); }
        if (requestedBattle.Count > 0) { StartBattle(requestedBattle); return; }
        if (NextField.Count > 0) { var destination = NextField.Duplicate(true); NextField.Clear(); if (destination.GetValueOrDefault(TitleKey_new_game, false).AsBool()) State.Clear(); ChangeField(destination[TitleKey_field].AsInt32(), destination.GetValueOrDefault(TitleKey_entry, 0).AsInt32()); return; }
        var pending = new HashSet<string>(); using var pendingOutbox = new Godot.Collections.Dictionary<Variant, GArray>(State)[TitleKey_outbox];
        foreach (var record in new Godot.Collections.Array<GDictionary>(pendingOutbox)) { using var command = record; string id = new Godot.Collections.Dictionary<Variant, string>(command)[TitleKey_id]; if (Presented.Contains(id)) pending.Add(id); }
        Presented = pending;
        if (requestedShop != "" && Shop.Open(requestedShop) != Error.Ok) FieldFailed("Cannot open installed merchant session.");
    }
    public void ApplyAudio() { SoundWidth.PanPullout = new[] { 1f, 1.5f, 0f }[SoundMode]; AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb(Math.Max(Volume, .0001f))); AudioServer.SetBusMute(0, Volume == 0); }
    public void SavePreferences()
    {
        GetNode<DisplaySettings>("/root/DisplaySettings").SavePreferences(); using var config = new ConfigFile(); config.Load(Preferences); config.SetValue("audio", "mode", SoundMode); config.SetValue("audio", "volume", Volume); config.SetValue("content", "packs", _assets.EnabledPacks); config.SetValue("xeno", "enhance_sprites", _assets.EnhanceSprites); var result = config.Save(Preferences); if (result != Error.Ok) GD.PushWarning("Could not save settings: " + result);
    }
}
