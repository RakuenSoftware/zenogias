using Godot;
using System;
using System.IO;
using Wol.Engine;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;
namespace Xeno.Tests;

/// <summary>Original basic attack programs running through native events and field rendering.</summary>
public partial class ValidateBasicAttacks : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); string path = "", capture = ""; foreach (string arg in OS.GetCmdlineUserArgs()) { if (arg.StartsWith("--fixture=")) path = arg[10..]; if (arg.StartsWith("--capture=")) capture = arg[10..]; }
            var fixture = Json.ParseString(Godot.FileAccess.GetFileAsString(path)).AsGodotDictionary(); string folder = Path.GetDirectoryName(path)!; var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach (var record in fixture["assets"].AsGodotDictionary()) assets.ResolvedAssets[record.Key] = Path.Combine(folder, record.Value.AsGodotDictionary()["file"].AsString());
            var scenes = GetNode<SceneManager>("/root/SceneManager"); loop.FieldId = 15; loop.FieldEntry = 0; loop.State = new() { ["world"] = new GDictionary { ["vars"] = new GDictionary { ["0"] = 0 } } }; loop.StartBattle(new() { ["asset"] = 0, ["return_field"] = 15, ["entry"] = 0 });
            for (int frame = 0; frame < 1000 && (loop.FieldView == null || loop.Paused || scenes.IsTransitioning || GetTree().Paused); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
            var view = loop.FieldView ?? throw new InvalidOperationException("Basic attack arena did not load."); view.Field.SetPhysicsProcess(false); var homes = new System.Collections.Generic.Dictionary<string, Vector3>();
            if (fixture.GetValueOrDefault("party_death", false).AsBool())
            {
                var framing = view.Field.PresentCommand(new() { ["type"] = "camera.fit", ["args"] = new GDictionary { ["actors"] = new GArray { "0", "1", "3" }, ["reference_distance"] = 64, ["minimum_distance"] = 16, ["radius"] = 120, ["reference_size"] = new GArray { 320, 224 }, ["elevation"] = 3 * Math.PI / 32, ["snap"] = true, ["visible_only"] = false } });
                if (framing != Error.Ok) throw new InvalidOperationException("Party death test framing failed.");
            }
            foreach (string actor in new[] { "0", "1", "3" })
            {
                if (view.Field.PresentCommand(new() { ["type"] = "actor.ground", ["args"] = new GDictionary { ["actor"] = actor } }) != Error.Ok) throw new InvalidOperationException("Formation did not ground on its arena."); homes[actor] = view.Field.Actors[actor].Position;
            }
            loop.Runtime!.Diagnostics["enabled"] = true; long allocatedStart = GC.GetTotalAllocatedBytes(); ulong started = Time.GetTicksUsec();
            int count = 0, frames = 0; bool captured = false;
            long idleRetained = 0;
            if (fixture.GetValueOrDefault("idle", false).AsBool())
                for (int sample = 0; sample < 3; sample++)
                {
                    for (int tick = 0; tick < 241; tick++)
                    {
                        if (fixture.GetValueOrDefault("events_idle", false).AsBool())
                        {
                            using var idleWorldValue = loop.State["world"]; using var idleWorld = idleWorldValue.AsGodotDictionary();
                            using var facts = new GDictionary { ["actor_tick"] = sample * 241 + tick + 1, ["frame_extents"] = new GDictionary { ["0"] = 0, ["1"] = 0, ["3"] = 0 }, ["frame_heights"] = new GDictionary { ["0"] = 0, ["1"] = 0, ["3"] = 0 }, ["frame_scales"] = new GDictionary { ["0"] = 8192, ["1"] = 8192, ["3"] = 8192 }, ["positions"] = idleWorld["battle_positions"] };
                            using var before = new GArray { new GDictionary { ["action"] = "battle.tick", ["facts"] = facts } }; using var result = loop.Runtime.AdvanceTicks(loop.State, before: before, validatedInput: true);
                            if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString()); var old = loop.State; loop.State = loop.Runtime.CurrentState!; old.Dispose();
                        }
                        else loop._PhysicsProcess(1d / 60);
                        if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    }
                    GC.Collect(); GC.WaitForPendingFinalizers(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GC.Collect(); GC.WaitForPendingFinalizers();
                    long native = (long)OS.GetStaticMemoryUsage();
                    if (sample == 1) idleRetained = native;
                    if (sample == 2 && native > idleRetained + 2 * 1024 * 1024) throw new InvalidOperationException("Idle action ticks retain retired native worlds.");
                    GD.Print($"XENO_BASIC_ATTACK_IDLE_PROBE sample={sample} events_only={fixture.GetValueOrDefault("events_idle", false)} native_bytes={native} managed_live={GC.GetTotalMemory(false)} working_bytes={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64}");
                }
            foreach (var value in fixture["cases"].AsGodotArray())
            {
                var test = value.AsGodotDictionary(); string attacker = test["actor"].AsInt32().ToString(), target = test.GetValueOrDefault("target", 3).AsInt32().ToString();
                foreach (var home in homes) { view.Field.Actors[home.Key].Position = home.Value; view.Field.PresentCommand(new() { ["type"] = "actor.animation", ["args"] = new GDictionary { ["actor"] = home.Key, ["animation"] = 1 } }); }
                if (test.ContainsKey("start")) { using var start = test["start"].AsGodotArray(); view.Field.Actors[attacker].Position = new(start[0].AsSingle(), start[1].AsSingle(), start[2].AsSingle()); view.Field.PresentCommand(new() { ["type"] = "actor.ground", ["args"] = new GDictionary { ["actor"] = attacker } }); }
                foreach (string actor in new[] { attacker, target }) view.Field.PresentCommand(new() { ["type"] = "actor.face_actor", ["args"] = new GDictionary { ["actor"] = actor, ["target"] = actor == target ? attacker : target } });
                long voiceStarted = loop.State["world"].AsGodotDictionary()["presentation"].AsGodotDictionary()["actor_tick"].AsInt64(); int voiceTick = -1;
                int voiceMarkerTick = -1, voiceMarkers = 0; var voiceCommands = new System.Collections.Generic.HashSet<string>();
                Wol.Engine.World.FieldScene.AnimationMarkerEventHandler voiceMarker = (body, marker) =>
                {
                    if (test.ContainsKey("voice_asset") && body == attacker && marker == test["voice_asset"].AsString().Replace("battle.sprite.", "battle.voice.")) { voiceMarkerTick = (int)(view.Field.ActorPresentationTick - voiceStarted); voiceMarkers++; }
                };
                view.Field.AnimationMarker += voiceMarker;
                using var dispatched = loop.Runtime!.Dispatch(loop.State, test["action"].AsString()); if (!dispatched["ok"].AsBool()) throw new InvalidOperationException(dispatched["error"].AsString()); using var dispatchedState = dispatched["state"]; var previousState = loop.State; loop.State = loop.Runtime!.CurrentState!; previousState.Dispose(); loop.PresentCommands();
                bool commit = test.GetValueOrDefault("commit", false).AsBool();
                if (commit)
                {
                    if (test.GetValueOrDefault("menu", false).AsBool())
                    {
                        for (int settle = 0; settle < 64; settle++) { loop._PhysicsProcess(1d / 60); frames++; if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (settle % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                        foreach (string slot in new[] { attacker, target })
                        {
                            var point = view.Field.Camera.UnprojectPosition(view.Field.Actors[slot].GlobalPosition) * new Vector2(320, 224) / GetViewport().GetVisibleRect().Size;
                            if (view.Field.Camera.IsPositionBehind(view.Field.Actors[slot].GlobalPosition) || point.X < 0 || point.X > 320 || point.Y < 0 || point.Y > 224) throw new InvalidOperationException($"Menu camera lost combatant {slot}: {point}.");
                        }
                        using var menuWorld = loop.State["world"].AsGodotDictionary(); using var menuBattle = menuWorld["battle"].AsGodotDictionary(); using var menuControls = menuBattle["controls"].AsGodotDictionary();
                        if (menuControls["menu"].AsInt32() != 1 || menuBattle["remaining_ap"].AsInt32() != 3 || !view.Field.ScreenQuads.ContainsKey("battle.commands")) throw new InvalidOperationException("Original Attack menu was not presented before target selection.");
                        if (capture != "" && count == 0 && DisplayServer.GetName() != "headless")
                        {
                            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                            using var menuImage = GetViewport().GetTexture().GetImage(); menuImage.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) menuImage.LinearToSrgb(); menuImage.SavePng(Path.ChangeExtension(capture, ".menu.png"));
                        }
                        using InputEvent confirm = attacker == "0" ? new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true } : new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true };
                        loop._Input(confirm); loop.PresentCommands();
                        using var selectedWorld = loop.State["world"].AsGodotDictionary(); using var selectedBattle = selectedWorld["battle"].AsGodotDictionary();
                        if (selectedBattle["remaining_ap"].AsInt32() != 3 || selectedBattle["player_request"].AsInt32() != 0 || selectedBattle["controls"].AsGodotDictionary()["menu"].AsInt32() != 5 || selectedBattle["selected_target"].AsInt32() != int.Parse(target)) throw new InvalidOperationException("Opening Attack spent AP or lost the original default target.");
                    }
                    else
                    {
                        using var selected = loop.Runtime.Dispatch(loop.State, "battle.target." + attacker, new GDictionary { ["target"] = int.Parse(target) });
                        if (!selected["ok"].AsBool()) throw new InvalidOperationException(selected["error"].AsString()); var old = loop.State; loop.State = loop.Runtime.CurrentState!; old.Dispose(); loop.PresentCommands();
                    }
                }
                string rootName = test["root"].AsString(); var preparedAfter = new GDictionary();
                if (test.GetValueOrDefault("prepared", false).AsBool() && !commit)
                {
                    using var packetWorld = loop.State["world"].AsGodotDictionary(); using var packets = packetWorld["battle"].AsGodotDictionary()["action_queue"].AsGodotDictionary()["actions"].AsGodotDictionary();
                    var packet = new GDictionary(); foreach (var candidate in packets.Values) if (candidate.AsGodotDictionary()["kind"].AsString() == "attack") { packet = candidate.AsGodotDictionary(); break; }
                    int resultKind = packet["damage"].AsGodotDictionary()[target].AsGodotDictionary()["type"].AsInt32();
                    rootName = test["roots"].AsGodotDictionary()[resultKind.ToString()].AsString();
                    using var queue = packetWorld["battle"].AsGodotDictionary()["action_queue"].AsGodotDictionary(); preparedAfter = queue["actions"].AsGodotDictionary()[(queue["length"].AsInt32() - 1).ToString()].AsGodotDictionary()["after"].AsGodotDictionary().Duplicate(true);
                }
                var routePoints = new System.Collections.Generic.List<Vector2>(); var seenRoutePoints = new System.Collections.Generic.HashSet<int>(); Vector2 returnHome = Vector2.Zero;
                if (fixture.GetValueOrDefault("choreography", false).AsBool())
                {
                    using var preparedWorld = loop.State["world"].AsGodotDictionary(); using var queue = preparedWorld["battle"].AsGodotDictionary()["action_queue"].AsGodotDictionary();
                    foreach (var point in queue["actions"].AsGodotDictionary()["0"].AsGodotDictionary()["route"].AsGodotArray()) { using var position = point.AsGodotDictionary()["position"].AsGodotDictionary(); routePoints.Add(new(position["x"].AsSingle(), position["z"].AsSingle())); }
                    using var home = preparedWorld["battle_slots"].AsGodotDictionary()[attacker].AsGodotDictionary()["home"].AsGodotDictionary(); returnHome = new(home["x"].AsSingle(), home["z"].AsSingle());
                    if (routePoints.Count == 0) throw new InvalidOperationException("Cross-row fixture did not select an original intermediate route.");
                }
                int previousReturns = test.ContainsKey("return_root") ? loop.State["world"].AsGodotDictionary()["battle_effects"].AsGodotDictionary()[test["return_root"]].AsGodotDictionary()["requested"].AsInt32() : 0;
                bool cancelSent = false;
                bool ended = false, sawLiveExtent = false, sawAttackName = false; int peak = 0, nextCost = 0; var capturedAttacks = new System.Collections.Generic.HashSet<int>();
                for (int tick = 0; tick < 1200; tick++)
                {
                    if (commit && nextCost < test["costs"].AsGodotArray().Count)
                    {
                        using var readyWorld = loop.State["world"].AsGodotDictionary(); using var readyBattle = readyWorld["battle"].AsGodotDictionary(); using var readyQueue = readyBattle["action_queue"].AsGodotDictionary();
                        if (readyBattle["phase"].AsString() == "player" && readyQueue["sequence_completed"].AsInt32() == readyQueue["sequence_requested"].AsInt32() && readyBattle["player_finished"].AsInt32() == readyBattle["player_request"].AsInt32())
                        {
                            int cost = test["costs"].AsGodotArray()[nextCost].AsInt32();
                            bool controls = test.GetValueOrDefault("controls", false).AsBool();
                            if (controls)
                            {
                                using InputEvent input = attacker == "0"
                                    ? new InputEventKey { Keycode = cost == 1 ? Key.X : cost == 2 ? Key.Y : Key.Enter, PhysicalKeycode = cost == 1 ? Key.X : cost == 2 ? Key.Y : Key.Enter, Pressed = false }
                                    : new InputEventJoypadButton { ButtonIndex = cost == 1 ? JoyButton.X : cost == 2 ? JoyButton.Y : JoyButton.A, Pressed = false };
                                string binding = cost == 1 ? "field_jump" : cost == 2 ? "battle_medium" : "ui_accept";
                                if (!input.IsAction(binding)) throw new InvalidOperationException($"Hardware event {input.AsText()} does not match {binding}: {string.Join(",", InputMap.ActionGetEvents(binding))}.");
                                loop._Input(input); input.Set("pressed", true); loop._Input(input);
                                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                            }
                            else
                            {
                                using var attack = loop.Runtime.Dispatch(loop.State, $"battle.attack.{attacker}.{cost}", new GDictionary { ["target"] = int.Parse(target) });
                                if (!attack["ok"].AsBool()) throw new InvalidOperationException(attack["error"].AsString()); var old = loop.State; loop.State = loop.Runtime.CurrentState!; old.Dispose();
                            }
                            loop.PresentCommands();
                            using var attackWorld = loop.State["world"].AsGodotDictionary(); using var attackBattle = attackWorld["battle"].AsGodotDictionary(); using var attackQueue = attackBattle["action_queue"].AsGodotDictionary(); using var packets = attackQueue["actions"].AsGodotDictionary();
                            foreach (var packetValue in packets.Values)
                            {
                                using var packet = packetValue.AsGodotDictionary(); if (packet["kind"].AsString() != "attack") continue;
                                preparedAfter.Dispose(); preparedAfter = packet["after"].AsGodotDictionary().Duplicate(true);
                                if (nextCost == 0) rootName = test["roots"].AsGodotDictionary()[packet["damage"].AsGodotDictionary()[target].AsGodotDictionary()["type"].AsInt32().ToString()].AsString();
                                break;
                            }
                            using var home = attackWorld["battle_slots"].AsGodotDictionary()[attacker].AsGodotDictionary()["home"].AsGodotDictionary(); returnHome = new(home["x"].AsSingle(), home["z"].AsSingle());
                            using var goal = attackBattle["movement_goal"].AsGodotDictionary(); string pose = test["attack_pose"].AsString();
                            if (!view.Field.ActorMotion.TryGetValue(pose, out var motion) || !motion.ContainsKey("destination") || !motion["destination"].AsVector3().IsEqualApprox(new(goal["x"].AsSingle(), goal["y"].AsSingle(), goal["z"].AsSingle()))) throw new InvalidOperationException($"Player commit reset its prepared destination: controls={controls} cost={cost} request={attackBattle["player_request"]} phase={attackBattle["phase"]} queue={Json.Stringify(attackQueue)} goal={Json.Stringify(goal)}.");
                            capturedAttacks.Add(nextCost++);
                        }
                    }
                    if (commit && test.GetValueOrDefault("cancel", false).AsBool() && !cancelSent && nextCost == test["costs"].AsGodotArray().Count)
                    {
                        using var cancelWorld = loop.State["world"].AsGodotDictionary(); using var cancelBattle = cancelWorld["battle"].AsGodotDictionary(); using var cancelQueue = cancelBattle["action_queue"].AsGodotDictionary();
                        if (cancelBattle["phase"].AsString() == "player" && cancelQueue["sequence_completed"].AsInt32() == cancelQueue["sequence_requested"].AsInt32() && cancelBattle["player_finished"].AsInt32() == nextCost)
                        {
                            using InputEvent cancelInput = attacker == "0" ? new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true } : new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true };
                            loop._Input(cancelInput); loop.PresentCommands();
                            if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                            using var returningWorld = loop.State["world"].AsGodotDictionary(); using var returningBattle = returningWorld["battle"].AsGodotDictionary();
                            if (returningBattle["phase"].AsString() != "returning" || returningBattle["cycle"].AsGodotDictionary()["turn_completed"].AsInt32() != 0 || returningBattle["remaining_ap"].AsInt32() != 2) throw new InvalidOperationException("Cancel spent AP again or completed before the original return clip.");
                            cancelSent = true;
                        }
                    }
                    loop._PhysicsProcess(1d / 60); frames++; if (loop.Failure != "") throw new InvalidOperationException(test["action"] + ": " + loop.Failure);
                    if (test.ContainsKey("voice_asset"))
                        foreach (var emittedValue in loop.State["outbox"].AsGodotArray())
                        {
                            using var emitted = emittedValue.AsGodotDictionary();
                            if (emitted["type"].AsString() == "sound.play" && emitted["args"].AsGodotDictionary()["asset"].AsString() == test["voice_asset"].AsString()) { if (voiceTick < 0) voiceTick = (int)(view.Field.ActorPresentationTick - voiceStarted); voiceCommands.Add(emitted["id"].AsString()); }
                        }
                    if (view.Field.ScreenQuads.ContainsKey("battle.attack_name.1")) sawAttackName = true;
                    if (routePoints.Count > 0) { var position = view.Field.Actors[attacker].Position; for (int index = 0; index < routePoints.Count; index++) if (new Vector2(position.X, position.Z).DistanceTo(routePoints[index]) < .12f) seenRoutePoints.Add(index); }
                    using var worldValue = loop.State["world"]; using var world = worldValue.AsGodotDictionary(); using var effectsValue = world["battle_effects"]; using var effects = effectsValue.AsGodotDictionary(); int active = world["presentation"].AsGodotDictionary()["effects_active"].AsInt32(); peak = Math.Max(peak, active);
                    if (test.ContainsKey("return_root"))
                    {
                        using var deaths = world["battle"].AsGodotDictionary().GetValueOrDefault("deaths", new GDictionary()).AsGodotDictionary();
                        if (deaths.Count > 0 && deaths["requested"].AsInt32() > deaths["completed"].AsInt32() && effects[test["return_root"]].AsGodotDictionary()["requested"].AsInt32() != previousReturns) throw new InvalidOperationException("Return animation started before enemy death playback retired.");
                    }
                    using var root = test.ContainsKey("root_path") ? Wol.Engine.Events.WorldRules.At(world, test["root_path"].AsGodotArray()).AsGodotDictionary() : effects[rootName].AsGodotDictionary(); bool free = true; using var pools = effects.GetValueOrDefault(fixture["effect_state"].AsString(), new GDictionary()).AsGodotDictionary(); foreach (var pool in pools.Values) { using var group = pool.AsGodotDictionary(); if (group["owner"].AsString() != "" || group["active"].AsInt32() != 0) free = false; }
                    if (fixture.GetValueOrDefault("live_extents", false).AsBool())
                    {
                        using var slots = world["battle_frames"].AsGodotDictionary();
                        foreach (string combatant in new[] { attacker, target })
                        {
                            using var metrics = slots[combatant].AsGodotDictionary();
                            int raw = metrics["frame_header_extent"].AsInt32(), scale = metrics["frame_extent_scale"].AsInt32(); if (raw > 0) sawLiveExtent = true;
                            if (raw < 0 || raw > 255 || metrics["frame_extent"].AsInt32() != raw * scale / 4096) throw new InvalidOperationException("Live frame extent lost its source scalar.");
                        }
                    }
                    if (routePoints.Count > 0 && !commit)
                    {
                        using var battle = world["battle"].AsGodotDictionary(); using var queue = battle["action_queue"].AsGodotDictionary(); string pose = test["attack_pose"].AsString(); int serial = queue["requested"].AsInt32();
                        if (Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "action_queue", "action" }).AsGodotDictionary()["kind"].AsString() == "attack" && !capturedAttacks.Contains(serial) && view.Field.Actors[pose].Visible)
                        {
                            using var goal = battle["movement_goal"].AsGodotDictionary();
                            if (!view.Field.ActorMotion.TryGetValue(pose, out var motion) || !motion.ContainsKey("destination") || !motion["destination"].AsVector3().IsEqualApprox(new(goal["x"].AsSingle(), goal["y"].AsSingle(), goal["z"].AsSingle()))) throw new InvalidOperationException("Attack reset its prepared original destination.");
                            capturedAttacks.Add(serial);
                        }
                    }
                    foreach (string combatant in new[] { attacker, target })
                    {
                        bool retiredDeath = false; using var deathRoots = fixture.GetValueOrDefault("death_roots", new GDictionary()).AsGodotDictionary();
                        if (deathRoots.ContainsKey(combatant)) { using var deathRoot = effects[deathRoots[combatant]].AsGodotDictionary(); retiredDeath = deathRoot["requested"].AsInt32() > 0 && deathRoot["requested"].AsInt32() == deathRoot["completed"].AsInt32(); }
                        if (view.Field.Actors[combatant].Visible || retiredDeath) continue;
                        if (!view.Field.ActorAttachments.TryGetValue(combatant, out var pose)) throw new InvalidOperationException("Hidden logical combatant lost its live playback pose: " + combatant);
                        if (!view.Field.Actors[pose["target"].AsString()].Visible) throw new InvalidOperationException("Logical combatant follows an invisible retired pose: " + combatant);
                    }
                    bool captureMoment = commit ? nextCost > 0 && active > 1 && tick % 16 == 0 : (test.GetValueOrDefault("death", false).AsBool() && tick == 24) || tick == 16 && (test["kind"].AsInt32() == 5 && !fixture.GetValueOrDefault("movement", false).AsBool() || fixture.GetValueOrDefault("movement", false).AsBool() && attacker == "3");
                    if (!captured && capture != "" && captureMoment && DisplayServer.GetName() != "headless")
                    {
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(capture); captured = true;
                    }
                    bool queueDone = true;
                    if (test.GetValueOrDefault("prepared", false).AsBool()) { using var queue = world["battle"].AsGodotDictionary()["action_queue"].AsGodotDictionary(); queueDone = queue["sequence_completed"].AsInt32() == queue["sequence_requested"].AsInt32(); }
                    if (test.GetValueOrDefault("death", false).AsBool()) { using var deaths = world["battle"].AsGodotDictionary()["deaths"].AsGodotDictionary(); queueDone &= deaths["requested"].AsInt32() > 0 && deaths["completed"].AsInt32() == deaths["requested"].AsInt32(); }
                    if (commit) { using var battle = world["battle"].AsGodotDictionary(); queueDone &= (!test.GetValueOrDefault("cancel", false).AsBool() || cancelSent) && nextCost == test["costs"].AsGodotArray().Count && battle["cycle"].AsGodotDictionary()["turn_completed"].AsInt32() == 1 && battle["player_finished"].AsInt32() == nextCost; }
                    if (active == 0 && free && queueDone && root["requested"].AsInt32() == root["completed"].AsInt32()) { ended = true; break; }
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (routePoints.Count > 0 && (seenRoutePoints.Count != routePoints.Count || capturedAttacks.Count != (commit ? test["costs"].AsGodotArray().Count : 2) || new Vector2(view.Field.Actors[attacker].Position.X, view.Field.Actors[attacker].Position.Z).DistanceTo(returnHome) > .12f)) throw new InvalidOperationException("Queued movement missed an original waypoint or its updated formation home.");
                if (test.GetValueOrDefault("prepared", false).AsBool())
                {
                    using var finalWorld = loop.State["world"].AsGodotDictionary(); using var queue = finalWorld["battle"].AsGodotDictionary()["action_queue"].AsGodotDictionary();
                    if (queue["completed"].AsInt32() != queue["requested"].AsInt32() || queue["sequence_completed"].AsInt32() != queue["sequence_requested"].AsInt32()) throw new InvalidOperationException("Prepared attack did not acknowledge its native queue.");
                    using var stats = finalWorld["battle_slots"].AsGodotDictionary();
                    foreach (var actor in preparedAfter)
                        foreach (var stat in actor.Value.AsGodotDictionary())
                            if (stats[actor.Key].AsGodotDictionary()[stat.Key].AsInt32() != stat.Value.AsInt32()) throw new InvalidOperationException("Prepared attack applied HP/EP/status a second time: " + actor.Key + "/" + stat.Key);
                    preparedAfter.Dispose();
                }
                if (test.ContainsKey("name") && (!sawAttackName || view.Field.ScreenQuads.ContainsKey("battle.attack_name.1"))) throw new InvalidOperationException("Queued enemy name was never displayed or survived turn cleanup.");
                if (fixture.GetValueOrDefault("live_extents", false).AsBool() && !sawLiveExtent) throw new InvalidOperationException("Installed frame metrics were never published.");
                if (!ended || peak == 0) throw new InvalidOperationException($"Basic attack did not retire its source tasks: {test["action"]} ended={ended} peak={peak} deaths={Json.Stringify(loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary().GetValueOrDefault("deaths", new GDictionary()))}.");
                if (view.Field.MotionBarriers.Count != 0 || view.Field.DistanceBarriers.Count != 0) throw new InvalidOperationException("Attack left a stale motion or approach barrier: " + test["action"] + " motion=" + string.Join(",", view.Field.MotionBarriers.Keys) + " distance=" + string.Join(",", view.Field.DistanceBarriers.Keys));
                foreach (var effect in view.Document["effect_actors"].AsGodotArray()) if (view.Field.Actors[effect.AsGodotDictionary()["id"].AsInt32().ToString()].Visible) throw new InvalidOperationException("A pooled attack sprite remained visible after completion.");
                if (test.ContainsKey("goal")) { using var goal = test["goal"].AsGodotArray(); var position = view.Field.Actors[attacker].Position; if (new Vector2(position.X - goal[0].AsSingle(), position.Z - goal[2].AsSingle()).Length() > .12f) throw new InvalidOperationException($"Movement missed its destination: {test["action"]} at {position}, expected {goal}."); }
                if (view.Field.ActorAttachments.ContainsKey(attacker) || view.Field.ActorAttachments.ContainsKey(target)) throw new InvalidOperationException("A logical combatant retained its retired pose attachment.");
                using var bodyDeaths = loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary().GetValueOrDefault("deaths", new GDictionary()).AsGodotDictionary().GetValueOrDefault("slots", new GDictionary()).AsGodotDictionary();
                foreach (string body in new[] { attacker, target })
                {
                    bool dead = bodyDeaths.ContainsKey(body) && bodyDeaths[body].AsGodotDictionary()["requested"].AsInt32() > 0 && bodyDeaths[body].AsGodotDictionary()["completed"].AsInt32() == bodyDeaths[body].AsGodotDictionary()["requested"].AsInt32();
                    if (view.Field.Actors[body].Visible != (!dead || int.Parse(body) < 3)) throw new InvalidOperationException("Source body visibility disagrees with attack/death completion.");
                }
                view.Field.AnimationMarker -= voiceMarker;
                if (test.ContainsKey("voice_asset") && (voiceTick != test["voice_tick"].AsInt32() || voiceMarkerTick != voiceTick || voiceMarkers != 1 || voiceCommands.Count != 1)) throw new InvalidOperationException($"Party death voice tick differs: audio={voiceTick}, drawing={voiceMarkerTick}, expected={test["voice_tick"]}, markers={voiceMarkers}, sounds={voiceCommands.Count}.");
                if (test.GetValueOrDefault("party_death", false).AsBool() || test.ContainsKey("fallen_party"))
                {
                    string fallen = test.ContainsKey("fallen_party") ? test["fallen_party"].AsInt32().ToString() : attacker;
                    var body = view.Field.Actors[fallen].GetNode<AnimatedSprite3D>("Sprite"); int last = body.SpriteFrames.GetFrameCount(body.Animation) - 1;
                    if (!body.Animation.ToString().StartsWith("animation.21.") || body.Frame != last || !view.Field.AnimationStates[fallen].Done) throw new InvalidOperationException("Party death did not hold its original final drawing.");
                    for (int hold = 0; hold < 8; hold++) view.Field.AdvanceCharacterAnimation(fallen, 1d / 60);
                    if (body.Frame != last || !body.Visible) throw new InvalidOperationException("Completed party death resumed or disappeared.");
                }
                if (test.GetValueOrDefault("death", false).AsBool())
                {
                    using var deathWorld = loop.State["world"].AsGodotDictionary(); using var deaths = deathWorld["battle"].AsGodotDictionary()["deaths"].AsGodotDictionary();
                    if (deaths["requested"].AsInt32() != 1 || deaths["completed"].AsInt32() != 1 || deaths["slots"].AsGodotDictionary()[attacker].AsGodotDictionary()["completed"].AsInt32() != 1) throw new InvalidOperationException("Native death batch did not own and retire its sprite playback.");
                }
                if (count is 0 or 20 or 41) { using var sampledState = (Variant)loop.State; GD.Print($"XENO_BASIC_ATTACK_MEMORY case={count} saved_bytes={Json.Stringify(sampledState).Length} native_bytes={OS.GetStaticMemoryUsage()} managed_live={GC.GetTotalMemory(false)}"); }
                if (OS.GetEnvironment("XENO_GC_PROBE") == "1")
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GC.Collect(); GC.WaitForPendingFinalizers();
                    GD.Print($"XENO_BASIC_ATTACK_GC_PROBE case={count} native_bytes={OS.GetStaticMemoryUsage()} managed_live={GC.GetTotalMemory(false)} working_bytes={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64}");
                }
                GD.Print($"XENO_BASIC_ATTACK_CASE action={test["action"]} peak_tasks={peak}"); count++;
            }
            foreach (var defendValue in fixture.GetValueOrDefault("defend_cases", new GArray()).AsGodotArray())
            {
                using var defend = defendValue.AsGodotDictionary(); int actor = defend["actor"].AsInt32();
                using var reset = loop.Runtime!.Dispatch(loop.State, defend["action"].AsString()); if (!reset["ok"].AsBool()) throw new InvalidOperationException(reset["error"].AsString());
                var previous = loop.State; loop.State = loop.Runtime.CurrentState!; previous.Dispose(); loop.PresentCommands();
                using InputEvent direction = actor == 0 ? new InputEventKey { Keycode = Key.Left, PhysicalKeycode = Key.Left, Pressed = true } : new InputEventJoypadButton { ButtonIndex = JoyButton.DpadLeft, Pressed = true };
                if (!direction.IsAction("ui_left")) throw new InvalidOperationException("Defend direction has no hardware binding.");
                loop._Input(direction); direction.Set("pressed", false); loop._Input(direction); loop.PresentCommands();
                using var selectedWorld = loop.State["world"].AsGodotDictionary(); using var selectedBattle = selectedWorld["battle"].AsGodotDictionary();
                if (selectedBattle["controls"].AsGodotDictionary()["menu"].AsInt32() != 3 || !view.Field.ScreenQuads.ContainsKey("battle.commands")) throw new InvalidOperationException("Native direction did not highlight and render Defend.");
                using InputEvent confirm = actor == 0 ? new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true } : new InputEventJoypadButton { ButtonIndex = JoyButton.Y, Pressed = true };
                if (!confirm.IsAction(actor == 0 ? "ui_accept" : "battle_medium")) throw new InvalidOperationException("Defend confirmation has no hardware binding.");
                loop._Input(confirm); confirm.Set("pressed", false); loop._Input(confirm); loop.PresentCommands();
                using var finalWorld = loop.State["world"].AsGodotDictionary(); using var finalBattle = finalWorld["battle"].AsGodotDictionary();
                if ((finalWorld["battle_slots"].AsGodotDictionary()[actor.ToString()].AsGodotDictionary()["entity_flags"].AsInt32() & 1) == 0 || finalBattle["cycle"].AsGodotDictionary()["turn_completed"].AsInt32() != defend["completed"].AsInt32() || finalBattle["remaining_ap"].AsInt32() != 3 || finalBattle["player_request"].AsInt32() != 0) throw new InvalidOperationException("Hardware Defend spent AP, requested an attack or failed to finish the turn.");
            }
            if (fixture.GetValueOrDefault("defend_cases", new GArray()).AsGodotArray().Count > 0) GD.Print("XENO_NATIVE_DEFEND_INPUT_PASS actors=2 keyboard=1 controller=1 original_menu=1 entity_flag=1 turn_completion=1");
            GD.Print($"XENO_BASIC_ATTACK_PROFILE frames={frames} elapsed_usec={Time.GetTicksUsec() - started} managed_bytes={GC.GetTotalAllocatedBytes() - allocatedStart} working_bytes={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64} engine={Json.Stringify(loop.Runtime!.Diagnostics)}");
            GD.Print($"XENO_BASIC_ATTACKS_PASS cases={count} frames={frames} native_events=1 pooled_actors={fixture["pooled"]} source_tasks={fixture["source_actors"]} original_drawings=1 reactions={(fixture.GetValueOrDefault("movement", false).AsBool() ? 0 : 1)} movement={(fixture.GetValueOrDefault("movement", false).AsBool() ? 1 : 0)} queued_routes={(fixture.GetValueOrDefault("choreography", false).AsBool() ? 1 : 0)} cleanup=1"); GetTree().CurrentScene = null; await scenes.RetireRenderedNode(view); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
