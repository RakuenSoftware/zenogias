using Godot;
using System;
using Wol.Engine;

namespace Xeno.Tests;

public partial class ValidateWell : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false); var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--installation=")) assets.RootPath = arg[15..]; assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--event=")) { int split=argument.IndexOf('=',8);assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..]; }
                else if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var manifest=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));foreach (var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=folder+"/"+entry.Value.GetProperty("file").GetString();
                }
            }
            if (assets.ResolvedAssets.TryGetValue("field.1.events.7",out var originalProgram)) assets.ResolvedAssets["field.1.events"]=originalProgram;
            loop.ChangeField(1,7);
            for (int tick = 0; tick < 160; tick++)
            {
                loop._PhysicsProcess(1.0 / 30);
                if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.SetPhysicsProcess(false); if (tick % 10 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (loop.Failure != "" || !IsInstanceValid(loop.FieldView)) throw new InvalidOperationException("Well initialization: " + loop.Failure); var field = loop.FieldView!.Field;
            // These direct movement checks own each source step. The input
            // controller must not integrate a second step during the script tick.
            field.EventControlledInput=false;
            if (field.ActorBounds["14"].Shape != Wol.Engine.World.ActorBoundsShape.Box || !Mathf.IsEqualApprox(field.Actors["14"].Position.Y, field.SurfacePosition(field.Actors["14"].Position).Position.Y)) throw new InvalidOperationException("Well trigger is not on the authored floor.");
            var approach = field.SurfacePosition(new(-1.1f,0,-.5f)); field.Actors["1"].Position = approach.Position; field.PlayerTriangle = approach.Triangle; for (int tick = 0; tick < 50; tick++) field.MoveActor(Vector3.Forward, 1.0 / 30);
            if (field.Actors["1"].Position.Z <= -1 || !field.ControlEnabled) throw new InvalidOperationException("Walking climbed the jump-only well rim.");
            var original = field.Actors["24"].Position; field.Actors["24"].Position = approach.Position; field.ActorSteering.Remove("24"); for (int tick = 0; tick < 50; tick++) field.MoveActor(Vector3.Forward, 1.0 / 30, "24"); if (field.Actors["24"].Position.Z <= -1) throw new InvalidOperationException("Villager crossed the well rim."); field.Actors["24"].Position = original; field.ActorSteering.Remove("24");
            var bucket = field.SurfacePosition(new(.2f,-.375f,-1.47f));
            foreach (int rate in new[] {30,60,120,240})
            {
                field.Actors["1"].Position = bucket.Position; field.PlayerTriangle = bucket.Triangle; for (int tick = 0; tick < rate; tick++) field.MoveActor(Vector3.Left, 1.0 / rate); if (field.Actors["1"].Position.X <= -.12f) throw new InvalidOperationException("Bucket margin crossed at " + rate);
                for (int side = 0; side < 8; side++)
                {
                    var ray = new Vector3(Mathf.Sin(side * Mathf.Pi / 4),0,Mathf.Cos(side * Mathf.Pi / 4)); var start = field.SurfacePosition(new Vector3(0,-1.359375f,6.75f) + ray * 3); if (!start.Ok) throw new InvalidOperationException("Boulder approach has no surface.");
                    field.Actors["1"].Position = start.Position; field.PlayerTriangle = start.Triangle; for (int tick = 0; tick < rate; tick++) field.MoveActor(-ray, 1.0 / rate); var point = field.Actors["1"].Position;
                    if (new Vector2(point.X, point.Z - 6.75f).Length() <= 1.8f || field.WalkTriangles[field.PlayerTriangle].JumpUpHill) throw new InvalidOperationException($"Boulder penetrated at {rate} Hz / side {side}");
                }
            }
            foreach (var physics in field.ActorPhysics.Values) if (!physics.Walkmesh) throw new InvalidOperationException("Villager bypasses fences.");
            bool allRewards = false, repeated = false; int[] rewards = { 61, 2, 602 };
            for (int visit = 0; visit < 12; visit++)
            {
                field.Actors["1"].Position = approach.Position; field.PlayerTriangle = approach.Triangle; bool entered = false, dialogue = false, completed = false;
                for (int tick = 0; tick < 700; tick++)
                {
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); if (field.ControlEnabled && !entered) field.MoveActor(Vector3.Forward, 1.0 / 30, jump: tick == 12); field._PhysicsProcess(0); loop._PhysicsProcess(1.0 / 30);

                    entered |= !field.ControlEnabled; if (field.Dialogues.Count > 0) { dialogue = true; field.AdvanceDialogue(); }
                    var request = loop.FieldView!.ScriptState!.Requests[14*32+3]; if (entered && field.ControlEnabled && request.Completed == request.Requested) { completed = true; break; } if (tick % 10 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (!entered || !completed || !dialogue || !field.Actors["1"].Visible || field.PlayerJump.Active || field.Actors["1"].Position.Z >= -4) throw new InvalidOperationException($"Well recovery/dialogue failed on visit {visit}: entered={entered} completed={completed} dialogue={dialogue} visible={field.Actors["1"].Visible} jump={field.PlayerJump.Active} position={field.Actors["1"].Position} request={loop.FieldView!.ScriptState!.Requests[14*32+3]}.");
                var world = loop.Campaign!; int flags = world.Variables.Read(712,false) & 448;
                for (int index = 0; index < 3; index++) if (world.Inventory.Quantity(rewards[index]) != ((flags & (64 << index)) != 0 ? 1 : 0)) throw new InvalidOperationException("Well duplicated or lost reward " + rewards[index]);
                GD.Print($"WELL_VISIT {visit + 1} flags={flags}"); if (allRewards) { repeated = true; break; } allRewards = flags == 448;
            }
            if (!allRewards || !repeated) throw new InvalidOperationException("Well did not exhaust all three rewards."); GD.Print("XENO_CSHARP_WELL_PASS rim=1 npc_collision=1 boulder_sides=8 rates=30,60,120,240 rewards=3 exhausted_dialogue=1"); loop.Paused = true; await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
