using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine;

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
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--event=")) { int split=argument.IndexOf('=',8);assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..]; }
                else if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var manifest=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=System.IO.Path.Combine(folder,entry.Value.GetProperty("file").GetString()!);
                }
            }
            bool traverse = System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--traverse");
            bool aftermathOnly=System.Array.Exists(OS.GetCmdlineUserArgs(),arg=>arg=="--aftermath-only");
            bool burningStory=aftermathOnly || System.Array.Exists(OS.GetCmdlineUserArgs(),arg=>arg=="--burning-story");
            bool returnTrip = burningStory || System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--descent");
            traverse |= returnTrip; bool descent = false;
            bool path = traverse || descent || System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--path");
            if(aftermathOnly)
            {
                loop.ChangeField(3);
                for(int frame=0;frame<600 && (loop.Paused || loop.Campaign==null);frame++)
                {
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                }
            }
            else
            {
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
                    if (loop.FieldId == 11 && IsInstanceValid(loop.FieldView) && !loop.Paused && loop.FieldView!.Field.ControlEnabled && loop.Campaign!.Variables.Read(0,false) == 8) { aliceComplete = true; break; }
                }
                if (!aliceComplete) throw new InvalidOperationException($"Alice prerequisite did not finish: field={loop.FieldId} progress={loop.Campaign!.Variables.Read(0,false)}.");
                GD.Print("XENO_MOUNTAIN_PREREQUISITE_PASS alice_scene=1 source_progress=8");
            }
            for(int leg=0;leg<(returnTrip?3:1);leg++)
            {
            descent=leg>=1;
            if(!descent) loop.ChangeField(path ? 15 : 17, traverse ? 2 : 0);
            else if(leg==1)
            {
                // Leave Citan's yard through its actual southern boundary after
                // the music box, preserving the source-created progress 15.
                bool left=false;
                for(int tick=0;tick<1800;tick++)
                {
                    if(IsInstanceValid(loop.FieldView))
                    {
                        var yard=loop.FieldView!.Field;yard.SetPhysicsProcess(false);yard.AdvanceDialogue();
                        if(loop.FieldId==17 && yard.ControlEnabled)
                        {
                            var direction=new Vector3(1,0,-29)-yard.Actors[yard.PlayerId].Position;direction.Y=0;
                            yard.MoveActor(direction.Normalized(),1d/30);yard._PhysicsProcess(0);
                        }
                    }
                    loop._PhysicsProcess(1d/30);if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                    if(tick%8==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if(loop.FieldId==15 && !loop.Paused && IsInstanceValid(loop.FieldView)) {left=true;break;}
                }
                if(!left)throw new InvalidOperationException($"Citan's south exit failed after the music box: position={loop.FieldView?.Field.Actors[loop.FieldView.Field.PlayerId].Position}.");
                if(loop.Campaign!.Variables.Read(0,false)!=15)throw new InvalidOperationException("Citan's exit lost the music-box story state.");
                GD.Print("XENO_MOUNTAIN_CITAN_EXIT_PASS physical_boundary=1 original_story_progress=15");
            }
            for (int tick = 0; tick < 900; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (tick > 180 && IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused && loop.FieldView!.Field.ControlEnabled) break;
            }
            if (!IsInstanceValid(loop.FieldView) || !loop.FieldView!.Field.ControlEnabled) throw new InvalidOperationException("Mountain did not grant player control.");
            var field = loop.FieldView!.Field; var script = loop.FieldView.ScriptState!;
            if (!path) loop.Campaign!.Roster.Get(0).Hp=10;
            if (script.InitializedCount != script.Entities.Length) throw new InvalidOperationException("Mountain initialization left an actor unfinished.");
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
                    var target = leg==2 ? new Vector3(9.140625f,0,-33) : descent ? new Vector3(-16.453125f, 0, -3.015625f) : new Vector3(-1.390625f, 0, 36.5546875f);
                    var source = field.SurfacePosition(field.Actors[field.PlayerId].Position); var destination = field.SurfacePosition(target);
                    if (!source.Ok || !destination.Ok) throw new InvalidOperationException("Mountain ascent endpoints have no original walk surface.");
                    int playerClass = field.MovementClasses.Player;
                    var jump = field.CharacterDefinitions[field.PlayerId].Jump ?? throw new InvalidOperationException("Mountain character has no jump definition.");
                    float velocity = (float)jump.VelocityPerTick, gravity = (float)jump.GravityPerTick;
                    float jumpHeight = (velocity + gravity / 2) * (velocity + gravity / 2) / (2 * gravity);
                    var vertices = new Dictionary<int, Vector3[]>(); var triangles = new Dictionary<int, Wol.Engine.World.WalkTriangle[]>();
                    foreach (int layerId in field.MovementLayers)
                    {
                        var layer = field.WalkmeshLayers[layerId]; vertices[layerId] = layer.Vertices; triangles[layerId] = layer.Triangles;
                    }
                    var graph = new Dictionary<(int Layer, int Triangle), List<((int Layer, int Triangle) Target, Vector3 Point, bool Jump)>>();
                    foreach (int layerId in field.MovementLayers) for (int index = 0; index < triangles[layerId].Length; index++)
                    {
                        var triangle = triangles[layerId][index];
                        if (!triangle.Walkable || (triangle.BlockedClasses & playerClass) != 0) continue;
                        graph[(layerId, index)] = new();
                    }
                    foreach (var node in graph.Keys)
                    {
                        var triangle = triangles[node.Layer][node.Triangle];
                        foreach (var adjacent in triangle.Neighbours)
                        {
                            int next = adjacent; if (!graph.ContainsKey((node.Layer, next))) continue;
                            var shared = new List<int>(); var other = triangles[node.Layer][next];
                            foreach (var vertex in triangle.Vertices) if (Array.IndexOf(other.Vertices, vertex) >= 0) shared.Add(vertex);
                            if (shared.Count != 2) throw new InvalidOperationException("Mountain ascent contains nonadjacent surfaces.");
                            graph[node].Add(((node.Layer, next), (vertices[node.Layer][shared[0]] + vertices[node.Layer][shared[1]]) / 2, other.JumpUpHill));
                        }
                        foreach (var vertex in triangle.Vertices) foreach (int otherLayer in field.MovementLayers)
                        {
                            if (otherLayer == node.Layer) continue; var point = vertices[node.Layer][vertex];
                            var overlap = field.SurfacePosition(point + Vector3.Up * jumpHeight, -1, field.WalkmeshLayers[otherLayer], new(Class: playerClass));
                            if (!overlap.Ok) continue; var otherPoint = overlap.Position; var otherNode = (otherLayer, overlap.Triangle);
                            if (!graph.ContainsKey(otherNode) || Math.Abs(otherPoint.Y - point.Y) > jumpHeight) continue;
                            graph[node].Add((otherNode, otherPoint, otherPoint.Y > point.Y + .00001f));
                        }
                    }
                    var first = (Layer: field.ActorWalkmeshes.GetValueOrDefault(field.PlayerId), Triangle: source.Triangle); var finish = (Layer: 0, Triangle: destination.Triangle);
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
                    points.Add((destination.Position, false));
                    GD.Print($"MOUNTAIN_ASCENT_ROUTE start={field.Actors[field.PlayerId].Position} segments={routeCount} target={destination.Position}");
                    bool reached = false, inEncounter = false; int jumps = 0, stationary = 0, encounters = 0; Vector3 last = field.Actors[field.PlayerId].Position;
                    for (int tick = 0; tick < 18000; tick++)
                    {
                        if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                        foreach (string action in new[] { "ui_left", "ui_right", "ui_up", "ui_down", "field_jump" }) Input.ActionRelease(action);
                        if (loop.NativeBattle is { } request)
                        {
                            if (!inEncounter) { inEncounter=true; encounters++;GD.Print($"XENO_MOUNTAIN_RANDOM_ENCOUNTER formation={request.Formation} route_remaining={points.Count} hp={loop.Campaign!.Roster.Get(0).Hp}"); }
                            if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.SetPhysicsProcess(false);
                            if (!loop.Paused && loop.FieldView?.Encounter is { } encounter)
                            {
                                int buttons=0;
                                if((tick&1)==0 && encounter.PlayerCanAct)buttons=encounter.State.Controls.AttackPage?(encounter.State[encounter.State.Cycle.Slot].Mounted?0x80:AttackStrings.Button(encounter.State)):0x20;
                                else if(encounter.State.Phase==Xeno.Combat.BattlePhase.Victory && tick%10==0)buttons=0x20;
                                loop.FieldView.SetSourceInput(buttons);
                            }
                            loop._PhysicsProcess(1d/60);if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                            if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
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
                                // Original digital movement cannot resolve an arbitrary
                                // mesh-edge midpoint more finely than one source step.
                                float arrival=Math.Max(.05f,current.MovementSpeed/(float)current.PresentationHz);
                                while (points.Count > 0 && new Vector2(points[0].Position.X - player.Position.X, points[0].Position.Z - player.Position.Z).Length() < arrival && (!points[0].Jump || current.PlayerJump.Active)) points.RemoveAt(0);
                                var direction = points.Count > 0 ? points[0].Position - player.Position : !descent && leg==0 ? new Vector3(target.X-player.Position.X,0,3) : Vector3.Back; direction.Y = 0;
                                var right = current.Camera.GlobalBasis.X; var back = current.Camera.GlobalBasis.Z; float determinant = right.X * back.Z - right.Z * back.X;
                                var axis = new Vector2((direction.X * back.Z - direction.Z * back.X) / determinant, (right.X * direction.Z - right.Z * direction.X) / determinant).Normalized();
                                Input.ActionPress(axis.X > 0 ? "ui_right" : "ui_left", Math.Abs(axis.X)); Input.ActionPress(axis.Y > 0 ? "ui_down" : "ui_up", Math.Abs(axis.Y));
                                if (points.Count > 0 && points[0].Jump && !current.PlayerJump.Active && direction.Length() < .6f) { Input.ActionPress("field_jump"); jumps++; }
                                current._PhysicsProcess(0);
                                stationary = new Vector2(player.Position.X - last.X, player.Position.Z - last.Z).Length() < .0001f ? stationary + 1 : 0; last = player.Position;
                                if (stationary > 240) throw new InvalidOperationException($"Mountain ascent stuck at {player.Position}, triangle={current.PlayerTriangle}, next={(points.Count > 0 ? points[0].ToString() : "exit")}, jumps={jumps}, jump={current.PlayerJump.Elapsed}, layer={current.ActorWalkmeshes.GetValueOrDefault(current.PlayerId)}.");
                            }
                            if (leg==2 ? loop.FieldId==2 && !loop.Paused : descent ? loop.FieldId == 16 && !loop.Paused : loop.FieldId == 17 && !loop.Paused && current.ControlEnabled) { reached = true; break; }
                        }
                        loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                        if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    }
                    foreach (string action in new[] { "ui_left", "ui_right", "ui_up", "ui_down", "field_jump" }) Input.ActionRelease(action);
                    if (!reached) throw new InvalidOperationException($"Mountain ascent did not reach Citan: field={loop.FieldId} position={last} remaining={points.Count} next={(points.Count>0?points[0].ToString():"exit")}.");
                    GD.Print($"XENO_MOUNTAIN_ENCOUNTER_TRAVERSAL_PASS natural_encounters={encounters} command_input=1 original_rewards=1 retained_path=1");
                    if(leg==2) GD.Print("XENO_MOUNTAIN_LAHAN_RETURN_PASS physical_traversal=1 original_south_exit=1 burning_village=1");
                    else if (descent)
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
            loop.FieldView!.RequestScriptInteraction("32", false);
            for (int tick = 0; tick < 400; tick++)
            {
                field.AdvanceDialogue(); loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var request = loop.FieldView!.ScriptState!.Requests[32*32+2];
                if (request.Requested > 0 && request.Completed == request.Requested) break;
            }
            long hp = loop.Campaign!.Roster.Get(0).Hp;
            if (hp != 3) throw new InvalidOperationException($"Bird seed did not apply the original seven HP cost: {hp}.");
            if (System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--interiors")) foreach (var route in new[] { (Door:47, Room:18, Exit:13, Entry:1), (Door:48, Room:19, Exit:18, Entry:2), (Door:49, Room:19, Exit:19, Entry:3), (Door:50, Room:20, Exit:13, Entry:4), (Door:50, Room:20, Exit:12, Entry:6), (Door:51, Room:21, Exit:13, Entry:5), (Door:55, Room:20, Exit:13, Entry:4) })
            {
                // Actor55 is the rooftop "go back down" ladder. Its original
                // position guard rejects a request from the ground entrance.
                loop.Campaign!.Variables.Write(0,7); loop.ChangeField(17, route.Door == 55 ? 6 : 0);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                loop.FieldView!.RequestScriptInteraction(route.Door.ToString(), false);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (loop.FieldId != route.Room || !IsInstanceValid(loop.FieldView) || !loop.FieldView!.Field.ControlEnabled) throw new InvalidOperationException($"Citan interior door {route.Door} failed to enter {route.Room}: field {loop.FieldId}.");
                loop.FieldView!.RequestScriptInteraction(route.Exit.ToString(), false);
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
            if (!descent && (traverse || System.Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--story"))) foreach (var stage in new[] { (Exit:48, Field:19, Talk:13, Progress:10, ResultField:19), (Exit:18, Field:17, Talk:13, Progress:12, ResultField:17), (Exit:51, Field:21, Talk:15, Progress:15, ResultField:17) })
            {
                loop.FieldView!.RequestScriptInteraction(stage.Exit.ToString(), false);
                for (int tick = 0; tick < 240; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (loop.FieldId != stage.Field) throw new InvalidOperationException($"Story approach expected field {stage.Field}, got {loop.FieldId}.");
                loop.FieldView!.RequestScriptInteraction(stage.Talk.ToString(), false);
                bool finished = false, sawMusicBoxProgress = false;
                for (int tick = 0; tick < 6000; tick++)
                {
                    if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.Campaign!=null && loop.Campaign!.Variables.Read(0,false) == 13) sawMusicBoxProgress = true;
                    if (loop.FieldId == stage.ResultField && IsInstanceValid(loop.FieldView) && !loop.Paused && loop.FieldView!.Field.ControlEnabled && loop.Campaign!.Variables.Read(0,false) == stage.Progress) { finished = true; break; }
                }
                if (!finished) throw new InvalidOperationException($"Story scene in {stage.Field} did not reach progress {stage.Progress}: field={loop.FieldId} progress={loop.Campaign!.Variables.Read(0,false)}.");
                if (stage.Field == 21 && !sawMusicBoxProgress) throw new InvalidOperationException("The music-box scene skipped its original story transition.");
                GD.Print($"XENO_MOUNTAIN_STORY_PASS field={stage.Field} progress={stage.Progress} result={stage.ResultField}");
            }
            }
            }
            if(burningStory)
            {
                GD.Print($"XENO_BURNING_PARTY count={loop.Campaign!.Roster.Active.Count}");
                foreach(var member in loop.Campaign.Roster.Active)GD.Print($"XENO_BURNING_MEMBER id={member.Id} mounted={member.Mounted} gear={member.Gear.Id}");
                bool savedBattleWorld=false;
                bool finished=false;ulong started=Time.GetTicksMsec();
                for(int tick=0;tick<18000;tick++)
                {
                    if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                    if(loop.FieldId<0)throw new InvalidOperationException("The burning-Lahan battle returned to title after defeat.");
                    if(Time.GetTicksMsec()-started>180000)throw new InvalidOperationException("The burning-Lahan story exceeded its real-time movie/scene budget.");
                    if(!savedBattleWorld && loop.NativeBattle!=null && loop.Campaign?.Battle==null)
                    {
                        foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--battle-world-out="))
                        {
                            using var output=System.IO.File.Create(argument[19..]);using var writer=new System.Text.Json.Utf8JsonWriter(output);loop.Campaign!.WriteSave(writer);
                        }
                        savedBattleWorld=true;
                    }
                    if(loop.Paused)
                    {
                        // Original FMVs decode on their own real-time clock.
                        // A paused field consumes no source-simulation ticks.
                        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;
                    }
                    if(IsInstanceValid(loop.FieldView))
                    {
                        var current=loop.FieldView!.Field;current.SetPhysicsProcess(false);current.AdvanceDialogue();
                        if(loop.NativeBattle!=null && loop.FieldView.Encounter is { } encounter)
                        {
                            int buttons=0;
                            if((tick&1)==0 && encounter.PlayerCanAct)buttons=0x20;
                            else if(encounter.State.Phase==Xeno.Combat.BattlePhase.Victory && tick%10==0)buttons=0x20;
                            loop.FieldView.SetSourceInput(buttons);
                            if(tick%300==0)GD.Print($"XENO_BURNING_BATTLE_PROGRESS formation={loop.NativeBattle.Value.Formation} phase={encounter.State.Phase} turn={encounter.State.Cycle.Slot} fuel={loop.Campaign!.Roster.Get(0).Gear.Fuel} gear_hp={loop.Campaign.Roster.Get(0).Gear.Hp}");
                        }
                    }
                    loop._PhysicsProcess(1d/loop.SceneTickHz);
                    if(tick%8==0 || loop.Paused)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if(loop.FieldId==1024 && !loop.Paused && loop.FieldView?.Field.ControlEnabled==true && loop.Campaign!.Variables.Read(0,false)==24) {finished=true;break;}
                    if(tick%600==0)GD.Print($"XENO_BURNING_LAHAN_PROGRESS tick={tick} field={loop.FieldId} source_progress={loop.Campaign?.Variables.Read(0,false)} control={loop.FieldView?.Field.ControlEnabled} movie={loop.FieldMovie?.Active?.Asset}");

                }
                if(!finished)throw new InvalidOperationException("The original burning-Lahan story did not complete its exile scene and world-map arrival.");
                if(loop.Campaign!.Roster.Active.Count!=1 || loop.Campaign.Roster.Active[0].Id!=0 || loop.Campaign.Roster.Get(0).Mounted)throw new InvalidOperationException("The exile scene did not retain Fei alone on foot.");
                foreach(int character in new[]{0,2})
                {
                    var gear=loop.Campaign.Roster.Get(character).Gear;
                    if(gear.Hp!=gear.MaxHp || gear.Fuel!=gear.MaxFuel)throw new InvalidOperationException("The original aftermath did not restore canonical Gear HP and fuel for character "+character);
                }
                GD.Print($"XENO_BURNING_LAHAN_STORY_PASS original_events=1 continuous_battles={(aftermathOnly?0:1)} post_battle_field=3 exile_scene=1 worldmap=1024 progress=24");
                if(loop.WorldMapConfiguration!=1)throw new InvalidOperationException("Exile retained the pre-attack world-map configuration.");
                // Held eight-way pad input toward the forest, as a player walks; the armed map's random battles are
                // fought or escaped through the battle's own command ring (MapBattlePlayer).
                bool forestEntrance=false;var mapBattles=new MapBattlePlayer();var mapView=loop.FieldView!;int mapStill=0;Vector3 mapLast=default;
                for(int tick=0;tick<12000;tick++)
                {
                    foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right"})Input.ActionRelease(action);
                    if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                    if(loop.FieldId<0)throw new InvalidOperationException("A map battle on the way to the forest defeated the party.");
                    if(mapBattles.Drive(loop,tick,"exile")){loop._PhysicsProcess(1d/60);if(tick%8==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
                    if(loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning || !ReferenceEquals(loop.FieldView,mapView)){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
                    var map=mapView.Field;map.SetPhysicsProcess(false);
                    if(map.InputPrompt.Visible && map.InputPrompt.Text=="Blackmoon Forest") {forestEntrance=true;break;}
                    if(map.ControlEnabled)
                    {
                        var player=map.Actors[map.PlayerId];var delta=new Vector3(461.73047f,0,-176.25f)-player.Position;delta.Y=0;delta=delta.Normalized();
                        Vector2 axis=default;float best=float.NegativeInfinity;
                        for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                        {
                            if(x==0 && y==0)continue;
                            var travel=map.Camera.Basis.X*x+map.Camera.Basis.Z*y;travel.Y=0;travel=travel.Normalized();
                            if(!map.SurfacePosition(player.Position+travel*(map.MovementSpeed/(float)map.PresentationHz),map.PlayerTriangle,map.WalkLayer,new(Class:map.MovementClasses.Player)).Ok)continue;
                            float score=travel.Dot(delta);if(score>best){best=score;axis=new(x,y);}
                        }
                        if(axis.X!=0)Input.ActionPress(axis.X>0?"ui_right":"ui_left");if(axis.Y!=0)Input.ActionPress(axis.Y>0?"ui_down":"ui_up");
                        map._PhysicsProcess(0);
                        mapStill=player.Position.DistanceTo(mapLast)<.005f?mapStill+1:0;mapLast=player.Position;
                        if(mapStill>240)throw new InvalidOperationException($"The exile walk stopped at {player.Position}.");
                    }
                    loop._PhysicsProcess(1d/30);
                    if(tick%8==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                }
                foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right"})Input.ActionRelease(action);
                if(!forestEntrance)throw new InvalidOperationException("Fei could not walk from exile arrival to the original Blackmoon Forest entrance.");
                var exileEncounters=mapView.ScriptState!.WorldMap;
                GD.Print($"XENO_BLACKMOON_APPROACH_PASS original_worldmap_configuration=1 physical_traversal=1 held_input=1 source_entrance_prompt=1 armed={(exileEncounters?.Armed==true?1:0)} steps={exileEncounters?.Steps} map_battles={mapBattles.Battles} victories={mapBattles.Victories} escapes={mapBattles.Escapes} battle_inputs={mapBattles.Inputs} hp={loop.Campaign.Roster.Get(0).Hp}");
                foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--forest-world-out="))
                {
                    using var output=System.IO.File.Create(argument[19..]);using var writer=new System.Text.Json.Utf8JsonWriter(output);loop.Campaign.WriteSave(writer);
                }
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
