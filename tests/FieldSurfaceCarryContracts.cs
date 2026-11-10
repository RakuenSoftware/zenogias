using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Source flags4 0x80/0x40 (f8): the controlled body steps onto, lands on, is stopped by or passes under a
/// model surface, moves with it, and turns with a carrying one, through compiled instructions on the real renderer.</summary>
public partial class FieldSurfaceCarryContracts : Node, IFlowPresentation<XenoPresentation>
{
    private const string Entity = """{"initialized":true,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}""";
    private const double Tick = 1d / 30;
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    private FieldScene _field = null!;
    public override void _Ready()
    {
        try
        {
            _audio = new AudioDirector(); AddChild(_audio); _audio.PresentationHz = 30;
            Run();
            _audio.Free(); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    public void Present(in PresentationReceipt receipt, in XenoPresentation command)
    {
        if (command.Execute(_events.World, receipt) != Error.Ok) throw new Exception("A bound scene command failed.");
        if (receipt.Awaited && !command.OwnsCompletion && !_events.Complete(receipt)) throw new Exception("An immediate scene command lost its owner.");
    }
    public void Cancel(in PresentationReceipt receipt) { _field.CancelActorTravel(receipt); }

    private void Run()
    {
        // One walk triangle (x > z) around (40, -40); the model is a 4x4 plate whose top sits .5 above its origin.
        var field = _field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        using (var document = Json.ParseString("""
            {"schema":1,"presentation_hz":30,"objects":[{"id":0,"position":[37,0,-40],"sprite":true},{"id":1,"model":0,"position":[40,-0.3,-40]}],
             "walkmeshes":[{"vertices":[[-100,0,-100],[100,0,-100],[100,0,100],[-100,0,100]],"triangles":[{"vertices":[0,2,1]},{"vertices":[0,3,2]}]}],
             "models":[{"blocks":[{"groups":[{"texture":"","vertices":[[-2,0.5,-2],[2,0.5,-2],[2,0.5,2],[-2,0.5,-2],[2,0.5,2],[-2,0.5,2]],"uv":[[0,0],[0,0],[0,0],[0,0],[0,0],[0,0]],"colors":[[1,1,1,1],[1,1,1,1],[1,1,1,1],[1,1,1,1],[1,1,1,1],[1,1,1,1]]}]}]}]}
            """).AsGodotDictionary())
        using (var textures = new Godot.Collections.Dictionary())
            if (field.LoadField(document, textures) != Error.Ok) throw new Exception("Contract geometry did not load.");
        using var pixels = Image.CreateEmpty(2, 2, false, Image.Format.Rgba8); pixels.Fill(Colors.White); var texture = ImageTexture.CreateFromImage(pixels);
        using var definition = Json.ParseString("""{"schema":1,"frames":{"1":{"size":[2,2],"offset":[0,1]}},"animations":{},"locomotion":{"jump":{"animation":"animation.3","takeoff_ticks":4,"velocity_per_tick":0.162109375,"gravity_per_tick":0.015625}}}""").AsGodotDictionary();
        using (var animations = definition["animations"].AsGodotDictionary())
            for (int view = 0; view < 5; view++) foreach (string name in new[] { "idle", "walk", "animation.3" }) animations[name + "." + view] = Json.ParseString("""[{"frame":1,"ticks":100}]""").AsGodotArray();
        using var images = new Godot.Collections.Dictionary { ["1"] = texture };
        if (field.SetCharacter("0", definition, images) != Error.Ok) throw new Exception("The controlled body did not take its character.");
        var world = new XenoWorld(); world.Roster.AddInactive(new CharacterState(0)); world.Roster.SetActive(new[] { 0 });
        XenoSceneBindings bindings;
        using (var source = JsonDocument.Parse("""
            {"source":{"field":449,"variable_signed":{"1024":false}},"world":{"vars":{"1024":0},"entities":{"0":ENTITY,"1":SURFACE}},"catalog":[
             {"id":"turntable","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.collision_surface","args":{"actor":"1","enabled":true,"carry":true}}],"end":"complete"}]}}},
             {"id":"turn","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.rotation","args":{"actor":"1","axis":"y","radians_scale":0.0015339807878856412},"args_from":{"radians":["vars","1024"]}}],"end":"complete"}]}}},
             {"id":"plain","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.collision_surface","args":{"actor":"1","carry":false}}],"end":"complete"}]}}},
             {"id":"carry","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.collision_surface","args":{"actor":"1","carry":true}}],"end":"complete"}]}}},
             {"id":"off","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.collision_surface","args":{"actor":"1","enabled":false,"carry":false}}],"end":"complete"}]}}}]}
            """.Replace("ENTITY", Entity).Replace("SURFACE", Entity.Replace("\"flags0\":0", "\"flags0\":176"))))
        {
            bindings = new XenoSceneBindings(source.RootElement, field, _audio, static (_, _) => null);
            var catalog = source.RootElement.GetProperty("catalog"); var compiled = new FlowProgram<XenoWorld, XenoPresentation>[catalog.GetArrayLength()];
            for (int slot = 0; slot < compiled.Length; slot++) compiled[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(catalog[slot], bindings, waitSignal: slot, observerSlot: slot);
            bindings.Seal(); _events = new(world, compiled, this, bindings.ClockObservers); bindings.Field.Events = _events;
        }
        var state = bindings.Field;
        // Every installed surface actor is a model entity with source flags0 0xb0: 0x80 switches off its body cylinder only.
        // Retail 0x80084158 probes a flags4 0x80 model for every entity whose flags0 bit 0 is clear and never reads 0x80 there.
        if (state.Entities[1].Flags0 != 0xb0 || field.ActorPhysics["1"].Collision != false) throw new Exception("The surface fixture lost the installed model flags.");
        if (field.AttachPlayer("0", field.WalkmeshLayers[0], 0) != Error.Ok) throw new Exception("The controller could not attach its body.");
        field.ControlEnabled = true; field.CameraScriptMode = true;
        var body = field.Actors["0"]; var plate = field.Actors["1"]; var centre = new Vector3(40, 0, -40);
        static bool Near(float left, float right) => Math.Abs(left - right) < .002f;
        void Place(float x, float z = -40) { field.SetActorPosition("0", new(x, 0, z)); field.PlayerTriangle = 0; field.MoveActor(Vector3.Zero, Tick); }
        void Walk(Vector3 direction, int ticks) { for (int tick = 0; tick < ticks; tick++) field.MoveActor(direction, Tick); }
        void Flow(int slot) { _events.Start(slot); _events.Drain(); if (_events.Status(slot) != FlowStatus.Complete) throw new Exception("A surface instruction did not complete."); }
        void Turn(int angle) { state.Variables.Write(1024, angle); Flow(1); }
        void Lift(float top) { var position = plate.Position; position.Y = top - .5f; field.SetActorPosition("1", position); }

        // Without the flag the model is scenery: the body walks through it on the walk surface.
        Walk(Vector3.Right, 60);
        if (!Near(body.Position.X, 42) || body.Position.Y != 0 || field.PlayerSupport != "") throw new Exception("An unflagged model changed the walk: " + body.Position);

        // 0x80|0x40. A top more than a step above the feet stops the body at the model's edge; one clearing the head lets it pass.
        Flow(0);
        if (!field.ActorCollisionSurfaces.Contains("1") || !field.ActorCarrySurfaces.Contains("1")) throw new Exception("The surface flags did not reach the renderer.");
        Lift(1); Place(37); Walk(Vector3.Right, 60);
        if (body.Position.X >= 38 || body.Position.X < 37.9f || body.Position.Y != 0 || field.PlayerSupport != "") throw new Exception("A raised surface did not stop the body at its edge: " + body.Position);
        // Retail 80084158 skips only a disabled entity (flags0 bit 0): its model is no surface, whatever is drawn.
        state.Entities[1].Flags0 |= 1; Walk(Vector3.Right, 60);
        if (body.Position.X < 42 || body.Position.Y != 0 || field.PlayerSupport != "") throw new Exception("A disabled entity's surface stopped the body: " + body.Position);
        state.Entities[1].Flags0 &= ~1u; Place(37); Walk(Vector3.Right, 60);
        if (body.Position.X >= 38 || body.Position.Y != 0) throw new Exception("An enabled surface did not stop the body again: " + body.Position);
        plate.Visible = false; Place(37); Walk(Vector3.Right, 60); plate.Visible = true;
        if (body.Position.X >= 38 || body.Position.Y != 0) throw new Exception("An undrawn but enabled surface let the body through: " + body.Position);
        Lift(4.5f); Walk(Vector3.Right, 60);
        if (body.Position.X < 42 || body.Position.Y != 0 || field.PlayerSupport != "") throw new Exception("The body did not pass under a surface above its head: " + body.Position);

        // A top within a step is climbed and becomes the ground.
        Lift(.2f); Place(37); Walk(Vector3.Right, 24);
        if (!Near(body.Position.X, 39) || !Near(body.Position.Y, .2f) || field.PlayerSupport != "1") throw new Exception("The body did not step onto the surface: " + body.Position + " on '" + field.PlayerSupport + "'");

        // The standing body turns with the surface: it stays on the same point of the model.
        Vector3 Mounted(Vector3 local) => ((MeshInstance3D)FindMesh(plate)).GlobalTransform * local;
        var local = new Vector3(body.Position.X - 40, .5f, body.Position.Z + 40); float heading = field.ActorHeadings.GetValueOrDefault("0");
        Turn(1024); field.MoveActor(Vector3.Zero, Tick);
        if (!body.Position.IsEqualApprox(new(40, .2f, -39)) || body.Position.DistanceTo(Mounted(local)) > .002f) throw new Exception("A quarter turn did not carry the body: " + body.Position + " model point " + Mounted(local));
        float furthest = 0;
        for (int angle = 1024; angle <= 4096 + 512; angle += 32)
        {
            Turn(angle & 0xfff); field.MoveActor(Vector3.Zero, Tick);
            furthest = Math.Max(furthest, Math.Abs(new Vector2(body.Position.X - 40, body.Position.Z + 40).Length() - 1));
        }
        if (furthest > .002f || body.Position.DistanceTo(Mounted(local)) > .01f || field.PlayerSupport != "1" || !Near(body.Position.Y, .2f)) throw new Exception("A full turn drifted the body: " + body.Position + " radius error " + furthest);
        if (field.ActorHeadings.GetValueOrDefault("0") != heading) throw new Exception("The turn changed the body's facing.");

        // Walking re-measures the distance: the pad still moves the body across the turning surface.
        float before = new Vector2(body.Position.X - 40, body.Position.Z + 40).Length();
        var outward = (body.Position - new Vector3(40, body.Position.Y, -40)).Normalized();
        Turn(544 + 16); field.MoveActor(outward, Tick);
        float after = new Vector2(body.Position.X - 40, body.Position.Z + 40).Length();
        if (!Near(after - before, field.MovementSpeed * (float)Tick) || field.PlayerSupport != "1") throw new Exception("Walking on a turning surface lost the pad step: " + (after - before));

        // The surface's own travel and height carry the body too.
        var rest = body.Position; field.SetActorPosition("1", plate.Position + new Vector3(.5f, .3f, -.25f)); field.MoveActor(Vector3.Zero, Tick);
        if (!body.Position.IsEqualApprox(rest + new Vector3(.5f, .3f, -.25f)) || field.PlayerSupport != "1") throw new Exception("A moving surface left the body behind: " + body.Position + " from " + rest);
        field.SetActorPosition("1", new(40, -.3f, -40)); field.MoveActor(Vector3.Zero, Tick);

        // 0x80 alone still carries travel but does not turn its rider.
        Flow(2); rest = body.Position; Turn(1200); field.MoveActor(Vector3.Zero, Tick);
        if (!body.Position.IsEqualApprox(rest) || field.PlayerSupport != "1" || !field.ActorCollisionSurfaces.Contains("1")) throw new Exception("A plain surface turned its rider: " + body.Position);
        Flow(3); Turn(1300); field.MoveActor(Vector3.Zero, Tick);
        if (body.Position.IsEqualApprox(rest)) throw new Exception("Restoring the turn flag did not carry the body.");

        // A surface level with the walk surface is stood on but carries nothing.
        Lift(.1f); field.MoveActor(Vector3.Zero, Tick); field.MoveActor(Vector3.Zero, Tick); rest = body.Position;
        Turn(2000); field.MoveActor(Vector3.Zero, Tick);
        if (!Near(body.Position.Y, .1f) || field.PlayerSupport != "" || !body.Position.IsEqualApprox(rest)) throw new Exception("A flush surface carried the body: " + body.Position + " on '" + field.PlayerSupport + "'");

        // Walking off returns to the walk surface.
        Lift(.2f); Turn(0); Place(39); if (field.PlayerSupport != "1") throw new Exception("The body did not remount.");
        Walk(Vector3.Left, 24);
        if (!Near(body.Position.X, 37) || body.Position.Y != 0 || field.PlayerSupport != "") throw new Exception("The body did not step off: " + body.Position);

        // A top too high to climb is reached by jumping: the falling body lands on it and is then carried.
        Lift(.6f); Place(36.6f); Walk(Vector3.Right, 30);
        if (body.Position.X >= 38 || body.Position.Y != 0) throw new Exception("The body climbed a surface above its step: " + body.Position);
        Place(36.6f); field.MoveActor(Vector3.Right, Tick, jump: true); float peak = 0; int airborne = 1;
        while (field.PlayerJump.Active && airborne < 90) { field.MoveActor(Vector3.Right, Tick); peak = Math.Max(peak, body.Position.Y); airborne++; }
        field.MoveActor(Vector3.Zero, Tick);
        if (field.PlayerJump.Active || peak <= .6f || !Near(body.Position.Y, .6f) || body.Position.X <= 38 || field.PlayerSupport != "1") throw new Exception("The jump did not land on the surface: " + body.Position + " peak " + peak + " ticks " + airborne);
        rest = body.Position; Turn(1024); field.MoveActor(Vector3.Zero, Tick);
        var expected = centre + (rest - centre).Rotated(Vector3.Up, Mathf.Pi / 2); expected.Y = .6f;
        if (!body.Position.IsEqualApprox(expected)) throw new Exception("The landed body was not carried: " + body.Position + " expected " + expected);

        // The carried step allocates nothing.
        long bytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 4096; repeat++) { field.RotateActor("1", Vector3.Axis.Y, .001f); field.MoveActor(Vector3.Zero, Tick); }
            bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        }
        if (bytes != 0 || field.PlayerSupport != "1") throw new Exception("Carrying the body allocates: " + bytes);

        // Clearing 0x80 drops the body back to the walk surface.
        Flow(4); field.MoveActor(Vector3.Zero, Tick);
        if (field.ActorCollisionSurfaces.Contains("1") || field.ActorCarrySurfaces.Contains("1") || field.PlayerSupport != "" || body.Position.Y != 0) throw new Exception("A cleared surface kept the body: " + body.Position);
        state.Events = null; field.Free();
        GD.Print("XENO_FIELD_SURFACE_CARRY_CONTRACT_OK runtime_bytes=", bytes, " scenery=1 installed_flags=1 blocked=1 hidden=1 pass_under=1 step_on=1 quarter_turn=1 full_turn_radius=1 facing_kept=1 walk_on_turn=1 travel=1 plain_surface=1 flush=1 step_off=1 jump_landing=1 cleared=1");
    }
    private static Node FindMesh(Node node)
    {
        if (node is MeshInstance3D) return node;
        foreach (var child in node.GetChildren()) { var found = FindMesh(child); if (found != null) return found; }
        return null!;
    }
}
