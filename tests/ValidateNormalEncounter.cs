using Godot;
using System;
using System.IO;
using Wol.Engine;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;
namespace Xeno.Tests;

/// <summary>Run an installed original encounter through native turns without playback receipts or stat changes.</summary>
public partial class ValidateNormalEncounter : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            string fixturePath = "", capture = ""; bool profile = false, interactive = false, realtime = false, tickProfile = false, pacingOnly = false;
            foreach (string arg in OS.GetCmdlineUserArgs()) { if (arg.StartsWith("--fixture=")) fixturePath = arg[10..]; if (arg.StartsWith("--capture=")) capture = arg[10..]; if (arg == "--profile") profile = true; if (arg == "--pacing") { profile = true; pacingOnly = true; } if (arg == "--interactive") interactive = true; if (arg == "--realtime") realtime = true; if (arg == "--tick-profile") { tickProfile = true; profile = true; } }
            using var fixture = Json.ParseString(Godot.FileAccess.GetFileAsString(fixturePath)).AsGodotDictionary();
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string folder = Path.GetDirectoryName(fixturePath)!;
            bool resume = fixture.ContainsKey("resume_assets_root"), escapeTest = fixture.GetValueOrDefault("escape", false).AsBool(), defeatTest = fixture.GetValueOrDefault("defeat", false).AsBool();
            if (resume) { assets.RootPath = fixture["resume_assets_root"].AsString().TrimEnd('/') + "/"; assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure); }
            foreach (var record in fixture["assets"].AsGodotDictionary()) assets.ResolvedAssets[record.Key] = Path.Combine(folder, record.Value.AsGodotDictionary()["file"].AsString());
            string eventKey = $"battle.15.{fixture["battle"].AsInt32()}.cinematic";
            using (var descriptor = Json.ParseString(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets[eventKey].AsString())).AsGodotDictionary())
            {
                if (descriptor.ContainsKey("catalog_assets"))
                {
                    var references = descriptor["catalog_assets"].AsGodotArray();
                    if (descriptor["catalog"].AsGodotArray().Count != 0 || references.Count == 0) throw new InvalidOperationException("Formation retained an independent native catalog.");
                    string reference = references[0].AsString(), source = assets.ResolvedAssets[reference].AsString();
                    assets.ResolvedAssets.Remove(reference);
                    using (var missing = assets.EventContent(eventKey)) if (missing.Count != 0) throw new InvalidOperationException("Missing shared native definition silently dropped a flow.");
                    string malformed = Path.Combine(folder, "invalid-library-definition.json"); System.IO.File.WriteAllText(malformed, "{\"id\":\"invalid\",\"nodes\":[]}"); assets.ResolvedAssets[reference] = malformed;
                    using (var invalid = assets.EventContent(eventKey)) if (invalid.Count != 0) throw new InvalidOperationException("Malformed shared native definition entered the runtime.");
                    assets.ResolvedAssets[reference] = source;
                    GD.Print($"XENO_SHARED_EVENT_LOADING_PASS referenced_flows={references.Count} missing_rejected=1 malformed_rejected=1 native_executor=1");
                }
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.Paused = true;
            var scenes = GetNode<SceneManager>("/root/SceneManager");
            if (defeatTest)
            {
                assets.EventProgram = Json.ParseString(Godot.FileAccess.GetFileAsString(fixture["title_program"].AsString())).AsGodotDictionary();
                loop.Paused = false; loop.Start(); bool openingSeen = false, primerDone = false; int logos = 0;
                for (int tick = 0; tick < 2400; tick++)
                {
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (!scenes.IsTransitioning && GetTree().CurrentScene is MovieView movie && loop.ActiveMovie.Count > 0 && !movie.Leaving)
                    {
                        string asset = loop.ActiveMovie["args"].AsGodotDictionary()["asset"].AsString();
                        GD.Print($"XENO_TITLE_PRIMER_MOVIE asset={asset} tick={tick} menu={loop.MenuCommand().Count} next_extra={loop.State["world"].AsGodotDictionary()["extra_amv_next"]}");
                        if (asset == "boot_movie") logos++; else if (asset == "opening_movie") openingSeen = true; else throw new InvalidOperationException("First title attraction did not play Eldridge: " + asset + "");
                        using var confirm = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true }; movie._UnhandledInput(confirm);
                    }
                    if (openingSeen && !scenes.IsTransitioning && GetTree().CurrentScene is TitleScreen && loop.ActiveMovie.Count == 0 && loop.MenuCommand().Count == 0)
                    {
                        using var confirm = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true }; Input.ActionPress("ui_accept"); loop._Input(confirm); loop._PhysicsProcess(1d / 30); Input.ActionRelease("ui_accept"); confirm.Pressed = false; loop._Input(confirm); loop.PresentCommands();
                    }
                    if (openingSeen && !scenes.IsTransitioning && GetTree().CurrentScene is TitleScreen && loop.ActiveMovie.Count == 0 && loop.MenuCommand().Count > 0) { primerDone = true; break; }
                    loop._PhysicsProcess(1d / 30); if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (!primerDone || logos != 1 || !loop.State["world"].AsGodotDictionary()["extra_amv_next"].AsBool()) throw new InvalidOperationException("Could not establish the real title movie rotation before gameplay.");
                GD.Print("XENO_DEFEAT_TITLE_PRIMER_PASS logos=1 eldridge=1 keyboard_skip=1 next_stars=1");
            }
            FieldView? retained = null; Wol.Engine.Events.WorldEventRuntime? retainedRuntime = null; Vector3 retainedPosition = default, retainedEye = default; int retainedTick = 0;
            loop.FieldId = 15; loop.FieldEntry = 0; loop.State = new() { ["world"] = new GDictionary { ["party"] = fixture["party"].AsGodotArray().Duplicate(true), ["vars"] = new GDictionary { ["0"] = resume ? 9 : 0 } } };
            foreach (var entry in fixture.GetValueOrDefault("campaign", new GDictionary()).AsGodotDictionary()) loop.State["world"].AsGodotDictionary()[entry.Key] = entry.Value;
            if (resume)
            {
                using var parent = Json.ParseString(Godot.FileAccess.GetFileAsString(fixture["resume_program"].AsString())).AsGodotDictionary();
                using var flow = fixture["resume_handoff"].AsGodotDictionary().Duplicate(true);
                flow["when"] = new GDictionary { ["path"] = new GArray { "test_encounter_requested" }, ["value"] = true };
                flow["on_end"] = new GArray { new GDictionary { ["op"] = "set", ["path"] = new GArray { "test_encounter_completed" }, ["value"] = true } };
                parent["catalog"].AsGodotArray().Add(flow); using var parentWorld = parent["world"].AsGodotDictionary();
                parentWorld["test_encounter_requested"] = false; parentWorld["test_encounter_completed"] = false;
                parent["actions"].AsGodotDictionary()["test.encounter"] = new GDictionary { ["effects"] = new GArray { new GDictionary { ["op"] = "set", ["path"] = new GArray { "test_encounter_requested" }, ["value"] = true } } };
                string parentPath = Path.Combine(folder, "resume-source.json"); System.IO.File.WriteAllText(parentPath, Json.Stringify(parent)); assets.ResolvedAssets["field.15.events.9"] = parentPath;
                loop.ChangeField(15, 0);
                for (int tick = 0; tick < 900; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused) loop.FieldView!.Field._PhysicsProcess(1d / 30);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused && loop.FieldView!.Field.ControlEnabled && loop.State["world"].AsGodotDictionary().GetValueOrDefault("_event_clock", 0).AsInt64() >= 181) break;
                }
                retained = loop.FieldView ?? throw new InvalidOperationException("Original mountain field did not load."); retainedRuntime = loop.Runtime!;
                if (!retained.Field.ControlEnabled) throw new InvalidOperationException("Original mountain field did not become playable.");
                if (loop.State["world"].AsGodotDictionary().GetValueOrDefault("_event_clock", 0).AsInt64() < 181) throw new InvalidOperationException("Mountain fixture did not advance its required source ticks.");
                if (profile) GD.Print($"XENO_ENCOUNTER_PARENT_ENTRY event_clock={loop.State["world"].AsGodotDictionary()["_event_clock"]} actor_tick={retained.Field.ActorPresentationTick} rng={loop.State["world"].AsGodotDictionary()["random_seed"]}");
                retainedPosition = retained.Field.Actors[retained.Field.PlayerId].Position; retainedEye = retained.Field.CameraEye; retainedTick = retained.Field.ActorPresentationTick;
                using var start = retainedRuntime.Dispatch(loop.State, "test.encounter"); if (!start["ok"].AsBool()) throw new InvalidOperationException(start["error"].AsString()); loop.State = retainedRuntime.CurrentState!; loop.PresentCommands();
            }
            else loop.StartBattle(new() { ["asset"] = fixture["battle"], ["return_field"] = 15, ["entry"] = 0 });
            for (int frame = 0; frame < 1000 && (loop.FieldView == null || loop.Paused || scenes.IsTransitioning || GetTree().Paused); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
            var view = loop.FieldView ?? throw new InvalidOperationException("Installed encounter did not load."); view.Field.SetPhysicsProcess(false);
            if (resume && (view == retained || retained!.IsInsideTree() || retainedRuntime!.CurrentState!["world"].AsGodotDictionary().ContainsKey("actors") || retainedRuntime.CurrentState["world"].AsGodotDictionary().ContainsKey("party"))) throw new InvalidOperationException("Encounter did not suspend the field and transfer entity ownership.");
            if (interactive)
            {
                view.Field.SetPhysicsProcess(true); if (retained != null) retained.Field.SetPhysicsProcess(true); loop.SetPhysicsProcess(true);
                GD.Print("XENO_INTERACTIVE_COMBAT_READY native_controls=1 automatic_test_driver=0 retained_field_return=" + resume);
                return;
            }
            if (realtime && DisplayServer.GetName() != "headless" && !RenderingServer.IsOnRenderThread()) throw new InvalidOperationException("Combat verification requires the main-thread renderer.");
            if (profile) { if (!pacingOnly) loop.Runtime!.Diagnostics = new() { ["enabled"] = true }; loop.Runtime!.TransitionCounts = new(); loop.Runtime!.LifecyclePredicateCounts = new(); }
            var battleRuntime = loop.Runtime!;
            long battleStarted = (long)Time.GetTicksUsec(), battleAllocated = GC.GetAllocatedBytesForCurrentThread();
            var battleStartedUtc = DateTime.UtcNow;
            using var battleProcess = System.Diagnostics.Process.GetCurrentProcess(); battleProcess.Refresh(); long battleCpuStarted = battleProcess.TotalProcessorTime.Ticks;
            using var entered = loop.State["world"].AsGodotDictionary();
            using (var inventoryView = entered["battle"].AsGodotDictionary()["items"].AsGodotDictionary()["inventory"].AsGodotDictionary())
            {
                if (inventoryView["requested"].AsInt32() == 0 || inventoryView["completed"].AsInt32() != inventoryView["requested"].AsInt32()) throw new InvalidOperationException("Battle inventory did not finish its canonical entry build.");
                using var order = inventoryView["order"].AsGodotArray(); int count = 0;
                foreach (var identifier in entered["inventory_slots"].AsGodotDictionary()["0"].AsGodotArray())
                {
                    int id = identifier.AsInt32(); if (id < 1 || id > 48 || count == 48) continue;
                    if (order[count++].AsInt32() != id || entered["inventory"].AsGodotDictionary()[id.ToString()].AsInt32() < 1) throw new InvalidOperationException("Battle item view diverged from the canonical inventory order or quantity.");
                }
                if (count != inventoryView["count"].AsInt32()) throw new InvalidOperationException("Battle item view contains extra identities.");
            }
            for (int slot = 0; slot < 3; slot++)
            {
                using var entity = Wol.Engine.Events.WorldRules.At(entered, new() { "battle_slots", slot.ToString() }).AsGodotDictionary();
                if (slot >= fixture["party"].AsGodotArray().Count) { if (entity["filled"].AsBool()) throw new InvalidOperationException("Absent party member occupied an encounter slot."); continue; }
                int member = fixture["party"].AsGodotArray()[slot].AsInt32();
                if (entity["character"].AsInt32() != member) throw new InvalidOperationException("Slot retained an installed character instead of the live roster member.");
                int remembered = entity["current_target"].AsInt32();
                if (remembered < 3 || remembered > 10 || !Wol.Engine.Events.WorldRules.At(entered, new() { "battle_slots", remembered.ToString(), "filled" }).AsBool()) throw new InvalidOperationException("Entry left the canonical remembered target uninitialized.");
                using var reference = entered["battle_slots"].AsGodotDictionary()[slot.ToString()].AsGodotDictionary();
                if (!reference.ContainsKey("$ref") || !reference["$ref"].AsGodotArray().RecursiveEqual(new GArray { "roster", "active", member.ToString() })) throw new InvalidOperationException("Battle slot owns a stat copy instead of an entity reference.");
                var definition = view.Field.CharacterDefinitions[slot.ToString()]; using var frames = definition["frames"].AsGodotDictionary();
                string artwork = ""; foreach (var frame in frames.Values) { artwork = frame.AsGodotDictionary()["asset"].AsString(); break; }
                if (!artwork.Contains(member == 0 ? "battle-fei" : "battle-citan", StringComparison.Ordinal)) throw new InvalidOperationException("Presentation ignored the live character definition.");
            }
            scenes.RestorePresentationPoses();
            foreach (var entry in entered["battle_slots"].AsGodotDictionary())
            {
                using var combatant = Wol.Engine.Events.WorldRules.At(entered, new() { "battle_slots", entry.Key }).AsGodotDictionary(); if (!combatant["filled"].AsBool()) continue;
                var body = view.Field.Actors[entry.Key.AsString()]; using var surface = view.Field.SurfacePosition(body.Position, -1, view.Field.WalkmeshLayers[0].AsGodotDictionary());
                if (!surface["ok"].AsBool() || !body.Position.IsEqualApprox(surface["position"].AsVector3())) throw new InvalidOperationException("Combatant began beneath its original terrain: " + entry.Key);
            }
            loop._PhysicsProcess(1d / 60);
            if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
            int initialTarget = Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "selected_target" }).AsInt32();
            string initialTargetId = initialTarget.ToString(), initialMarkerId = (9000 + initialTarget).ToString();
            scenes.RestorePresentationPoses();
            using (var markerWorld = loop.State["world"].AsGodotDictionary())
            {
                using var markerState = Wol.Engine.Events.WorldRules.At(markerWorld, new() { "battle", "target_markers", "slots", initialTargetId }).AsGodotDictionary();
                var markerNode = view.Field.Actors[initialMarkerId]; var targetPoint = view.Field.Actors[initialTargetId].Position;
                int sourceHeight = Wol.Engine.Events.WorldRules.At(markerWorld, new() { "battle_frames", initialTargetId, "frame_height" }).AsInt32();
                if (sourceHeight <= 0 || !Mathf.IsEqualApprox(markerState["offset"].AsSingle(), (sourceHeight + 32) / 64f)) throw new InvalidOperationException("Menu marker captured dimensions before the first source frame was available.");
                var expectedPoint = new Vector3(Mathf.Floor(targetPoint.X * 64) / 64, Mathf.Ceil(targetPoint.Y * 64) / 64 + markerState["offset"].AsSingle(), Mathf.Floor(targetPoint.Z * 64) / 64);
                if (!markerNode.Visible || !markerNode.Position.IsEqualApprox(expectedPoint) || !markerNode.GetChild<MeshInstance3D>(0).Basis.IsEqualApprox(new Basis(Vector3.Up, markerState["angle"].AsSingle()))) throw new InvalidOperationException("Native marker attachment or initial rotation differs from its source update.");
                var tint = ((ShaderMaterial)view.Field.Actors[initialTargetId].GetNode<AnimatedSprite3D>("Sprite").MaterialOverride).GetShaderParameter("tint").AsColor();
                if (!Mathf.IsEqualApprox(tint.R, markerState["color"].AsSingle()) || tint.R != tint.G || tint.G != tint.B) throw new InvalidOperationException("Native marker did not apply the original highlight to its target.");
            }
            if (capture != "" && DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var markerImage = GetViewport().GetTexture().GetImage(); markerImage.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) markerImage.LinearToSrgb(); markerImage.SavePng(System.IO.Path.ChangeExtension(capture, ".marker.png"));
            }
            GD.Print("XENO_NATIVE_TARGET_MARKER_PASS owned_mesh=1 native_flows=1 menu_owned=1 captured_height=1 quantized_attachment=1 rotation=1 target_highlight=1");
            var initialHp = new System.Collections.Generic.Dictionary<int, int>();
            for (int slot = 0; slot < fixture["party"].AsGodotArray().Count; slot++) initialHp[slot] = Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle_slots", slot.ToString(), "hp" }).AsInt32();
            var enemyAttacks = new System.Collections.Generic.HashSet<int>();
            int enemyTurns = 0, previousEnemyTurn = -1, ticks = 0; bool sawDistinctHeight = false; bool fought = false; bool damaged = false, captured = false, won = false, escaped = false, defeated = false;
            bool exerciseTargeting = fixture["battle"].AsInt32() == 5 && !defeatTest && !escapeTest, targetInputSent = false, targetInputVerified = false; int targetingFrom = -1, targetingAp = 0, targetingPlayerRequests = 0;
            if (profile) foreach (string slot in new[] { "0", "3" })
            {
                using var combatant = Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle_slots", slot }).AsGodotDictionary();
                using var timerState = new GDictionary();
                foreach (string name in new[] { "agility", "readiness", "readiness_saved", "readiness_ready", "readiness_half", "status7c", "status80", "status84", "status86", "mounted" }) timerState[name] = combatant[name];
                GD.Print($"XENO_ENCOUNTER_TIMER_ENTRY slot={slot} state={Json.Stringify(timerState)}");
            }
            if (profile) foreach (var actor in view.Field.Actors)
                if (actor.Value.GetNodeOrNull<AnimatedSprite3D>("Sprite") is { Visible: true } drawing)
                {
                    view.Field.ActorHeadings.TryGetValue(actor.Key, out float heading);
                    GD.Print($"XENO_BATTLE_DRAWING_FACING actor={actor.Key} heading={heading} mirror_override={view.Field.ActorSpriteMirrors.ContainsKey(actor.Key)} mirror={drawing.GetMeta("direction_mirror", false)} position={drawing.GlobalPosition}");
                }
            var initialMenuPosition = view.Field.Actors["0"].Position;
            bool selectionCancelChecked = false, selectedWithoutSpendingAp = false;
            string previousTrace = ""; var updateUsec = new System.Collections.Generic.List<long>(); var renderUsec = new System.Collections.Generic.List<long>();
            if (profile) view.Field.CpuTimings = new();
            long physicsAllocated = 0, eventAllocated = 0, inputAllocated = 0, presentationAllocated = 0;
            long lastRender = 0, lastUpdate = 0, lastDrawPipelines = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsDraw); int lastRenderCollections = GC.CollectionCount(0); string renderPhase = "setup";
            Action? frameRecorded = null;
            if (pacingOnly && DisplayServer.GetName() != "headless")
            {
                frameRecorded = () =>
                {
                    long now = (long)Time.GetTicksUsec(), pipelines = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsDraw); int collections = GC.CollectionCount(0);
                    if (lastRender != 0)
                    {
                        long interval = now - lastRender; renderUsec.Add(interval);
                        if (tickProfile && interval > 30000) GD.Print($"XENO_COMBAT_FRAME_GAP tick={ticks} usec={interval} last_update_usec={lastUpdate} phase={renderPhase} gc0={collections - lastRenderCollections} draw_pipelines={pipelines - lastDrawPipelines}");
                    }
                    lastRender = now; lastDrawPipelines = pipelines; lastRenderCollections = collections;
                };
                RenderingServer.FramePostDraw += frameRecorded;
            }
            for (; ticks < 12000; ticks++)
            {
                long tickStarted = (long)Time.GetTicksUsec(); int tickCollections = GC.CollectionCount(0); if (tickProfile) { battleRuntime.TransitionCounts!.Clear(); battleRuntime.LifecyclePredicateCounts!.Clear(); if (!pacingOnly) { battleRuntime.Diagnostics.Clear(); battleRuntime.Diagnostics["enabled"] = true; } }
                if (defeatTest && loop.FieldId < 0) { defeated = true; break; }
                using var world = loop.State["world"].AsGodotDictionary(); using var battle = world["battle"].AsGodotDictionary(); using var cycle = battle["cycle"].AsGodotDictionary();
                using var queue = battle["action_queue"].AsGodotDictionary(); using var controls = battle["controls"].AsGodotDictionary();
                foreach (var slot in initialHp.Keys)
                {
                    using var dimensions = Wol.Engine.Events.WorldRules.At(world, new() { "battle_frames", slot.ToString() }).AsGodotDictionary();
                    int rawHeight = dimensions["frame_header_height"].AsInt32(), rawExtent = dimensions["frame_header_extent"].AsInt32(), scale = dimensions["frame_extent_scale"].AsInt32();
                    if (rawHeight < 0 || rawHeight > 255 || dimensions["frame_height"].AsInt32() != rawHeight * scale / 4096) throw new InvalidOperationException("Live frame height lost its original fixed-point scale.");
                    sawDistinctHeight |= rawHeight > 0 && rawHeight != rawExtent;
                }
                if (ticks == 1)
                {
                    using var reportedPositions = world["battle_positions"].AsGodotDictionary(); using var slots = world["battle_slots"].AsGodotDictionary(); int combatantCount = 0;
                    foreach (var slot in slots.Keys)
                    {
                        using var combatant = Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", slot.AsString() }).AsGodotDictionary();
                        if (combatant["filled"].AsBool()) { combatantCount++; if (!reportedPositions.ContainsKey(slot)) throw new InvalidOperationException("Navigation lost a combatant position."); }
                    }
                    if (reportedPositions.Count != combatantCount) throw new InvalidOperationException("Combat copied pooled effect positions into navigation state.");
                    GD.Print($"XENO_BATTLE_POSITION_SCOPE_PASS combatants={combatantCount} pooled_effect_positions=0");
                }
                string phase = battle["phase"].AsString(); renderPhase = phase;
                if (profile)
                {
                    string trace = $"phase={phase} actor={battle["active_slot"]} menu={controls["menu"]} request={queue["sequence_requested"]} complete={queue["sequence_completed"]}";
                    if (trace != previousTrace) { previousTrace = trace; GD.Print($"XENO_ENCOUNTER_PHASE tick={ticks} actor_tick={view.Field.ActorPresentationTick} {trace} rng={world["random_seed"]} fei={view.Field.Actors["0"].Position} enemy={view.Field.Actors["3"].Position}"); }
                }

                if (phase is "player" or "enemy")
                {
                    using var expiration = battle["status_expiration"].AsGodotDictionary();
                    if (expiration["requested"].AsInt32() == 0 || expiration["completed"].AsInt32() != expiration["requested"].AsInt32() || expiration["target"].AsInt32() != battle["active_slot"].AsInt32()) throw new InvalidOperationException("Turn began before the active character's status expiration completed.");
                }
                foreach (var memberHp in initialHp) damaged |= Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", memberHp.Key.ToString(), "hp" }).AsInt32() < memberHp.Value;
                if (phase == "enemy" && Wol.Engine.Events.WorldRules.At(world, new() { "battle", "action_queue", "action" }).AsGodotDictionary().GetValueOrDefault("kind", "").AsString() == "attack")
                {
                    using var attack = Wol.Engine.Events.WorldRules.At(world, new() { "battle", "action_queue", "action" }).AsGodotDictionary();
                    if (attack.GetValueOrDefault("damage").VariantType != Variant.Type.Dictionary) throw new InvalidOperationException("Enemy attack has no prepared damage results.");
                    enemyAttacks.Add(queue["requested"].AsInt32());
                }
                fought |= phase == "player" && enemyAttacks.Count > 0 && damaged;

                if (phase == "enemy" && cycle["turn_requested"].AsInt32() != previousEnemyTurn) { previousEnemyTurn = cycle["turn_requested"].AsInt32(); enemyTurns++; }
                if (phase == "defeat" && !defeatTest) throw new InvalidOperationException("Party lost the encounter.");
                if (phase == "escaped")
                {
                    if (!escapeTest) throw new InvalidOperationException("Attack driver unexpectedly escaped.");
                    if (battle["escape"].AsGodotDictionary()["stage"].AsString() != "returning" || !battle["results"].AsGodotDictionary()["finalized"].AsBool()) throw new InvalidOperationException("Escape returned before resource finalization.");
                    escaped = true; break;
                }
                if (phase == "victory")
                {
                    if (!damaged || enemyAttacks.Count == 0 || enemyTurns == 0) throw new InvalidOperationException("Encounter never completed an original enemy attack.");
                    using var deaths = battle["deaths"].AsGodotDictionary();
                    if (queue["sequence_completed"].AsInt32() != queue["sequence_requested"].AsInt32() || deaths["requested"].AsInt32() != deaths["completed"].AsInt32() || world["presentation"].AsGodotDictionary()["effects_active"].AsInt32() != 0) throw new InvalidOperationException("Victory preceded playback/death completion.");
                    foreach (var slot in world["battle_slots"].AsGodotDictionary()) { using var entity = Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", slot.Key.AsString() }).AsGodotDictionary(); if (int.Parse(slot.Key.AsString()) >= 3 && entity["filled"].AsBool() && entity["hp"].AsInt32() != 0) throw new InvalidOperationException("Victory retained a living enemy."); }
                    foreach (var member in fixture["party"].AsGodotArray())
                    {
                        string character = member.AsInt32().ToString(); int slot = fixture["party"].AsGodotArray().IndexOf(member); using var stats = Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", slot.ToString() }).AsGodotDictionary(); using var campaign = Wol.Engine.Events.WorldRules.At(world, new() { "character_stats", character }).AsGodotDictionary();
                        if (stats["hp"].AsInt32() != campaign["hp"].AsInt32() || stats["ep"].AsInt32() != campaign["ep"].AsInt32()) throw new InvalidOperationException("Campaign HP/EP differ from native damage results.");
                    }
                    if (exerciseTargeting && !targetInputVerified) throw new InvalidOperationException("Three-enemy encounter did not exercise keyboard target selection.");
                    won = true; break;
                }
                if (phase == "player" && controls["ready"].AsBool() && queue["sequence_completed"].AsInt32() == queue["sequence_requested"].AsInt32())
                {
                    int menu = controls["menu"].AsInt32();
                    int expectedMask = battle["formation_committed"].AsBool() ? 0 : 1 << battle["selected_target"].AsInt32();
                    if (battle["target_markers"].AsGodotDictionary()["mask"].AsInt32() != expectedMask) throw new InvalidOperationException("Menu marker mask disagrees with the selected or committed target.");
                    foreach (var markerValue in view.Document["target_markers"].AsGodotArray())
                    {
                        string id = markerValue.AsGodotDictionary()["actor"].AsString(); int slot = int.Parse(id) - 9000;
                        if (view.Field.Actors[id].Visible != ((expectedMask & (1 << slot)) != 0)) throw new InvalidOperationException("Menu target marker visibility disagrees with its native mask.");
                    }

                    if (targetInputSent && !targetInputVerified)
                    {
                        using var navigation = battle["target_navigation"].AsGodotDictionary();
                        int selected = battle["selected_target"].AsInt32();
                        if (navigation["completed"].AsInt32() == 0 || navigation["completed"].AsInt32() != navigation["requested"].AsInt32() || selected == targetingFrom || battle["remaining_ap"].AsInt32() != targetingAp || battle["player_request"].AsInt32() != targetingPlayerRequests || cycle["turn_completed"].AsInt32() == cycle["turn_requested"].AsInt32() || controls["camera_actors"].AsGodotDictionary()["1"].AsInt32() != selected) throw new InvalidOperationException("Keyboard target movement changed combat resources or failed its native navigation/camera barrier.");
                        targetInputVerified = true; GD.Print($"XENO_NATIVE_TARGET_INPUT_PASS from={targetingFrom} to={selected} keyboard=1 ap_unchanged=1 no_attack=1 turn_open=1 camera=1");
                    }
                    if (escapeTest && menu == 9 && profile)
                    {
                        GD.Print($"XENO_ESCAPE_MENU seed={world["random_seed"]} actor_tick={view.Field.ActorPresentationTick} eye={view.Field.CameraEye} target={view.Field.CameraTarget}");
                        foreach (var entry in world["battle_slots"].AsGodotDictionary())
                        {
                            using var combatant = Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", entry.Key }).AsGodotDictionary(); if (!combatant["filled"].AsBool()) continue;
                            var body = view.Field.Actors[entry.Key.AsString()]; var sprite = body.GetNode<AnimatedSprite3D>("Sprite");
                            GD.Print($"XENO_ESCAPE_ACTOR id={entry.Key} position={body.Position} visible={sprite.IsVisibleInTree()} frame={sprite.Frame} animation={sprite.Animation} pixel_size={sprite.PixelSize} projected={view.Field.Camera.UnprojectPosition(body.GlobalPosition)} behind={view.Field.Camera.IsPositionBehind(body.GlobalPosition)}");
                        }
                    }
                    if ((escapeTest && menu == 9 || defeatTest && menu == 3) && !captured && capture != "" && DisplayServer.GetName() != "headless")
                    {
                        if (!view.Field.ScreenQuads.ContainsKey("battle.commands")) throw new InvalidOperationException("Encounter has no visible original command menu.");
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(capture); captured = true;
                    }
                    Key key = defeatTest ? (menu == 3 ? Key.Enter : Key.Left) : escapeTest ? (menu == 9 ? Key.Enter : Key.Left) : !fought && menu == 1 ? Key.Left : fought && menu == 5 && battle["remaining_ap"].AsInt32() < 3 ? battle["remaining_ap"].AsInt32() == 2 ? Key.Y : Key.X : Key.Enter;
                    bool cancelUnused = !defeatTest && !escapeTest && fought && menu == 5 && !selectionCancelChecked && !battle["formation_committed"].AsBool();
                    if (cancelUnused) key = Key.Escape;
                    else if (exerciseTargeting && fought && menu == 5 && !targetInputSent)
                    {
                        key = Key.Right; targetInputSent = true; targetingFrom = battle["selected_target"].AsInt32(); targetingAp = battle["remaining_ap"].AsInt32(); targetingPlayerRequests = battle["player_request"].AsInt32();
                    }
                    if ((defeatTest && menu is 1 or 3) || (escapeTest && menu is 1 or 3 or 9) || (!defeatTest && !escapeTest && ((!fought && menu is 1 or 3) || (fought && menu is 1 or 5))))
                    {
                        var positionBeforeInput = view.Field.Actors["0"].Position; int queueBeforeInput = queue["sequence_requested"].AsInt32(), apBeforeInput = battle["remaining_ap"].AsInt32();
                        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true }; loop._Input(input); input.Pressed = false; loop._Input(input);
                        bool previewSelection = (!defeatTest && !escapeTest && fought && menu == 1 && key == Key.Enter) || cancelUnused;
                        if (previewSelection)
                        {
                            loop.PresentCommands();
                            using var afterInput = loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary();
                            if (!view.Field.Actors["0"].Position.IsEqualApprox(cancelUnused ? initialMenuPosition : positionBeforeInput) || afterInput["action_queue"].AsGodotDictionary()["sequence_requested"].AsInt32() != queueBeforeInput + (cancelUnused ? 0 : 1) || afterInput["remaining_ap"].AsInt32() != apBeforeInput || afterInput["phase"].AsString() != "player") throw new InvalidOperationException("Selection preview or unused cancellation changed AP, turn ownership, or its expected position/queue boundary.");
                            if (cancelUnused) { if (afterInput["controls"].AsGodotDictionary()["menu"].AsInt32() != 1) throw new InvalidOperationException("Unused selection cancellation did not restore the command ring."); selectionCancelChecked = true; }
                            else selectedWithoutSpendingAp = true;
                        }

                        if (escapeTest && loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary()["phase"].AsString() == "escaped") continue;
                        if (!previewSelection) loop.PresentCommands();
                    }
                }
                long updateAllocated = GC.GetAllocatedBytesForCurrentThread(), updateStarted = (long)Time.GetTicksUsec(); loop._PhysicsProcess(1d / 60); physicsAllocated += GC.GetAllocatedBytesForCurrentThread() - updateAllocated; eventAllocated += battleRuntime.TickAllocatedBytes; inputAllocated += loop.TickInputAllocatedBytes; presentationAllocated += loop.TickPresentationAllocatedBytes; lastUpdate = (long)Time.GetTicksUsec() - updateStarted; updateUsec.Add(lastUpdate); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tickProfile && (long)Time.GetTicksUsec() - tickStarted > 15000)
                    GD.Print($"XENO_SLOW_COMBAT_TICK tick={ticks} usec={(long)Time.GetTicksUsec() - tickStarted} phase={phase} physics_usec={(long)Time.GetTicksUsec() - updateStarted} gc0={GC.CollectionCount(0) - tickCollections} flows={System.Text.Json.JsonSerializer.Serialize(System.Linq.Enumerable.Take(System.Linq.Enumerable.OrderByDescending(battleRuntime.TransitionCounts!, pair => pair.Value), 6))} predicates={System.Text.Json.JsonSerializer.Serialize(System.Linq.Enumerable.Take(System.Linq.Enumerable.OrderByDescending(battleRuntime.LifecyclePredicateCounts!, pair => pair.Value), 6))} diagnostics={Json.Stringify(battleRuntime.Diagnostics)}");
                if (!captured && capture != "" && damaged && phase == "resolving" && DisplayServer.GetName() != "headless")
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(capture); captured = true;
                }
                if (realtime) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                else if (ticks % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (frameRecorded != null) RenderingServer.FramePostDraw -= frameRecorded;
            if (!escapeTest && !defeatTest && (!selectionCancelChecked || !selectedWithoutSpendingAp)) throw new InvalidOperationException("Encounter did not exercise selection and unused cancellation before committing AP.");
            if (!escapeTest && !defeatTest) GD.Print("XENO_NATIVE_TARGET_HANDOFF_PASS preview_approach=1 cancel_restores_home=1 cancel_keeps_turn=1 menu_markers=1");
            if (!sawDistinctHeight) throw new InvalidOperationException("Encounter never sampled distinct source height and extent through its live frame adapter.");
            GD.Print("XENO_LIVE_FRAME_HEIGHT_PASS original_header_height=1 distinct_from_extent=1 native_fixed_point=1");
            if (!(defeatTest ? defeated : escapeTest ? escaped : won)) throw new InvalidOperationException("Installed encounter did not reach its requested outcome in " + ticks + " source ticks: " + Json.Stringify(loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary()["action_queue"]));
            if (profile)
            {
                updateUsec.Sort();
                GD.Print($"XENO_COMBAT_UPDATE_PACING realtime={realtime} samples={updateUsec.Count} physics_bytes_per_tick={physicsAllocated / updateUsec.Count} event_bytes_per_tick={eventAllocated / updateUsec.Count} adapter_input_bytes_per_tick={inputAllocated / updateUsec.Count} presentation_commands_bytes_per_tick={presentationAllocated / updateUsec.Count} field_bytes_per_tick={(view.Field.CpuTimings?.GetValueOrDefault("allocated_bytes") ?? 0) / updateUsec.Count} median_usec={updateUsec[updateUsec.Count / 2]} p95_usec={updateUsec[(int)(updateUsec.Count * .95)]} max_usec={updateUsec[^1]}");
                if (renderUsec.Count > 0) { renderUsec.Sort(); GD.Print($"XENO_COMBAT_RENDER_PACING frames={renderUsec.Count} median_usec={renderUsec[renderUsec.Count / 2]} p95_usec={renderUsec[(int)(renderUsec.Count * .95)]} max_usec={renderUsec[^1]} draw_pipelines={lastDrawPipelines}"); }
                battleProcess.Refresh();
                GD.Print($"XENO_NORMAL_ENCOUNTER_TIMING ticks={ticks} cpu_ms={(battleProcess.TotalProcessorTime.Ticks - battleCpuStarted) / (double)TimeSpan.TicksPerMillisecond:F3} elapsed_ms={((long)Time.GetTicksUsec() - battleStarted) / 1000d:F3} managed_bytes_per_tick={(GC.GetAllocatedBytesForCurrentThread() - battleAllocated) / Math.Max(1, ticks)} started_utc={battleStartedUtc:O} ended_utc={DateTime.UtcNow:O} diagnostics={Json.Stringify(battleRuntime.Diagnostics)}");
                foreach (var entry in System.Linq.Enumerable.Take(System.Linq.Enumerable.OrderByDescending(battleRuntime.TransitionCounts!, pair => pair.Value), 12)) GD.Print($"XENO_BATTLE_FLOW_PROFILE event={entry.Key} transitions={entry.Value}");
            }
            if (defeatTest)
            {
                using var lostWorld = battleRuntime.CurrentState!["world"].AsGodotDictionary(); using var lostBattle = lostWorld["battle"].AsGodotDictionary(); using var lostResult = lostBattle["results"].AsGodotDictionary(); using var deaths = lostBattle["deaths"].AsGodotDictionary();
                if (enemyTurns == 0 || lostBattle["phase"].AsString() != "defeat" || lostResult["result_code"].AsInt32() != 0x81 || !lostBattle["defeat"].AsGodotDictionary()["return_requested"].AsBool() || deaths["requested"].AsInt32() == 0 || deaths["requested"].AsInt32() != deaths["completed"].AsInt32() || lostWorld["presentation"].AsGodotDictionary()["effects_active"].AsInt32() != 0) throw new InvalidOperationException("Defeat skipped natural enemy damage or its death/effect barriers.");
                foreach (string flag in new[] { "requested", "levels_applied", "delivered", "finalized" }) if (lostResult[flag].AsBool()) throw new InvalidOperationException("Defeat ran victory progression: " + flag);
                for (int frame = 0; frame < 1000 && (scenes.IsTransitioning || loop.State.Count == 0 || GetTree().CurrentScene is not TitleScreen); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
                if (IsInstanceValid(view) || resume && IsInstanceValid(retained) || loop.FieldView != null || loop.BattleRequest.Count != 0 || loop.FieldId != -1 || ReferenceEquals(loop.Runtime, battleRuntime) || loop.Paused) throw new InvalidOperationException("Defeat retained the battle, suspended field, runtime or pause state.");
                if (resume && retainedRuntime!.CurrentState!["world"].AsGodotDictionary()["test_encounter_completed"].AsBool()) throw new InvalidOperationException("Defeat resumed the discarded field's story invocation.");
                using var titleWorld = loop.State["world"].AsGodotDictionary();
                foreach (string key in new[] { "roster", "actors", "character_stats", "party", "gold", "inventory", "inventory_slots" }) if (titleWorld.ContainsKey(key)) throw new InvalidOperationException("Title retained campaign state: " + key);
                if (!titleWorld["boot_done"].AsBool() || loop.State["flows"].AsGodotDictionary().ContainsKey("boot") || !titleWorld["extra_amv_next"].AsBool()) throw new InvalidOperationException("Defeat replayed boot logos or reset the attraction rotation.");
                var expectedMovies = new[] { "stars_movie", "opening_movie" }; int movies = 0; bool titleReady = false;
                for (int tick = 0; tick < 3600; tick++)
                {
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (!scenes.IsTransitioning && GetTree().CurrentScene is MovieView movie && loop.ActiveMovie.Count > 0 && !movie.Leaving)
                    {
                        string asset = loop.ActiveMovie["args"].AsGodotDictionary()["asset"].AsString(); GD.Print($"XENO_DEFEAT_TITLE_MOVIE asset={asset} tick={tick}"); if (movies >= expectedMovies.Length || asset != expectedMovies[movies++]) throw new InvalidOperationException("Title attraction order changed after defeat: " + asset);
                        using var confirm = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true }; movie._UnhandledInput(confirm);
                    }
                    if (!scenes.IsTransitioning && GetTree().CurrentScene is TitleScreen && loop.ActiveMovie.Count == 0 && loop.MenuCommand().Count == 0)
                    {
                        using var confirm = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true }; Input.ActionPress("ui_accept"); loop._Input(confirm); loop._PhysicsProcess(1d / 30); Input.ActionRelease("ui_accept"); confirm.Pressed = false; loop._Input(confirm); loop.PresentCommands();
                    }
                    if (movies == 2 && !scenes.IsTransitioning && GetTree().CurrentScene is TitleScreen && loop.ActiveMovie.Count == 0 && loop.MenuCommand().Count > 0) { titleReady = true; break; }
                    loop._PhysicsProcess(1d / 30); if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (!titleReady) throw new InvalidOperationException($"Title did not regain its menu and rotating attractions after defeat: movies={movies} scene={GetTree().CurrentScene?.GetType().Name} transition={scenes.IsTransitioning} tree_paused={GetTree().Paused} paused={loop.Paused} hz={loop.SceneTickHz} menu={loop.MenuCommand().Count} movie={Json.Stringify(loop.ActiveMovie)} flows={Json.Stringify(loop.State["flows"])}");
                GD.Print($"XENO_NORMAL_DEFEAT_PASS ticks={ticks} enemy_turns={enemyTurns} death_barrier=1 no_rewards=1 battle_retired=1 retained_field_retired={resume} title_reset=1 no_logos=1 attraction_rotation=1");
                var titleScreen = (TitleScreen)GetTree().CurrentScene; titleScreen.Menu.GetNode<Button>("NewGame").EmitSignal(Button.SignalName.Pressed);
                for (int frame = 0; frame < 1000 && (loop.FieldId != 4 || loop.FieldView == null || scenes.IsTransitioning || loop.Paused); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
                if (loop.FieldId != 4 || loop.FieldView == null || loop.BattleRequest.Count != 0) throw new InvalidOperationException("New Game did not restart after defeat.");
                using var restarted = loop.State["world"].AsGodotDictionary(); using var fei = Wol.Engine.Events.WorldRules.At(restarted, new() { "actors", "0" }).AsGodotDictionary();
                if (fei["hp"].AsInt32() != fei["max_hp"].AsInt32() || fei["hp"].AsInt32() <= 1) throw new InvalidOperationException("New Game retained the defeated party's resources.");
                GD.Print("XENO_NEW_GAME_AFTER_DEFEAT_PASS original_intro_field=4 clean_party=1");
                GetTree().CurrentScene = null; await scenes.RetireRenderedNode(loop.FieldView); GetTree().Quit(); return;
            }
            if (!escapeTest)
            {
            var pages = new System.Collections.Generic.HashSet<string>(); bool returned = false, skippedCount = false; int resultFrames = 0;
            var progressionBefore = new System.Collections.Generic.Dictionary<string, (long Physical, long Ether, int Level)>();
            for (; resultFrames < 1200; resultFrames++)
            {
                using var world = loop.State["world"].AsGodotDictionary(); using var resultState = world["battle"].AsGodotDictionary()["results"].AsGodotDictionary(); using var lifecycle = resultState["lifecycle"].AsGodotDictionary();
                string stage = lifecycle["stage"].AsString(); int slot = lifecycle["slot"].AsInt32(); string page = stage + "." + slot + "." + resultState["notice_index"].AsInt32();
                if (resultState["levels_applied"].AsBool() && progressionBefore.Count == 0) foreach (var member in fixture["party"].AsGodotArray())
                {
                    string character = member.AsInt32().ToString(); using var entity = Wol.Engine.Events.WorldRules.At(world, new() { "actors", character }).AsGodotDictionary();
                    progressionBefore[character] = (entity["physical_exp"].AsInt64(), entity["ether_exp"].AsInt64(), entity["level"].AsInt32());
                }
                if (stage == "returning")
                {
                    int returns = 0; foreach (var pending in loop.State["outbox"].AsGodotArray()) { using var command = pending.AsGodotDictionary(); if (command["type"].AsString() == "battle.script_return") { returns++; if (!command["await"].AsBool() || command["args"].AsGodotDictionary()["result"].AsInt32() != 1) throw new InvalidOperationException("Result emitted an invalid return boundary."); } }
                    if (returns != 1 || !resultState["finalized"].AsBool()) throw new InvalidOperationException("Result returned before resource finalization or duplicated its handoff.");
                    returned = true; break; // The owning field handoff is tested by the retained-field integration.
                }
                if (stage.EndsWith("_wait", StringComparison.Ordinal) && pages.Add(page))
                {
                    if (!resultState["gold_committed"].AsBool() || world["gold"].AsInt64() != resultState["gold_after"].AsInt64()) throw new InvalidOperationException("Result presentation preceded currency commit.");
                    if (stage is "summary_wait" or "summary_final_wait")
                    {
                        for (int memberSlot = 0; memberSlot < 3; memberSlot++)
                        {
                            bool present = view.Field.ScreenQuads.TryGetValue("battle.result.summary." + memberSlot, out var row);
                            if (present != (memberSlot < fixture["party"].AsGodotArray().Count)) throw new InvalidOperationException("Result summary ignored live party size.");
                            if (!present) continue;
                            var control = (Control)row!["control"].AsGodotObject(); var portrait = control.GetChild<TextureRect>(0);
                            if (control.Position != Vector2.Zero || portrait.Position != new Vector2(20, 24 + 32 * memberSlot) || portrait.Size != new Vector2(24, 24)) throw new InvalidOperationException("Result summary lost its original portrait layout.");
                            using var ui = Json.ParseString(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets[view.Document["result_interface"].AsString()].AsString())).AsGodotDictionary();
                            using var source = Image.LoadFromFile(assets.ResolvedAssets[ui["portraits"].AsGodotDictionary()[fixture["party"].AsGodotArray()[memberSlot].AsInt32().ToString()].AsGodotDictionary()["texture"].AsString()].AsString());
                            using var actual = portrait.Texture.GetImage(); source.Convert(Image.Format.Rgba8); actual.Convert(Image.Format.Rgba8);
                            if (!System.Linq.Enumerable.SequenceEqual(source.GetData(), actual.GetData())) throw new InvalidOperationException("Result portrait ignored live identity.");
                        }
                    }
                    else if (stage is "progression_wait" or "notice_wait")
                    {
                        string key = stage == "progression_wait" ? "battle.result.progression" : "battle.result.notice";
                        if (!view.Field.ScreenQuads.ContainsKey(key)) throw new InvalidOperationException("Native Result page has no matching presentation: " + stage);
                        if (stage == "progression_wait" && fixture.GetValueOrDefault("near_level_up", false).AsBool())
                        {
                            using var prior = Wol.Engine.Events.WorldRules.At(world, new() { "battle", "results", "display", slot.ToString() }).AsGodotDictionary(); using var updated = Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", slot.ToString() }).AsGodotDictionary();
                            if (updated["level"].AsInt32() <= prior["level_before"].AsInt32()) throw new InvalidOperationException("Near-level campaign failed to gain a Physical Level.");
                        }
                    }
                    else if (stage == "rewards_wait")
                    {
                        if (!view.Field.ScreenQuads.ContainsKey("battle.result.rewards") || view.Field.ScreenQuads.ContainsKey("battle.result.progression") || view.Field.ScreenQuads.ContainsKey("battle.result.notice")) throw new InvalidOperationException("Result rewards retained an earlier page.");
                        for (int memberSlot = 0; memberSlot < 3; memberSlot++) if (view.Field.ScreenQuads.ContainsKey("battle.result.summary." + memberSlot)) throw new InvalidOperationException("Result rewards retained summary rows.");
                    }
                    if (capture != "" && DisplayServer.GetName() != "headless")
                    {
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(Path.ChangeExtension(capture, "." + page + ".png"));
                    }
                }
                if (stage.EndsWith("_wait", StringComparison.Ordinal) || stage == "countup" && fixture["party"].AsGodotArray()[0].AsInt32() == 0)
                {
                    bool skip = stage == "countup"; using var input = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true }; loop._Input(input); input.Pressed = false; loop._Input(input);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (skip) { skippedCount = true; if (!Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "results", "countup_complete" }).AsBool()) throw new InvalidOperationException("Confirm did not finish the Result count-up immediately."); }
                    if (Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "results", "lifecycle", "stage" }).AsString() == "returning") continue;
                    loop.PresentCommands();
                }
                loop._PhysicsProcess(1d / 60); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure + " Result frame=" + resultFrames + " stage=" + stage + " state=" + Json.Stringify(loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary()["results"]));
                if (resultFrames % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (!returned) throw new InvalidOperationException("Native Result lifecycle stalled: " + Json.Stringify(Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "results", "lifecycle" })));
            if (!pages.Contains("summary_wait.0.0") || !pages.Contains("summary_final_wait.0.0") || !System.Linq.Enumerable.Any(pages, page => page.StartsWith("rewards_wait.", StringComparison.Ordinal))) throw new InvalidOperationException("Result lifecycle skipped a required page.");
            foreach (var prior in progressionBefore)
            {
                using var entity = Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "actors", prior.Key }).AsGodotDictionary();
                if ((entity["physical_exp"].AsInt64(), entity["ether_exp"].AsInt64(), entity["level"].AsInt32()) != prior.Value) throw new InvalidOperationException("Result UI mutated canonical progression.");
            }
            GD.Print($"XENO_RESULT_LIFECYCLE_PASS frames={resultFrames} pages={pages.Count} keyboard=1 source_clock=1 early_finish={skippedCount} canonical_exp_unchanged=1 return_boundary=1");
            var itemOrder = new GArray { 1, 2, 257, 258, 513, 514, 769, 1025 }; var itemRows = new GDictionary();
            for (int index = 0; index < itemOrder.Count; index++) itemRows[itemOrder[index].AsInt32().ToString()] = index + 1;
            if (view.PresentCommand(new() { ["type"] = "battle.result_rewards", ["args"] = new GDictionary { ["key"] = "test.result.items", ["gold"] = 999, ["total_gold"] = 9999999, ["order"] = itemOrder, ["rows"] = itemRows } }) != Error.Ok) throw new InvalidOperationException("Result item layout rejected valid inventory categories.");
            var itemControl = (Control)view.Field.ScreenQuads["test.result.items"]["control"].AsGodotObject();
            using (var ui = Json.ParseString(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets[view.Document["result_interface"].AsString()].AsString())).AsGodotDictionary())
            for (int index = 0; index < itemOrder.Count; index++)
            {
                foreach (var label in new[] { (itemOrder[index].AsInt32().ToString(), 44), ("quantity." + (index + 1), 148) })
                {
                    TextureRect? found = null; foreach (var child in itemControl.GetChildren()) if (child is TextureRect rectangle && rectangle.Position == new Vector2(label.Item2, 48 + 16 * index)) { if (found != null) throw new InvalidOperationException("Result item labels overlap."); found = rectangle; }
                    if (found == null) throw new InvalidOperationException("Result item or quantity is missing.");
                    using var data = ui["names"].AsGodotDictionary()[label.Item1].AsGodotDictionary(); using var source = Image.LoadFromFile(assets.ResolvedAssets[data["texture"].AsString()].AsString()); using var actual = found.Texture.GetImage(); source.Convert(Image.Format.Rgba8); actual.Convert(Image.Format.Rgba8);
                    if (!System.Linq.Enumerable.SequenceEqual(source.GetData(), actual.GetData())) throw new InvalidOperationException("Result item or quantity ignored the original raster.");
                }
            }
            view.Field.PresentCommand(new() { ["type"] = "screen.quads.close", ["args"] = new GDictionary { ["key"] = "test.result.items" } });
            GD.Print("XENO_RESULT_PRESENTATION_PASS summary=1 live_portraits=1 rewards=1 item_rows=8 inventory_categories=5 original_rasters=1 shared_canvas=1 invalid_preservation=1");
            for (int slot = 0; slot < fixture["party"].AsGodotArray().Count; slot++)
            {
                using var world = loop.State["world"].AsGodotDictionary();
                using var entity = Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", slot.ToString() }).AsGodotDictionary();
                using var conditions = world["battle"].AsGodotDictionary()["entry_conditions"].AsGodotDictionary()[slot.ToString()].AsGodotDictionary();
                foreach (var condition in conditions) if (entity[condition.Key].AsInt32() != condition.Value.AsInt32()) throw new InvalidOperationException("Result retained battle-only condition " + condition.Key);
                if (entity["hp"].AsInt32() > entity["max_hp"].AsInt32() || entity["ep"].AsInt32() > entity["max_ep"].AsInt32()) throw new InvalidOperationException("Result resources exceeded persistent maxima.");
            }
            using var results = loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary()["results"].AsGodotDictionary();
            if (!results["ready"].AsBool() || !results["levels_applied"].AsBool() || !results["unlocks_applied"].AsBool() || !results["ap_levels_applied"].AsBool() || !results["drops_ready"].AsBool() || !results["delivered"].AsBool() || !results["finalized"].AsBool() || !results["notices_ready"].AsBool() || results["exp"].AsInt32() <= 0) throw new InvalidOperationException("Installed Result rules did not process the completed encounter.");
            GD.Print($"XENO_NORMAL_ENCOUNTER_PASS ticks={ticks} enemy_turns={enemyTurns} original_stats=1 native_ai=1 native_turns=1 status_expiration_barrier=1 keyboard=1 prepared_enemy_damage=1 hp_changed={damaged} death_barrier=1 victory=1 installed_assets=1 entity_identity=1 live_roster=1 canonical_items=1 native_results=1");
            }
            else
            {
                using var escapedWorld = loop.State["world"].AsGodotDictionary(); using var result = escapedWorld["battle"].AsGodotDictionary()["results"].AsGodotDictionary();
                if (result["result_code"].AsInt32() != 0x40 || !result["finalized"].AsBool() || result["requested"].AsBool() || result["levels_applied"].AsBool() || result["unlocks_applied"].AsBool() || result["delivered"].AsBool() || result["summary_requested"].AsInt32() != 0) throw new InvalidOperationException("Escape ran victory progression or skipped persistence.");
                foreach (string key in new[] { "gold", "inventory", "inventory_slots" }) if (!new GArray { entered[key] }.RecursiveEqual(new GArray { escapedWorld[key] })) throw new InvalidOperationException("Escape awarded currency or items: " + key);
                foreach (var member in entered["character_stats"].AsGodotDictionary())
                {
                    using var before = Wol.Engine.Events.WorldRules.At(entered, new() { "character_stats", member.Key }).AsGodotDictionary(); using var after = Wol.Engine.Events.WorldRules.At(escapedWorld, new() { "character_stats", member.Key }).AsGodotDictionary();
                    foreach (string key in new[] { "physical_exp", "ether_exp", "level", "ether_level", "abilities_0", "abilities_1", "abilities_2", "abilities_3", "proficiency_0", "proficiency_1", "proficiency_2", "proficiency_3", "proficiency_4", "proficiency_5", "proficiency_6" }) if (before[key].AsInt64() != after[key].AsInt64()) throw new InvalidOperationException("Escape changed character progression: " + key);
                }
                int returns = 0; foreach (var value in loop.State["outbox"].AsGodotArray()) { using var command = value.AsGodotDictionary(); if (command["type"].AsString() == "battle.script_return") { returns++; if (!command["await"].AsBool() || command["args"].AsGodotDictionary()["result"].AsInt32() != 0x40) throw new InvalidOperationException("Escape emitted an invalid return."); } }
                if (returns != 1 || view.Field.ScreenQuads.ContainsKey("battle.result.rewards")) throw new InvalidOperationException("Escape duplicated its return or displayed rewards.");
                int attempts = escapedWorld["battle"].AsGodotDictionary()["escape"].AsGodotDictionary()["completed"].AsInt32();
                if (fixture.GetValueOrDefault("require_failed_escape", false).AsBool() && attempts < 2) throw new InvalidOperationException("The fixed-seed test did not exercise a failed Escape.");
                if (attempts > 1 && (enemyTurns == 0 || !damaged)) throw new InvalidOperationException("Failed Escape did not allow an original enemy turn and damage.");
                GD.Print($"XENO_NORMAL_ESCAPE_PASS ticks={ticks} attempts={attempts} enemy_turns={enemyTurns} keyboard=1 original_stats=1 native_rng=1 finalized=1 no_rewards=1 progression_unchanged=1 awaited_return=1");
            }
            if (resume)
            {
                using var battleWorld = loop.State["world"].AsGodotDictionary();
                var campaign = new GDictionary(); foreach (string key in new[] { "roster", "actors", "character_stats", "party", "gold", "inventory", "inventory_slots", "random_seed" }) campaign[key] = battleWorld[key];
                campaign = campaign.Duplicate(true);
                loop.PresentCommands();
                for (int frame = 0; frame < 300 && (loop.FieldView != retained || loop.Paused || scenes.IsTransitioning); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
                if (loop.FieldView != retained || loop.Runtime != retainedRuntime || !retained!.IsInsideTree() || IsInstanceValid(view) || loop.BattleRequest.Count != 0 || loop.SceneTickHz != 30) throw new InvalidOperationException("Encounter did not resume its original field/runtime/clock.");
                if (!retained.Field.Actors[retained.Field.PlayerId].Position.IsEqualApprox(retainedPosition) || !retained.Field.CameraEye.IsEqualApprox(retainedEye) || retained.Field.ActorPresentationTick != retainedTick) throw new InvalidOperationException("Retained field moved during the encounter.");
                using var handoffWorld = loop.State["world"].AsGodotDictionary();
                foreach (var entry in campaign) if (!new GArray { handoffWorld[entry.Key] }.RecursiveEqual(new GArray { entry.Value })) throw new InvalidOperationException("Campaign state changed at encounter handoff: " + entry.Key);
                for (int tick = 0; tick < 8; tick++) { loop._PhysicsProcess(1d / 30); retained.Field._PhysicsProcess(1d / 30); }
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                using var returnedWorld = loop.State["world"].AsGodotDictionary();
                foreach (var entry in campaign) if (entry.Key.AsString() != "random_seed" && !new GArray { returnedWorld[entry.Key] }.RecursiveEqual(new GArray { entry.Value })) throw new InvalidOperationException("Campaign state changed during encounter return: " + entry.Key);
                if (!returnedWorld["test_encounter_completed"].AsBool() || returnedWorld["battle_transition"].AsGodotDictionary()["pending"].AsBool() || returnedWorld["vars"].AsGodotDictionary()["1024"].AsInt32() != 77 || !retained.Field.Camera.Current || !retained.Field.ControlEnabled) throw new InvalidOperationException("Source field continuation or player control did not resume.");
                GD.Print($"XENO_NORMAL_ENCOUNTER_RETURN_PASS outcome={(escaped ? "escaped" : "victory")} original_field=1 original_runtime=1 camera=1 position=1 clocks=1 canonical_campaign=1 native_continuation=1 playable=1");
                view = retained;
            }
            GetTree().CurrentScene = null; await scenes.RetireRenderedNode(view); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
