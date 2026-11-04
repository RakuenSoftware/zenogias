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
            string fixturePath = "", capture = ""; bool profile = false;
            foreach (string arg in OS.GetCmdlineUserArgs()) { if (arg.StartsWith("--fixture=")) fixturePath = arg[10..]; if (arg.StartsWith("--capture=")) capture = arg[10..]; if (arg == "--profile") profile = true; }
            using var fixture = Json.ParseString(Godot.FileAccess.GetFileAsString(fixturePath)).AsGodotDictionary();
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string folder = Path.GetDirectoryName(fixturePath)!;
            bool resume = fixture.ContainsKey("resume_assets_root"), escapeTest = fixture.GetValueOrDefault("escape", false).AsBool();
            if (resume) { assets.RootPath = fixture["resume_assets_root"].AsString().TrimEnd('/') + "/"; assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure); }
            foreach (var record in fixture["assets"].AsGodotDictionary()) assets.ResolvedAssets[record.Key] = Path.Combine(folder, record.Value.AsGodotDictionary()["file"].AsString());
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.BackgroundEvents = false; loop.Paused = true;
            var scenes = GetNode<SceneManager>("/root/SceneManager");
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
                    if (tick > 180 && IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused && loop.FieldView!.Field.ControlEnabled) break;
                }
                retained = loop.FieldView ?? throw new InvalidOperationException("Original mountain field did not load."); retainedRuntime = loop.Runtime!;
                if (!retained.Field.ControlEnabled) throw new InvalidOperationException("Original mountain field did not become playable.");
                retainedPosition = retained.Field.Actors[retained.Field.PlayerId].Position; retainedEye = retained.Field.CameraEye; retainedTick = retained.Field.ActorPresentationTick;
                using var start = retainedRuntime.Dispatch(loop.State, "test.encounter"); if (!start["ok"].AsBool()) throw new InvalidOperationException(start["error"].AsString()); loop.State = retainedRuntime.CurrentState!; loop.PresentCommands();
            }
            else loop.StartBattle(new() { ["asset"] = fixture["battle"], ["return_field"] = 15, ["entry"] = 0 });
            for (int frame = 0; frame < 1000 && (loop.FieldView == null || loop.Paused || scenes.IsTransitioning || GetTree().Paused); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
            var view = loop.FieldView ?? throw new InvalidOperationException("Installed encounter did not load."); view.Field.SetPhysicsProcess(false);
            if (resume && (view == retained || retained!.IsInsideTree() || retainedRuntime!.CurrentState!["world"].AsGodotDictionary().ContainsKey("actors") || retainedRuntime.CurrentState["world"].AsGodotDictionary().ContainsKey("party"))) throw new InvalidOperationException("Encounter did not suspend the field and transfer entity ownership.");
            if (profile) { loop.Runtime!.Diagnostics = new() { ["enabled"] = true }; loop.Runtime.TransitionCounts = new(); }
            long battleStarted = (long)Time.GetTicksUsec(), battleAllocated = GC.GetAllocatedBytesForCurrentThread();
            using var entered = loop.State["world"].AsGodotDictionary();
            for (int slot = 0; slot < 3; slot++)
            {
                using var entity = Wol.Engine.Events.WorldRules.At(entered, new() { "battle_slots", slot.ToString() }).AsGodotDictionary();
                if (slot >= fixture["party"].AsGodotArray().Count) { if (entity["filled"].AsBool()) throw new InvalidOperationException("Absent party member occupied an encounter slot."); continue; }
                int member = fixture["party"].AsGodotArray()[slot].AsInt32();
                if (entity["character"].AsInt32() != member) throw new InvalidOperationException("Slot retained an installed character instead of the live roster member.");
                using var reference = entered["battle_slots"].AsGodotDictionary()[slot.ToString()].AsGodotDictionary();
                if (!reference.ContainsKey("$ref") || reference["$ref"].AsGodotArray()[1].AsString() != member.ToString()) throw new InvalidOperationException("Battle slot owns a stat copy instead of an entity reference.");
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
            var initialHp = new System.Collections.Generic.Dictionary<int, int>();
            for (int slot = 0; slot < fixture["party"].AsGodotArray().Count; slot++) initialHp[slot] = Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle_slots", slot.ToString(), "hp" }).AsInt32();
            var enemyAttacks = new System.Collections.Generic.HashSet<int>();
            int enemyTurns = 0, previousEnemyTurn = -1, ticks = 0; bool fought = false; bool damaged = false, captured = false, won = false, escaped = false;
            for (; ticks < 12000; ticks++)
            {
                using var world = loop.State["world"].AsGodotDictionary(); using var battle = world["battle"].AsGodotDictionary(); using var cycle = battle["cycle"].AsGodotDictionary();
                using var queue = battle["action_queue"].AsGodotDictionary(); using var controls = battle["controls"].AsGodotDictionary();
                string phase = battle["phase"].AsString();
                foreach (var memberHp in initialHp) damaged |= Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", memberHp.Key.ToString(), "hp" }).AsInt32() < memberHp.Value;
                if (phase == "enemy" && queue["action"].AsGodotDictionary().GetValueOrDefault("kind", "").AsString() == "attack")
                {
                    using var attack = queue["action"].AsGodotDictionary();
                    if (attack.GetValueOrDefault("damage").VariantType != Variant.Type.Dictionary) throw new InvalidOperationException("Enemy attack has no prepared damage results.");
                    enemyAttacks.Add(queue["requested"].AsInt32());
                }
                fought |= phase == "player" && enemyAttacks.Count > 0 && damaged;

                if (phase == "enemy" && cycle["turn_requested"].AsInt32() != previousEnemyTurn) { previousEnemyTurn = cycle["turn_requested"].AsInt32(); enemyTurns++; }
                if (phase == "defeat") throw new InvalidOperationException("Party lost the encounter.");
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
                    won = true; break;
                }
                if (phase == "player" && controls["ready"].AsBool() && queue["sequence_completed"].AsInt32() == queue["sequence_requested"].AsInt32())
                {
                    int menu = controls["menu"].AsInt32();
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
                    if (escapeTest && menu == 9 && !captured && capture != "" && DisplayServer.GetName() != "headless")
                    {
                        if (!view.Field.ScreenQuads.ContainsKey("battle.commands")) throw new InvalidOperationException("Escape has no visible original command menu.");
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(capture); captured = true;
                    }
                    Key key = escapeTest ? (menu == 9 ? Key.Enter : Key.Left) : !fought && menu == 1 ? Key.Left : fought && menu == 5 && battle["remaining_ap"].AsInt32() < 3 ? battle["remaining_ap"].AsInt32() == 2 ? Key.Y : Key.X : Key.Enter;
                    if ((escapeTest && menu is 1 or 3 or 9) || (!escapeTest && ((!fought && menu is 1 or 3) || (fought && menu is 1 or 5))))
                    {
                        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true }; loop._Input(input); input.Pressed = false; loop._Input(input);
                        if (escapeTest && loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary()["phase"].AsString() == "escaped") continue;
                        loop.PresentCommands();
                    }
                }
                loop._PhysicsProcess(1d / 60); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (!captured && capture != "" && damaged && phase == "resolving" && DisplayServer.GetName() != "headless")
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(capture); captured = true;
                }
                if (ticks % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (!(escapeTest ? escaped : won)) throw new InvalidOperationException("Installed encounter did not reach its requested outcome in " + ticks + " source ticks: " + Json.Stringify(loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary()["action_queue"]));
            if (profile)
            {
                GD.Print($"XENO_NORMAL_ENCOUNTER_TIMING ticks={ticks} elapsed_ms={((long)Time.GetTicksUsec() - battleStarted) / 1000d:F3} managed_bytes_per_tick={(GC.GetAllocatedBytesForCurrentThread() - battleAllocated) / Math.Max(1, ticks)} diagnostics={Json.Stringify(loop.Runtime!.Diagnostics)}");
                foreach (var entry in System.Linq.Enumerable.Take(System.Linq.Enumerable.OrderByDescending(loop.Runtime.TransitionCounts!, pair => pair.Value), 12)) GD.Print($"XENO_BATTLE_FLOW_PROFILE event={entry.Key} transitions={entry.Value}");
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
            GD.Print($"XENO_NORMAL_ENCOUNTER_PASS ticks={ticks} enemy_turns={enemyTurns} original_stats=1 native_ai=1 native_turns=1 keyboard=1 prepared_enemy_damage=1 hp_changed={damaged} death_barrier=1 victory=1 installed_assets=1 entity_identity=1 live_roster=1 native_results=1");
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
                var campaign = new GDictionary(); foreach (string key in new[] { "actors", "character_stats", "party", "gold", "inventory", "inventory_slots", "random_seed" }) campaign[key] = battleWorld[key];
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
