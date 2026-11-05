using Godot;
using System;
using Wol.Engine;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Original Lahan side-room events, stair transitions and allowance persistence.</summary>
public partial class ValidateLahanInteriors : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.BackgroundEvents = false;
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--assets-root=")) { assets.RootPath = arg[14..]; assets.ReloadAssets(); }
            if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            using var program = Json.ParseString(FileAccess.GetFileAsString(assets.ResolvedAssets["field.7.events"].AsString())).AsGodotDictionary();
            loop.State = new() { ["world"] = program["world"].AsGodotDictionary().Duplicate(true) };
            loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"] = 7;
            loop.State["world"].AsGodotDictionary()["gold"] = 0;
            loop.ChangeField(7);
            var scenes = GetNode<SceneManager>("/root/SceneManager");
            for (int tick = 0; tick < 900; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field._PhysicsProcess(1d / 30); }
                loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (tick > 120 && IsInstanceValid(loop.FieldView) && !loop.Paused && !scenes.IsTransitioning && loop.FieldView!.Field.ControlEnabled) break;
            }
            for (int conversation = 0; conversation < 3; conversation++)
            {
                if (conversation != 1 && DisplayServer.GetName() != "headless") foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--capture="))
                {
                    for (int frame = 0; frame < 30; frame++) { loop.FieldView!.Field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                    var field = loop.FieldView!.Field;
                    var player = field.Actors[field.PlayerId].GlobalPosition;
                    if (field.CameraScriptMode || field.CameraTarget.DistanceTo(player + new Vector3(0, .5f, 0)) > .001f || Math.Abs(field.Camera.UnprojectPosition(player).X - GetViewport().GetVisibleRect().Size.X / 2) > 1) throw new InvalidOperationException("Room camera is not following the playable Fei.");
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(arg[10..] + $"-{loop.FieldId}.png");
                }
                string actor = conversation == 0 ? "3" : "2", request = actor + ".2";
                int expectedRequest = loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()[request].AsGodotDictionary()["requested"].AsInt32() + 1;
                loop.FieldInteractionRequested(actor, false); bool completed = false;
                for (int tick = 0; tick < 2400; tick++)
                {
                    var field = loop.FieldView!.Field; field.AdvanceDialogue(); field._PhysicsProcess(1d / 30); loop._PhysicsProcess(1d / 30);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()[request].AsGodotDictionary()["completed"].AsInt32() == expectedRequest && field.ControlEnabled && field.Dialogues.Count == 0) { completed = true; break; }
                }
                if (!completed) throw new InvalidOperationException($"Original room conversation did not finish: {conversation}.");
                int gold = loop.State["world"].AsGodotDictionary()["gold"].AsInt32();
                if (gold != (conversation == 0 ? 0 : 120)) throw new InvalidOperationException($"Original room reward changed: conversation={conversation}, gold={gold}.");
                if (conversation != 0 && (loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["706"].AsInt32() & 128) == 0) throw new InvalidOperationException("Allowance did not set its original one-time flag.");
                if (conversation == 2) continue;
                var down = new[] { new Vector3(2.1f, 0, -2.3f), new Vector3(2.46875f, 0, -1.890625f) };
                var routes = conversation == 0
                    ? new[] { (Source: 7, Target: 8, Points: new[] { new Vector3(-1.55f, 0, .15f), new Vector3(-.65f, 0, -1.2f), new Vector3(-.1f, 0, -2.2f), new Vector3(1.15f, 0, -2.65f), new Vector3(1.8f, 0, -2.6f), down[0], down[1] }) }
                    : new[] { (Source: 8, Target: 7, Points: new[] { new Vector3(2.8f, 0, -.7f), new Vector3(2.1f, 0, -1.5f), new Vector3(1.46875f, 0, -2.09375f) }), (Source: 7, Target: 8, Points: down) };
                foreach (var route in routes)
                {
                    bool arrived = false; int waypoint = 0;
                    for (int tick = 0; tick < 1200; tick++)
                    {
                        if (IsInstanceValid(loop.FieldView))
                        {
                            var field = loop.FieldView!.Field; field.SetPhysicsProcess(false);
                            if (loop.FieldId == route.Source && field.ControlEnabled)
                            {
                                var direction = route.Points[waypoint] - field.Actors[field.PlayerId].Position; direction.Y = 0;
                                if (direction.Length() < .12f && waypoint + 1 < route.Points.Length) waypoint++;
                                field.MoveActor(direction.Normalized(), 1d / 30);
                            }
                            if (!loop.Paused) field._PhysicsProcess(1d / 30);
                        }
                        loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                        if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        if (loop.FieldId == route.Target && IsInstanceValid(loop.FieldView) && !loop.Paused && !scenes.IsTransitioning && loop.FieldView!.Field.ControlEnabled) { arrived = true; break; }
                    }
                    if (!arrived) throw new InvalidOperationException($"Walking through the original stairs failed: {route.Source}->{route.Target}, field={loop.FieldId}, position={loop.FieldView!.Field.Actors[loop.FieldView.Field.PlayerId].Position}.");
                }
            }
            GD.Print("XENO_LAHAN_INTERIORS_PASS poor_rps_refused=1 original_stairs=1 allowance=120 repeat_reward_prevented=1 reentry=1 source_flag=1");
            loop.Paused = true; await scenes.RetireRenderedNode(loop.FieldView!); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
