using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Owned-disc mountain field initialization and the original bird-seed event.</summary>
public partial class ValidateMountain : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--assets-root=")) { assets.RootPath = arg[14..].TrimEnd('/') + "/"; assets.ReloadAssets(); }
            if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            var program = Json.ParseString(FileAccess.GetFileAsString(assets.ResolvedAssets["field.17.events.7"].AsString())).AsGodotDictionary();
            var stats = program["world"].AsGodotDictionary()["character_stats"].AsGodotDictionary().Duplicate(true); stats["0"].AsGodotDictionary()["hp"] = 10;
            bool traverse = System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--traverse");
            bool descent = System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--descent");
            bool path = traverse || descent || System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--path");
            if (path) stats["0"].AsGodotDictionary()["hp"] = stats["0"].AsGodotDictionary()["max_hp"];
            loop.State = new() { ["world"] = new GDictionary { ["vars"] = new GDictionary { ["0"] = descent ? 15 : System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--story") ? 9 : 7 }, ["party"] = new Godot.Collections.Array { 0 }, ["character_stats"] = stats } };
            if (traverse)
            {
                // The mountain visit follows Alice's original scene. Its source
                // event, rather than a test-written progress flag, unlocks it.
                loop.ChangeField(12, 0); bool aliceComplete = false;
                for (int tick = 0; tick < 9000; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.FieldId == 11 && IsInstanceValid(loop.FieldView) && !loop.Paused && loop.FieldView!.Field.ControlEnabled && loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"].AsInt32() == 8) { aliceComplete = true; break; }
                }
                if (!aliceComplete) throw new InvalidOperationException($"Alice prerequisite did not finish: field={loop.FieldId} progress={loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"]}.");
                GD.Print("XENO_MOUNTAIN_PREREQUISITE_PASS alice_scene=1 source_progress=8");
            }
            loop.ChangeField(path ? 15 : 17, traverse ? 2 : 0);
            for (int tick = 0; tick < 900; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (tick > 180 && IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused && loop.FieldView!.Field.ControlEnabled) break;
            }
            if (!IsInstanceValid(loop.FieldView) || !loop.FieldView!.Field.ControlEnabled) throw new InvalidOperationException("Mountain did not grant player control.");
            var field = loop.FieldView!.Field; var world = loop.State["world"].AsGodotDictionary();
            if (world["initialized_count"].AsInt32() != world["entities"].AsGodotDictionary().Count) throw new InvalidOperationException("Mountain initialization left an actor unfinished.");
            if (path)
            {
                int modelEffects = 0; foreach (var actor in field.Actors) if (actor.Key.Contains(".fx.")) modelEffects++;
                if (modelEffects < 5) throw new InvalidOperationException("Mountain Path omitted its original modeled effects.");
                for (int tick = 0; tick < 240; tick++) { field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                if (!field.Actors[field.PlayerId].GetNode<AnimatedSprite3D>("Sprite").Visible) throw new InvalidOperationException("Mountain Path camera hides the controllable player.");
                GD.Print($"XENO_MOUNTAIN_PATH_PASS initialization=1 modeled_effects={modelEffects} player_visible=1");
                if (traverse || descent)
                {
                    // The original actor37 exit polygon, rather than an actor
                    // teleport or scripted field-change request.
                    var target = descent ? new Vector3(-16.453125f, 0, -3.015625f) : new Vector3(-1.390625f, 0, 36.5546875f);
                    var source = field.SurfacePosition(field.Actors[field.PlayerId].Position); var destination = field.SurfacePosition(target);
                    if (!source["ok"].AsBool() || !destination["ok"].AsBool()) throw new InvalidOperationException("Mountain ascent endpoints have no original walk surface.");
                    int playerClass = field.MovementClasses.GetValueOrDefault("player", 0).AsInt32();
                    var jump = field.CharacterDefinitions[field.PlayerId]["locomotion"].AsGodotDictionary()["jump"].AsGodotDictionary();
                    float velocity = jump["velocity_per_tick"].AsSingle(), gravity = jump["gravity_per_tick"].AsSingle();
                    float jumpHeight = (velocity + gravity / 2) * (velocity + gravity / 2) / (2 * gravity);
                    var vertices = new Dictionary<int, Vector3[]>(); var triangles = new Dictionary<int, Godot.Collections.Array>();
                    foreach (int layerId in field.MovementLayers)
                    {
                        var layer = field.WalkmeshLayers[layerId].AsGodotDictionary(); var raw = layer["vertices"].AsGodotArray(); var positions = new Vector3[raw.Count];
                        for (int index = 0; index < raw.Count; index++) { var point = raw[index].AsGodotArray(); positions[index] = new(point[0].AsSingle(), point[1].AsSingle(), point[2].AsSingle()); }
                        vertices[layerId] = positions; triangles[layerId] = layer["triangles"].AsGodotArray();
                    }
                    var graph = new Dictionary<(int Layer, int Triangle), List<((int Layer, int Triangle) Target, Vector3 Point, bool Jump)>>();
                    foreach (int layerId in field.MovementLayers) for (int index = 0; index < triangles[layerId].Count; index++)
                    {
                        var triangle = triangles[layerId][index].AsGodotDictionary();
                        if (!triangle.GetValueOrDefault("walkable", true).AsBool() || (triangle.GetValueOrDefault("blocked_classes", 0).AsInt32() & playerClass) != 0) continue;
                        graph[(layerId, index)] = new();
                    }
                    foreach (var node in graph.Keys)
                    {
                        var triangle = triangles[node.Layer][node.Triangle].AsGodotDictionary();
                        foreach (var adjacent in triangle["neighbours"].AsGodotArray())
                        {
                            int next = adjacent.AsInt32(); if (!graph.ContainsKey((node.Layer, next))) continue;
                            var shared = new List<int>(); var other = triangles[node.Layer][next].AsGodotDictionary();
                            foreach (var vertex in triangle["vertices"].AsGodotArray()) if (other["vertices"].AsGodotArray().Contains(vertex)) shared.Add(vertex.AsInt32());
                            if (shared.Count != 2) throw new InvalidOperationException("Mountain ascent contains nonadjacent surfaces.");
                            graph[node].Add(((node.Layer, next), (vertices[node.Layer][shared[0]] + vertices[node.Layer][shared[1]]) / 2, other.GetValueOrDefault("jump_uphill", false).AsBool()));
                        }
                        foreach (var vertex in triangle["vertices"].AsGodotArray()) foreach (int otherLayer in field.MovementLayers)
                        {
                            if (otherLayer == node.Layer) continue; var point = vertices[node.Layer][vertex.AsInt32()];
                            var overlap = field.SurfacePosition(point + Vector3.Up * jumpHeight, -1, field.WalkmeshLayers[otherLayer].AsGodotDictionary(), new() { ["class"] = playerClass });
                            if (!overlap["ok"].AsBool()) continue; var otherPoint = overlap["position"].AsVector3(); var otherNode = (otherLayer, overlap["triangle"].AsInt32());
                            if (!graph.ContainsKey(otherNode) || Math.Abs(otherPoint.Y - point.Y) > jumpHeight) continue;
                            graph[node].Add((otherNode, otherPoint, otherPoint.Y > point.Y + .00001f));
                        }
                    }
                    var first = (Layer: field.ActorWalkmeshes.GetValueOrDefault(field.PlayerId), Triangle: source["triangle"].AsInt32()); var finish = (Layer: 0, Triangle: destination["triangle"].AsInt32());
                    var queue = new PriorityQueue<(int Layer, int Triangle), int>(); queue.Enqueue(first, 0);
                    var costs = new Dictionary<(int Layer, int Triangle), int> { [first] = 0 };
                    var parents = new Dictionary<(int Layer, int Triangle), ((int Layer, int Triangle) Previous, Vector3 Point, bool Jump)> { [first] = (first, Vector3.Zero, false) };
                    while (queue.TryDequeue(out var at, out int cost))
                    {
                        if (cost > costs[at]) continue; if (at == finish) break;
                        foreach (var edge in graph[at])
                        {
                            int nextCost = cost + 1 + (edge.Jump ? 100 : 0);
                            if (costs.TryGetValue(edge.Target, out int previousCost) && previousCost <= nextCost) continue;
                            costs[edge.Target] = nextCost; parents[edge.Target] = (at, edge.Point, edge.Jump); queue.Enqueue(edge.Target, nextCost);
                        }
                    }
                    if (!parents.ContainsKey(finish)) throw new InvalidOperationException($"Mountain ascent is disconnected: {first} to {finish}.");
                    var points = new List<(Vector3 Position, bool Jump)>(); int routeCount = 0;
                    for (var at = finish; at != first; routeCount++) { var edge = parents[at]; points.Insert(0, (edge.Point, edge.Jump)); at = edge.Previous; }
                    points.Add((destination["position"].AsVector3(), false));
                    GD.Print($"MOUNTAIN_ASCENT_ROUTE start={field.Actors[field.PlayerId].Position} segments={routeCount} target={destination["position"]}");
                    bool reached = false, inEncounter = false; int jumps = 0, stationary = 0, encounters = 0; long pendingInput = 0; Vector3 last = field.Actors[field.PlayerId].Position;
                    for (int tick = 0; tick < 18000; tick++)
                    {
                        foreach (string action in new[] { "ui_left", "ui_right", "ui_up", "ui_down", "field_jump" }) Input.ActionRelease(action);
                        if (loop.BattleRequest.Count > 0)
                        {
                            if (!inEncounter) { inEncounter = true; pendingInput = 0; encounters++; GD.Print($"XENO_MOUNTAIN_RANDOM_ENCOUNTER formation={loop.BattleRequest["asset"]}"); }
                            if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.SetPhysicsProcess(false);
                            if (!loop.Paused && loop.State["world"].AsGodotDictionary().TryGetValue("battle", out var value))
                            {
                                using var battle = value.AsGodotDictionary(); using var controls = battle["controls"].AsGodotDictionary();
                                if (battle["phase"].AsString() == "player" && controls["ready"].AsBool() && controls["seen"].AsInt64() >= pendingInput && controls["menu"].AsInt32() is 1 or 3 or 9)
                                {
                                    pendingInput = loop.State["world"].AsGodotDictionary()["input"].AsGodotDictionary()["serial"].AsInt64() + 2;
                                    Key key = controls["menu"].AsInt32() == 9 ? Key.Enter : Key.Left;
                                    using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true }; loop._Input(input); input.Pressed = false; loop._Input(input); loop.PresentCommands();
                                }
                            }
                            loop._PhysicsProcess(1d / 60); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                            if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                            continue;
                        }
                        // FinishBattle restores the retained references before
                        // SceneManager has reattached their nodes. Match the
                        // game loop's pause barrier before driving movement.
                        if (loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.FieldView!.IsInsideTree())
                        {
                            loop._PhysicsProcess(1d / 30);
                            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                            continue;
                        }
                        if (inEncounter) { inEncounter = false; stationary = 0; last = field.Actors[field.PlayerId].Position; }
                        if (IsInstanceValid(loop.FieldView))
                        {
                            var current = loop.FieldView!.Field; current.SetPhysicsProcess(false); current.AdvanceDialogue();
                            if (loop.FieldId == 15 && current.ControlEnabled && current.Dialogues.Count == 0)
                            {
                                var player = current.Actors[current.PlayerId];
                                while (points.Count > 0 && new Vector2(points[0].Position.X - player.Position.X, points[0].Position.Z - player.Position.Z).Length() < .05f) points.RemoveAt(0);
                                var direction = points.Count > 0 ? points[0].Position - player.Position : Vector3.Back; direction.Y = 0;
                                var right = current.Camera.GlobalBasis.X; var back = current.Camera.GlobalBasis.Z; float determinant = right.X * back.Z - right.Z * back.X;
                                var axis = new Vector2((direction.X * back.Z - direction.Z * back.X) / determinant, (right.X * direction.Z - right.Z * direction.X) / determinant).Normalized();
                                Input.ActionPress(axis.X > 0 ? "ui_right" : "ui_left", Math.Abs(axis.X)); Input.ActionPress(axis.Y > 0 ? "ui_down" : "ui_up", Math.Abs(axis.Y));
                                if (points.Count > 0 && points[0].Jump && current.PlayerJump.Count == 0 && direction.Length() < .6f) { Input.ActionPress("field_jump"); jumps++; }
                                current._PhysicsProcess(1d / 30);
                                stationary = new Vector2(player.Position.X - last.X, player.Position.Z - last.Z).Length() < .0001f ? stationary + 1 : 0; last = player.Position;
                                if (stationary > 240) throw new InvalidOperationException($"Mountain ascent stuck at {player.Position}, triangle={current.PlayerTriangle}, next={(points.Count > 0 ? points[0].ToString() : "exit")}, jumps={jumps}, jump={Json.Stringify(current.PlayerJump)}, layer={current.ActorWalkmeshes.GetValueOrDefault(current.PlayerId)}.");
                            }
                            if (descent ? loop.FieldId == 16 && !loop.Paused : loop.FieldId == 17 && !loop.Paused && current.ControlEnabled) { reached = true; break; }
                        }
                        loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                        if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    }
                    foreach (string action in new[] { "ui_left", "ui_right", "ui_up", "ui_down", "field_jump" }) Input.ActionRelease(action);
                    if (!reached) throw new InvalidOperationException($"Mountain ascent did not reach Citan: field={loop.FieldId} position={last} remaining={points.Count}.");
                    GD.Print($"XENO_MOUNTAIN_ENCOUNTER_TRAVERSAL_PASS natural_encounters={encounters} keyboard_escape=1 retained_path=1");
                    if (descent)
                    {
                        bool returned = false;
                        for (int tick = 0; tick < 9000; tick++)
                        {
                            if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                            loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                            if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                            if (loop.FieldId == 15 && loop.FieldEntry == 3 && IsInstanceValid(loop.FieldView) && !loop.Paused && loop.FieldView!.Field.ControlEnabled) { returned = true; break; }
                        }
                        if (!returned) throw new InvalidOperationException($"Mountain lookout did not return control: field={loop.FieldId} entry={loop.FieldEntry}.");
                        GD.Print($"XENO_MOUNTAIN_DESCENT_PASS physical_traversal=1 coordinate_trigger=1 lookout=1 source_return=3 jumps={jumps}");
                    }
                    else GD.Print($"XENO_MOUNTAIN_ASCENT_PASS original_south_entry=1 physical_traversal=1 native_exit=1 citan_control=1 jumps={jumps}");
                }
            }
            else
            {
            if (!field.ActorInteractions.GetValueOrDefault("32", true)) throw new InvalidOperationException("The bird-seed basket cannot be selected.");
            var start = field.Actors[field.PlayerId].Position; foreach (var direction in new[] { Vector3.Left, Vector3.Forward, Vector3.Right, Vector3.Back }) { for (int tick = 0; tick < 6; tick++) field.MoveActor(direction, 1d / 30); if (field.Actors[field.PlayerId].Position.DistanceTo(start) > .1f) break; }
            if (field.Actors[field.PlayerId].Position.DistanceTo(start) <= .1f) throw new InvalidOperationException("Mountain player spawn cannot move.");
            loop.FieldInteractionRequested("32", false);
            for (int tick = 0; tick < 400; tick++)
            {
                field.AdvanceDialogue(); loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var request = loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()["32.2"].AsGodotDictionary();
                if (request["requested"].AsInt32() > 0 && request["completed"].AsInt32() == request["requested"].AsInt32()) break;
            }
            world = loop.State["world"].AsGodotDictionary(); int hp = WorldRules.At(world, new() { "character_stats", "0", "hp" }).AsInt32();
            if (hp != 3) throw new InvalidOperationException($"Bird seed did not apply the original seven HP cost: {hp}.");
            if (System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--interiors")) foreach (var route in new[] { (Door:47, Room:18, Exit:13, Entry:1), (Door:48, Room:19, Exit:18, Entry:2), (Door:49, Room:19, Exit:19, Entry:3), (Door:50, Room:20, Exit:13, Entry:4), (Door:50, Room:20, Exit:12, Entry:6), (Door:51, Room:21, Exit:13, Entry:5), (Door:55, Room:20, Exit:13, Entry:4) })
            {
                // Actor55 is the rooftop "go back down" ladder. Its original
                // position guard rejects a request from the ground entrance.
                loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"] = 7; loop.ChangeField(17, route.Door == 55 ? 6 : 0);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                loop.FieldInteractionRequested(route.Door.ToString(), false);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (loop.FieldId != route.Room || !IsInstanceValid(loop.FieldView) || !loop.FieldView!.Field.ControlEnabled) throw new InvalidOperationException($"Citan interior door {route.Door} failed to enter {route.Room}: field {loop.FieldId}.");
                loop.FieldInteractionRequested(route.Exit.ToString(), false);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (loop.FieldId != 17 || loop.FieldEntry != route.Entry || !loop.FieldView!.Field.ControlEnabled) throw new InvalidOperationException($"Citan interior {route.Room} failed to return through entrance {route.Entry}.");
                GD.Print($"XENO_MOUNTAIN_INTERIOR_PASS field={route.Room} door={route.Door} return={route.Entry}");
            }
            }
            if (traverse || System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--story")) foreach (var stage in new[] { (Exit:48, Field:19, Talk:13, Progress:10, ResultField:19), (Exit:18, Field:17, Talk:13, Progress:12, ResultField:17), (Exit:51, Field:21, Talk:15, Progress:15, ResultField:17) })
            {
                loop.FieldInteractionRequested(stage.Exit.ToString(), false);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (loop.FieldId != stage.Field) throw new InvalidOperationException($"Story approach expected field {stage.Field}, got {loop.FieldId}.");
                loop.FieldInteractionRequested(stage.Talk.ToString(), false);
                bool finished = false, sawMusicBoxProgress = false;
                for (int tick = 0; tick < 6000; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.State.Count > 0 && loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"].AsInt32() == 13) sawMusicBoxProgress = true;
                    if (loop.FieldId == stage.ResultField && IsInstanceValid(loop.FieldView) && !loop.Paused && loop.FieldView!.Field.ControlEnabled && loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"].AsInt32() == stage.Progress) { finished = true; break; }
                }
                if (!finished) throw new InvalidOperationException($"Story scene in {stage.Field} did not reach progress {stage.Progress}: field={loop.FieldId} progress={loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"]}.");
                if (stage.Field == 21 && !sawMusicBoxProgress) throw new InvalidOperationException("The music-box scene skipped its original story transition.");
                GD.Print($"XENO_MOUNTAIN_STORY_PASS field={stage.Field} progress={stage.Progress} result={stage.ResultField}");
            }
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--capture=") && DisplayServer.GetName() != "headless")
            { for (int tick = 0; tick < 30; tick++) { loop.FieldView!.Field._PhysicsProcess(1d / 30); loop.FieldView.Field.AdvancePresentation(); } await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(arg[10..]); }
            if (!path) GD.Print("XENO_MOUNTAIN_FIELD17_PASS initialization=1 movement=1 source_bird_seed_event=1 hp=3"); loop.Paused = true;
            // Use the normal close lifecycle: field control can resume before
            // the scene transition has released all outgoing render resources.
            GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
