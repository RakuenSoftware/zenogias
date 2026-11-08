using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

public partial class ValidateLahanPresentation : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--event=")) { int split=argument.IndexOf('=',8);assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..]; }
                else if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var manifest=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));foreach (var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=folder+"/"+entry.Value.GetProperty("file").GetString();
                }
            }
            if (assets.ResolvedAssets.TryGetValue("field.1.events.7",out var original)) assets.ResolvedAssets["field.1.events"]=original;
            loop.ChangeField(1,7);
            for (int tick = 0; tick < 180; tick++) { loop._PhysicsProcess(1d / 30); if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.SetPhysicsProcess(false); if (tick % 10 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            if (loop.Failure != "" || !IsInstanceValid(loop.FieldView)) throw new InvalidOperationException(loop.Failure);
            var field = loop.FieldView!.Field; var bad = new HashSet<string>(); field._PhysicsProcess(1d / 60);
            foreach (string action in new[] { "ui_left", "ui_down", "ui_right", "ui_up" })
            {
                Input.ActionPress(action);
                for (int tick = 0; tick < 120; tick++)
                {
                    field._PhysicsProcess(1d / 60); loop._PhysicsProcess(1d / 60);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (!field.CameraScriptMode)
                    {
                        var limits = field.CameraLimits ?? throw new InvalidOperationException("Lahan has no camera bounds.");
                        var minimum = limits.Position; var maximum = limits.End; var player = field.Actors["1"].GlobalPosition;
                        if (Math.Abs(field.CameraTarget.X - Math.Clamp(player.X, minimum.X, maximum.X)) > .001f || Math.Abs(field.CameraTarget.Z - Math.Clamp(player.Z, minimum.Z, maximum.Z)) > .001f) throw new InvalidOperationException("Lahan camera stopped following inside its authored bounds.");
                    }
                    foreach (var pair in field.Actors)
                    {
                        var sprite = pair.Value.GetNodeOrNull<AnimatedSprite3D>("Sprite");
                        if (pair.Key == "1" || sprite == null || !sprite.Visible || !pair.Value.Visible || (!field.ActorSteering.TryGetValue(pair.Key,out var movement) || !movement.Walking)) continue;
                        var actor = field.Actors[pair.Key]; var surface = field.SurfacePosition(actor.Position);
                        if (surface.Ok && actor.Position.Y < surface.Position.Y - .04f && bad.Add(pair.Key)) GD.Print($"LAHAN_NPC_BELOW actor={pair.Key} position={actor.Position} surface={surface.Position} jobs={field.ActorJobs.ContainsKey(pair.Key)} steering={field.ActorSteering.ContainsKey(pair.Key)} job={field.ActorJobs.GetValueOrDefault(pair.Key)} physics={field.ActorPhysics.GetValueOrDefault(pair.Key)}");
                    }
                    if (tick % 10 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                Input.ActionRelease(action);
            }
            if (bad.Count != 0) throw new InvalidOperationException("Walking villagers are below their walkmesh.");
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--capture=") && DisplayServer.GetName() != "headless")
            {
                var surface = field.SurfacePosition(new Vector3(-1, 0, 3)); field.Actors["1"].Position = surface.Position; field.PlayerTriangle = surface.Triangle;
                var offset = field.CameraOffset;
                for (int angle = 0; angle < 4; angle++)
                {
                    field.CameraOffset = offset.Rotated(Vector3.Up, angle * Mathf.Pi / 2);
                    for (int tick = 0; tick < 20; tick++) { field._PhysicsProcess(1d / 60); loop._PhysicsProcess(1d / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(angle == 0 ? arg[10..] : arg[10..].GetBaseName() + $"-{angle}.png");
                }
            }
            GD.Print("XENO_LAHAN_PRESENTATION_PASS camera_follow=1 moving_npc_grounding=1"); loop.Paused = true;
            await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
        finally { foreach (string action in new[] { "ui_left", "ui_down", "ui_right", "ui_up" }) Input.ActionRelease(action); }
    }
}
