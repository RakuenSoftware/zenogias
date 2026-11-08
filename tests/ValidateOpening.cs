using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Actual New Game through the opening battle and authored room exits.</summary>
public partial class ValidateOpening : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null; // Test host survives normal game scene retirement.
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string output = "";
            foreach (string arg in OS.GetCmdlineUserArgs()) { if (arg.StartsWith("--installation=")) assets.RootPath = arg[15..]; if (arg.StartsWith("--output=")) output = arg[9..]; }
            assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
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
            loop.ReturnToTitle(); bool selected = false;
            for (int tick = 0; tick < 200; tick++)
            {
                if (GetTree().Paused) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue; }
                if (loop.Title?.Movie != null && GetTree().CurrentScene is MovieView movie && !movie.Leaving) movie.OnFinished();
                else if (loop.FieldMovie is { Active:not null } fieldMovie) loop.FieldMovieFinished(fieldMovie.Receipt);
                else if (loop.MenuVisible && GetTree().CurrentScene is TitleScreen title) { title.Menu.GetNode<Button>("NewGame").EmitSignal(BaseButton.SignalName.Pressed); selected = true; break; }
                if (tick % 16 < 2) Input.ActionPress("ui_accept"); else Input.ActionRelease("ui_accept"); loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (!selected || loop.Title != null || loop.FieldMovie?.Active!=null) throw new InvalidOperationException("Actual New Game did not enter the prologue.");
            for (int frame = 0; frame < 4; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Input.ActionPress("ui_accept"); var routed = new HashSet<int>(); var points = new List<Vector3>(); var visited = new HashSet<int>(); int routeField = -1, battleTicks = 0; bool sawBattle = false, checkedCitizens = false; ulong lastView = 0; int viewTicks = 0;
            for (int tick = 0; tick < 12000; tick++)
            {
                if (GetTree().Paused) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue; }
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (IsInstanceValid(loop.FieldView))
                {
                    var view = loop.FieldView!; var field = view.Field; visited.Add(loop.FieldId); if (view.GetInstanceId() != lastView) { lastView = view.GetInstanceId(); viewTicks = 0; GD.Print($"OPENING_ROUTE field={loop.FieldId} battle={loop.NativeBattle!=null} tick={tick}"); }
                    viewTicks++;
                    if (output != "" && DisplayServer.GetName() != "headless" && loop.NativeBattle==null && loop.FieldId is 4 or 2 && Array.IndexOf(new[] { 30,120,240,480,900,1080,1200 }, viewTicks)>=0)
                    {
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); DirAccess.MakeDirRecursiveAbsolute(output);
                        using var image=GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(output.PathJoin($"field-{loop.FieldId}-{viewTicks}.png"));
                    }
                    if (loop.NativeBattle!=null)
                    {
                        sawBattle = true; battleTicks++; var party = loop.Campaign!.Roster.Active;
                        foreach (var rig in field.Rigs)
                        {
                            // Retail OP43 uses atan2(-dx,-dz), so native -Z must
                            // follow the shared actor heading for every model.
                            var forward = -((Node3D)rig.Value.FindChild("Gear", true, false)).GlobalBasis.Z.Normalized();
                            float heading = field.ActorHeadings.GetValueOrDefault(rig.Key);
                            var expected = new Vector3(Mathf.Sin(heading), 0, Mathf.Cos(heading));
                            if (forward.Dot(expected) < .9999f) throw new InvalidOperationException($"Gear {rig.Key} visual forward disagrees with its commanded heading at battle tick {battleTicks}.");
                        }
                        if (party.Count != 2 || party[0].Id != 0 || party[1].Id != 2 || !field.CharacterDefinitions.ContainsKey("1") || !field.Actors["1"].HasNode("Sprite")) throw new InvalidOperationException("Opening lost Citan's kernel party or sprite.");
                        if (output != "" && DisplayServer.GetName() != "headless" && Array.IndexOf(new[] { 330,600,900,1180,1450,1700,2000,2250 }, battleTicks) >= 0)
                        {
                            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); DirAccess.MakeDirRecursiveAbsolute(output); using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); if (image.SavePng(output.PathJoin($"battle-{battleTicks}.png")) != Error.Ok) throw new InvalidOperationException("Capture failed.");
                        }
                    }
                    field.SetPhysicsProcess(false);
                    if (loop.FieldId == 2 && loop.NativeBattle==null && !checkedCitizens)
                    {
                        checkedCitizens = true; if (!Mathf.IsEqualApprox(field.DefaultActorSpeed,1.875f)) throw new InvalidOperationException("Field conversion lost the retail four-unit walking step at 30 Hz."); var point = field.Actors["17"].Position; var surface = field.SurfacePosition(point, -1, field.WalkmeshLayers[0]); if (!surface.Ok || !Mathf.IsEqualApprox(point.Y, surface.Position.Y)) throw new InvalidOperationException("Burning citizen is not grounded.");
                    }
                    if (loop.FieldId == 2 && loop.NativeBattle==null) foreach (var dialogue in field.Dialogues.Values) if (((Panel)dialogue.Panel).GetThemeStylebox("panel") is not StyleBoxFlat) throw new InvalidOperationException("Pre-battle dialogue lost its border.");
                    if (loop.NativeBattle!=null) foreach (var dialogue in field.Dialogues.Values) { var panel = (Panel)dialogue.Panel; if (panel.Position.X < 0 || panel.Position.Y < 0 || panel.Position.X + panel.Size.X > 320 || panel.Position.Y + panel.Size.Y > 224) throw new InvalidOperationException("Battle dialogue escaped source coordinates."); }
                    if (tick % 15 == 0) field.AdvanceDialogue();
                    if (loop.FieldId == 1 && field.ControlEnabled)
                    {
                        var before = field.Actors["1"].Position; for (int frame = 0; frame < 10; frame++) field.MoveActor(Vector3.Left, 1.0 / 60);
                        var world = loop.Campaign!; var party = world.Roster.Active;
                        if (field.Actors["1"].Position.DistanceTo(before) <= .05f || world.Variables.Read(0,false) != 7 || party.Count != 1 || party[0].Id != 0) throw new InvalidOperationException("Lahan movement or wake-up party failed.");
                        for (int frame = 0; frame < 120; frame++) { field._PhysicsProcess(0); loop._PhysicsProcess(1.0 / 60); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (frame % 15 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                        if (!sawBattle || !visited.IsSupersetOf(new[] { 4,2,14,13,1 }) || field.CameraEye.IsZeroApprox() || field.CameraEye.DistanceTo(field.Actors["1"].Position) <= 1) throw new InvalidOperationException("Opening bypassed an authored scene or lost its camera.");
                        if (output != "" && DisplayServer.GetName() != "headless") { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(output.PathJoin("lahan-route.png")); }
                        GD.Print("XENO_CSHARP_OPENING_PASS actual_new_game=1 battle=1 painting=1 stairs=1 house_exit=1 lahan_movement=1 gear_facing=1"); loop.Paused = true; loop.FieldView = null; await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene); GetTree().Quit(); return;
                    }
                    if (loop.FieldId is 14 or 13 && field.ControlEnabled && field.Dialogues.Count == 0 && !routed.Contains(loop.FieldId))
                    {
                        routeField = loop.FieldId; Vector3 target = routeField == 14 ? new(5.24f, 0, -.4f) : field.Actors["17"].Position;
                        if (routeField == 13)
                        {
                            float nearest = float.PositiveInfinity; var original = target;
                            foreach (var value in field.WalkTriangles)
                            {
                                var tri = value; if (!tri.Walkable || tri.JumpUpHill || (tri.BlockedClasses & field.MovementClasses.Player) != 0) continue;
                                var vertices = tri.Vertices; var center = (field.WalkVertices[vertices[0]] + field.WalkVertices[vertices[1]] + field.WalkVertices[vertices[2]]) / 3; float distance = new Vector2(center.X - original.X, center.Z - original.Z).LengthSquared(); if (distance < nearest) { nearest = distance; target = center; }
                            }
                        }
                        var surface = field.SurfacePosition(target); var start = field.SurfacePosition(field.Actors["1"].Position); if (!surface.Ok || !start.Ok) throw new InvalidOperationException("Exit approach has no surface.");
                        int first = start.Triangle, finish = surface.Triangle; var queue = new Queue<int>(); queue.Enqueue(first); var parents = new Dictionary<int,int> { [first] = -1 };
                        while (queue.Count > 0 && !parents.ContainsKey(finish))
                        {
                            int at = queue.Dequeue(); foreach (var value in field.WalkTriangles[at].Neighbours)
                            {
                                int n = value; if (n < 0 || parents.ContainsKey(n)) continue; var tri = field.WalkTriangles[n]; if (!tri.Walkable || tri.JumpUpHill || (tri.BlockedClasses & field.MovementClasses.Player) != 0) continue; parents[n] = at; queue.Enqueue(n);
                            }
                        }
                        if (!parents.ContainsKey(finish)) throw new InvalidOperationException("Exit is disconnected."); var route = new List<int>(); for (int at = finish; at != first; at = parents[at]) route.Insert(0, at); points.Clear(); int previous = first;
                        foreach (int n in route) { var shared = new List<int>(); foreach (var v in field.WalkTriangles[n].Vertices) if (Array.IndexOf(field.WalkTriangles[previous].Vertices, v) >= 0) shared.Add(v); if (shared.Count != 2) throw new InvalidOperationException("Non-adjacent exit path."); points.Add((field.WalkVertices[shared[0]] + field.WalkVertices[shared[1]]) / 2); previous = n; }
                        points.Add(surface.Position); routed.Add(routeField);
                    }
                    if (field.ControlEnabled && field.Dialogues.Count == 0 && routeField == loop.FieldId && points.Count > 0)
                    {
                        var direction = points[0] - field.Actors["1"].Position; direction.Y = 0; if (direction.Length() < .05f) points.RemoveAt(0); else field.MoveActor(direction.Normalized(), Math.Min(1.0 / 60, direction.Length() / field.MovementSpeed)); if (points.Count == 0 && loop.FieldId == 13) field.RequestInteraction();
                    }
                    field._PhysicsProcess(0);
                }
                if (loop.FieldId == 13 && routed.Contains(13) && points.Count == 0 && tick % 90 == 0) loop.FieldView!.Field.RequestInteraction(); loop._PhysicsProcess(1.0 / 60); if (tick % 15 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException($"Opening stalled: field={loop.FieldId} failure={loop.Failure} progress={loop.Campaign?.Variables.Read(0,false)}");
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
