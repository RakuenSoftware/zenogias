using Godot;
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Surface push (7f, fe 39), reversed controls (fe d9), control transfer (fe b6), movement-class flags (f8),
/// the follow camera's held height (fe 25) and the deathblow campaign flag (fe d1), run through compiled
/// instructions on the real scene owner.</summary>
public partial class PlayerControlContracts : Node, IFlowPresentation<XenoPresentation>
{
    private const string Entity = """{"initialized":true,"enabled":true,"update_tick":0,"flags0":FLAGS,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}""";
    private const string Square = """[[-100,0,-100],[100,0,-100],[100,0,100],[-100,0,100]]""";
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    private FieldScene _field = null!;
    public override void _Ready()
    {
        try
        {
            _audio = new AudioDirector(); AddChild(_audio); _audio.PresentationHz = 30;
            SurfacePush(); ReversedControls(); ControlTransfer(); MovementClass(); CameraHeight(); Deathblows();
            GD.Print("XENO_PLAYER_CONTROL_CONTRACT_OK surface_push=1 reversed_controls=1 control_transfer=1 movement_class=1 camera_height=1 deathblows=1");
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

    private static string Body(uint flags) => Entity.Replace("FLAGS", flags.ToString());
    private FieldScene Scene(string geometry)
    {
        var field = _field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        using var document = Json.ParseString(geometry).AsGodotDictionary(); using var textures = new Godot.Collections.Dictionary();
        if (field.LoadField(document, textures) != Error.Ok) throw new Exception("Contract geometry did not load."); return field;
    }
    private XenoSceneBindings Bind(string program, FieldScene field, XenoWorld world, System.Collections.Generic.IReadOnlyDictionary<int, string>? party = null)
    {
        using var source = JsonDocument.Parse(program); var root = source.RootElement;
        var bindings = new XenoSceneBindings(root, field, _audio, static (_, _) => null, partyActors: party);
        var catalog = root.GetProperty("catalog"); var compiled = new FlowProgram<XenoWorld, XenoPresentation>[catalog.GetArrayLength()];
        for (int slot = 0; slot < compiled.Length; slot++) compiled[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(catalog[slot], bindings, waitSignal: slot, observerSlot: slot);
        bindings.Seal(); _events = new(world, compiled, this, bindings.ClockObservers); bindings.Field.Events = _events; return bindings;
    }
    private static XenoWorld World(params int[] party)
    {
        var world = new XenoWorld(); foreach (int id in party) world.Roster.AddInactive(new CharacterState(id)); world.Roster.SetActive(party);foreach(var fielded in world.Roster.Active)fielded.Available=true; return world;
    }
    private static string Flow(string id, string transition) => "{\"id\":\"" + id + "\",\"entry\":\"start\",\"nodes\":{\"start\":{\"transitions\":[{\"automatic\":true," + transition + ",\"end\":\"complete\"}]}}}";
    private static string Update(string actor) => Flow("update" + actor, "\"commands\":[{\"type\":\"actor.update\",\"args\":{\"actor\":\"" + actor + "\",\"continuous\":true}}]");
    private static bool Near(float left, float right) => Math.Abs(left - right) < .001f;
    private void Run(int flow) { _events.Start(flow); _events.Drain(); }

    /// <summary>80082620: a pushing triangle carries the body at its material's speed and direction; fe 39 scales the
    /// speed (800b218c) and 7f turns the direction (800b2178). Pad walking is not scaled.</summary>
    private void SurfacePush()
    {
        // Triangle 0 (x > z) pushes a grounded body at 4 source units per frame (1.875 units per second) along +X.
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[40,0,-40],"sprite":true},{"id":1,"position":[60,0,-20],"sprite":true},{"id":2,"position":[70,0,-20],"sprite":true},{"id":3,"position":[80,0,-20],"sprite":true},{"id":4,"position":[90,0,-20],"sprite":true}],"walkmeshes":[{"vertices":SQUARE,"triangles":[{"vertices":[0,2,1],"surface_push":{"speed":1.875,"heading":1.5707963267948966,"grounded":true,"airborne":false}},{"vertices":[0,3,2]}]}]}""".Replace("SQUARE", Square));
        var world = World(0);
        var bindings = Bind("""{"source":{"field":500,"variable_signed":{"1024":true}},"world":{"vars":{"1024":8192},"entities":{"0":ENTITY,"1":ENTITY,"2":DISABLED,"3":EXCLUDED,"4":ENTITY}},"catalog":[UPDATE,HALF,BOUND,TURN,UNIT]}"""
            .Replace("ENTITY", Body(0)).Replace("DISABLED", Body(1)).Replace("EXCLUDED", Body(0x10000)).Replace("UPDATE", Update("0"))
            .Replace("HALF", Flow("half", """ "effects":[{"op":"set","path":["presentation","surface_push","scale"],"value":2048}] """))
            .Replace("BOUND", Flow("bound", """ "effects":[{"op":"copy","path":["presentation","surface_push","scale"],"value_path":["vars","1024"]}] """))
            .Replace("TURN", Flow("turn", """ "effects":[{"op":"set","path":["presentation","surface_push","heading"],"value":1024}] """))
            .Replace("UNIT", Flow("unit", """ "effects":[{"op":"set","path":["presentation","surface_push","scale"],"value":4096},{"op":"set","path":["presentation","surface_push","heading"],"value":0}] """)), field, world);
        var state = bindings.Field;
        if (state.SurfacePushScale != 0x1000 || state.SurfacePushHeading != 0 || field.SurfacePushScale != 1 || field.SurfacePushHeading != 0) throw new Exception("A new field did not start with the unit push scale and no heading offset.");
        if (field.AttachPlayer("0", field.WalkmeshLayers[0], 0) != Error.Ok) throw new Exception("The controller could not attach its body.");
        field.ControlEnabled = true; field.CameraScriptMode = true; field.Camera.GlobalTransform = Transform3D.Identity;
        Vector3 Carry(int buttons, Vector3 start, int triangle)
        {
            field.SetActorPosition("0", start); field.PlayerTriangle = triangle;
            for (int tick = 0; tick < 30; tick++) { state.Input.SetButtons(buttons); Run(0); field.AdvancePresentation(); state.Input.Pressed = 0; }
            return field.Actors["0"].Position - start;
        }
        var pushing = new Vector3(40, 0, -40); var still = new Vector3(-40, 0, 40);
        state.Entities[2].Enabled = false; state.Entities[4].Flags4 = 0x200;
        var rest = Carry(0, pushing, 0); if (!Near(rest.X, 1.875f) || !Near(rest.Z, 0)) throw new Exception("A pushing triangle did not carry the standing body: " + rest);
        // 80081234: every enabled body is pushed; flags0 0x1 / 0x10000 and flags4 & 0x600 == 0x200 bodies are not.
        if (!Near(field.Actors["1"].Position.X, 61.875f) || !Near(field.Actors["1"].Position.Z, -20)) throw new Exception("A pushing triangle did not carry a standing bystander: " + field.Actors["1"].Position);
        if (field.Actors["2"].Position.X != 70 || field.Actors["3"].Position.X != 80 || field.Actors["4"].Position.X != 90) throw new Exception("A disabled or excluded body was pushed: " + field.Actors["2"].Position + field.Actors["3"].Position + field.Actors["4"].Position + " " + state.Entities[2].Flags0 + " " + state.Entities[4].Flags4);
        var plain = Carry(0, still, 1); if (!plain.IsZeroApprox()) throw new Exception("A plain triangle moved the standing body: " + plain);
        var walk = Carry(0x2000, pushing, 0); if (!Near(walk.X, field.MovementSpeed + 1.875f)) throw new Exception("The push did not add to the pad walk: " + walk);
        Run(1); var half = Carry(0, pushing, 0);
        if (state.SurfacePushScale != 0x800 || !Near(half.X, .9375f)) throw new Exception("fe 39 did not halve the push: " + half);
        var scaledWalk = Carry(0x2000, still, 1); if (!Near(scaledWalk.X, field.MovementSpeed)) throw new Exception("The push scale changed the pad walk: " + scaledWalk);
        Run(2); var twice = Carry(0, pushing, 0);
        if (state.SurfacePushScale != 0x2000 || !Near(twice.X, 3.75f)) throw new Exception("A bound scale did not double the push: " + twice);
        state.Variables.Write(1024, unchecked((ushort)-4096)); Run(2); var back = Carry(0, pushing, 0);
        if (state.SurfacePushScale != -0x1000 || !Near(back.X, -1.875f)) throw new Exception("A negative scale did not reverse the push: " + back);
        // 7f: 0x400 added to direction 0 gives the step (cos, -sin) = (0, -1).
        Run(4); Run(3); var turned = Carry(0, pushing, 0);
        if (state.SurfacePushHeading != 0x400 || !Near(turned.X, 0) || !Near(turned.Z, -1.875f)) throw new Exception("7f did not turn the push a quarter: " + turned);
        Run(4); long bytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            field.SetActorPosition("0", pushing); field.PlayerTriangle = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 1024; repeat++) { state.Input.SetButtons(repeat % 2 == 0 ? 0 : 0x8000); Run(0); field.AdvancePresentation(); state.Input.Pressed = 0; }
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        if (bytes != 0) throw new Exception("Surface pushing allocates: " + bytes);
        state.Events = null; field.Free();
        GD.Print("XENO_SURFACE_PUSH_PASS runtime_bytes=", bytes, " updates=1024 standing_carry=1 bystander_carried=1 disabled_bodies_still=1 plain_triangle_still=1 adds_to_walk=1 literal_half=1 bound_double=1 negative_reverses=1 walk_unscaled=1 heading_quarter_turn=1");
    }

    /// <summary>fe d9: a nonzero byte turns every pad heading by half a turn (table 800adf88).</summary>
    private void ReversedControls()
    {
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[40,0,-40],"sprite":true}],"walkmeshes":[{"vertices":SQUARE,"triangles":[{"vertices":[0,2,1]},{"vertices":[0,3,2]}]}]}""".Replace("SQUARE", Square));
        var world = World(0);
        var bindings = Bind("""{"source":{"field":537,"variable_signed":{}},"world":{"vars":{},"entities":{"0":ENTITY}},"catalog":[UPDATE,ON,OFF]}"""
            .Replace("ENTITY", Body(0)).Replace("UPDATE", Update("0"))
            .Replace("ON", Flow("on", """ "effects":[{"op":"set","path":["input","reversed"],"value":1}] """))
            .Replace("OFF", Flow("off", """ "effects":[{"op":"set","path":["input","reversed"],"value":0}] """)), field, world);
        var state = bindings.Field;
        if (state.ControlsReversed != 0) throw new Exception("A new field started with reversed controls.");
        if (field.AttachPlayer("0", field.WalkmeshLayers[0], 0) != Error.Ok) throw new Exception("The controller could not attach its body.");
        field.ControlEnabled = true; field.CameraScriptMode = true; field.Camera.GlobalTransform = Transform3D.Identity;
        Vector3 Walk(int buttons)
        {
            var start = new Vector3(40, 0, -40); field.SetActorPosition("0", start); field.PlayerTriangle = 0;
            for (int tick = 0; tick < 30; tick++) { state.Input.SetButtons(buttons); Run(0); field.AdvancePresentation(); state.Input.Pressed = 0; }
            return field.Actors["0"].Position - start;
        }
        float unit = field.MovementSpeed;
        var right = Walk(0x2000); var up = Walk(0x1000);
        if (!Near(right.X, unit) || !Near(right.Z, 0) || !Near(up.Z, -unit) || !Near(up.X, 0)) throw new Exception("The plain pad did not walk right and up: " + right + " " + up);
        Run(1); var reversedRight = Walk(0x2000); var reversedUp = Walk(0x1000); var diagonal = Walk(0x3000);
        if (state.ControlsReversed != 1 || !Near(reversedRight.X, -unit) || !Near(reversedRight.Z, 0) || !Near(reversedUp.Z, unit)) throw new Exception("fe d9 did not turn the pad headings half a turn: " + reversedRight + " " + reversedUp);
        if (!(diagonal.X < -.5f && diagonal.Z > .5f)) throw new Exception("A reversed diagonal did not walk away from both directions: " + diagonal);
        var run = Walk(0x2040); if (!Near(run.X, -2 * unit)) throw new Exception("Reversed controls lost the run speed: " + run);
        if (!Walk(0).IsZeroApprox()) throw new Exception("Reversed controls moved an idle pad.");
        Run(2); var restored = Walk(0x2000); if (state.ControlsReversed != 0 || !Near(restored.X, unit)) throw new Exception("Clearing the byte did not restore the pad: " + restored);
        state.Events = null; field.Free();
        GD.Print("XENO_REVERSED_CONTROLS_PASS field_default=0 right_left=1 up_down=1 diagonal=1 run_kept=1 idle_still=1 restored=1");
    }

    /// <summary>fe b6: another actor becomes the pad-controlled, camera-followed body; flags0 0x01004000 leaves every actor.</summary>
    private void ControlTransfer()
    {
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[40,0,-40],"sprite":true},{"id":1,"position":[60,0,-20],"sprite":true},{"id":2,"position":[0,0,0],"sprite":true}],"walkmeshes":[{"vertices":SQUARE,"triangles":[{"vertices":[0,2,1]},{"vertices":[0,3,2]}]}]}""".Replace("SQUARE", Square));
        var world = World(0, 2); var actors = new System.Collections.Generic.Dictionary<int, string> { [0] = "0", [2] = "1" };
        string dispatch = """
            {"id":"slot","entry":"start","nodes":{"start":{"transitions":[
            {"automatic":true,"when":{"path":["party_actors","SLOT"],"value":0},"commands":[{"type":"actor.control","args":{"actor":"0"}}],"end":"complete"},
            {"automatic":true,"when":{"path":["party_actors","SLOT"],"value":1},"commands":[{"type":"actor.control","args":{"actor":"1"}}],"end":"complete"},
            {"automatic":true,"when":{"path":["party_actors","SLOT"],"value":2},"commands":[{"type":"actor.control","args":{"actor":"2"}}],"end":"complete"},
            {"automatic":true,"end":"complete"}]}}}
            """;
        var bindings = Bind("""{"source":{"field":321,"variable_signed":{}},"world":{"vars":{},"entities":{"0":LEADER,"1":FOLLOWER,"2":OTHER}},"catalog":[UPDATE0,UPDATE1,SECOND,FIRST,THIRD,LITERAL]}"""
            .Replace("LEADER", Body(0x4000)).Replace("FOLLOWER", Body(0x01000000)).Replace("OTHER", Body(0x01000000))
            .Replace("UPDATE0", Update("0")).Replace("UPDATE1", Update("1"))
            .Replace("SECOND", dispatch.Replace("SLOT", "1")).Replace("FIRST", dispatch.Replace("SLOT", "0").Replace("\"slot\"", "\"first\"")).Replace("THIRD", dispatch.Replace("SLOT", "2").Replace("\"slot\"", "\"third\""))
            .Replace("LITERAL", Flow("literal", """ "commands":[{"type":"actor.control","args":{"actor":"2"}}] """)), field, world, actors);
        var state = bindings.Field;
        if (field.AttachPlayer("0", field.WalkmeshLayers[0], 0) != Error.Ok || field.FollowCamera("2") != Error.Ok) throw new Exception("The controller could not attach its body.");
        field.ControlEnabled = true; field.CameraScriptMode = true; field.Camera.GlobalTransform = Transform3D.Identity;
        void Pad(int buttons, int ticks) { for (int tick = 0; tick < ticks; tick++) { state.Input.SetButtons(buttons); Run(0); Run(1); field.AdvancePresentation(); state.Input.Pressed = 0; } }
        var first = field.Actors["0"].Position; var second = field.Actors["1"].Position;
        Pad(0x2000, 30);
        if (!Near(field.Actors["0"].Position.X - first.X, field.MovementSpeed) || field.Actors["1"].Position != second) throw new Exception("The party leader did not start with the pad.");
        Run(2);
        if (field.PlayerId != "1" || field.CameraFollowId != "" || state.Entities[0].Flags0 != 0 || state.Entities[1].Flags0 != 0x4000 || (state.Entities[2].Flags0 & 0x01004000) != 0) throw new Exception("fe b6 did not hand control and the flags to party slot 1's actor: " + field.PlayerId);
        first = field.Actors["0"].Position; second = field.Actors["1"].Position; Pad(0x2000, 30);
        if (!Near(field.Actors["1"].Position.X - second.X, field.MovementSpeed) || field.Actors["0"].Position != first) throw new Exception("The pad did not move the new body alone: " + field.Actors["1"].Position);
        // The former leader's own controller instruction marks it as a follower again (8009f9bc).
        if ((state.Entities[0].Flags0 & 0x01004000) != 0x01000000 || state.Entities[1].Flags0 != 0x4000) throw new Exception("The former leader did not become a follower.");
        // An empty party slot leaves control where it is.
        Run(4); if (field.PlayerId != "1" || state.Entities[1].Flags0 != 0x4000) throw new Exception("An empty party slot took control.");
        Run(3); if (field.PlayerId != "0" || (state.Entities[0].Flags0 & 0x01004000) != 0x4000 || state.Entities[1].Flags0 != 0) throw new Exception("Control did not return to party slot 0's actor.");
        Run(5); if (field.PlayerId != "2" || state.Entities[2].Flags0 != 0x4000 || state.Entities[0].Flags0 != 0) throw new Exception("A literal actor did not take control.");
        using (var missing = JsonDocument.Parse("""{"type":"actor.control","args":{"actor":"9"},"await":false}"""))
        {
            bool rejected = false; try { bindings.BindPresentation(missing.RootElement, default); } catch (ArgumentException) { rejected = true; }
            if (!rejected) throw new Exception("A missing controlled actor bound.");
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 1024; repeat++) { Run(2); Run(3); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before; if (bytes != 0) throw new Exception("Control transfer allocates: " + bytes);
        state.Events = null; field.Free();
        GD.Print("XENO_CONTROL_TRANSFER_PASS runtime_bytes=", bytes, " repeat=1024 party_slot_dispatch=1 pad_moves_new_body=1 flags_moved=1 former_leader_follows=1 camera_follows_new_body=1 empty_slot_ignored=1 literal_actor=1 rejected_missing_actor=1");
    }

    /// <summary>f8 on flags0 0x200/0x400: the body's movement class is (flags0 >> 8) & 7, tested against a triangle's blocked classes.</summary>
    private void MovementClass()
    {
        // Triangle 1 (x < z) blocks class 4, the on-foot party body.
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[1,0,-1],"sprite":true}],"walkmeshes":[{"vertices":SQUARE,"triangles":[{"vertices":[0,2,1],"neighbours":[1,-1,-1]},{"vertices":[0,3,2],"neighbours":[-1,-1,0],"blocked_classes":4}]}]}""".Replace("SQUARE", Square));
        var world = World(0);
        string physics = """ "commands":[{"type":"actor.physics","args":{"actor":"0"},"args_from":{"movement_class":["entities","0","movement_class"]}}] """;
        var bindings = Bind("""{"source":{"field":131,"variable_signed":{}},"world":{"vars":{},"entities":{"0":ENTITY}},"catalog":[UPDATE,FOOT,CLEAR]}"""
            .Replace("ENTITY", Body(0x24000)).Replace("UPDATE", Update("0"))
            .Replace("FOOT", Flow("foot", """ "effects":[{"op":"math","path":["entities","0","flags0"],"operator":"bit_or","value":1024,"bits":32,"signed":false}], """ + physics))
            .Replace("CLEAR", Flow("clear", """ "effects":[{"op":"math","path":["entities","0","flags0"],"operator":"bit_or","value":256,"bits":32,"signed":false},{"op":"math","path":["entities","0","flags0"],"operator":"bit_and","value":-1025,"bits":32,"signed":false}], """ + physics)), field, world);
        var state = bindings.Field;
        if (field.AttachPlayer("0", field.WalkmeshLayers[0], 0) != Error.Ok) throw new Exception("The controller could not attach its body.");
        field.ControlEnabled = true; field.CameraScriptMode = true; field.Camera.GlobalTransform = Transform3D.Identity;
        int Cross()
        {
            field.SetActorPosition("0", new(1, 0, -1)); field.PlayerTriangle = 0;
            for (int tick = 0; tick < 30; tick++) { state.Input.SetButtons(0x8000); Run(0); field.AdvancePresentation(); state.Input.Pressed = 0; }
            return field.PlayerTriangle;
        }
        Run(1);
        if (state.Entities[0].Flags0 != 0x24400 || field.ActorPhysics["0"].MovementClass != 4) throw new Exception("Setting 0x400 did not give the body the on-foot class: " + field.ActorPhysics["0"].MovementClass);
        var blockedAt = Cross() == 0 ? field.Actors["0"].Position : throw new Exception("The on-foot class crossed a triangle that blocks it.");
        if (blockedAt.X < blockedAt.Z - .001f) throw new Exception("The blocked body left its triangle: " + blockedAt);
        Run(2);
        if (state.Entities[0].Flags0 != 0x24100 || field.ActorPhysics["0"].MovementClass != 1) throw new Exception("Clearing 0x400 did not leave class 1: " + field.ActorPhysics["0"].MovementClass);
        if (Cross() != 1 || !Near(field.Actors["0"].Position.X, 1 - field.MovementSpeed)) throw new Exception("The body without the on-foot class was still blocked: " + field.Actors["0"].Position);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 1024; repeat++) { Run(1); Run(2); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before; if (bytes != 0) throw new Exception("Movement-class flags allocate: " + bytes);
        state.Events = null; field.Free();
        GD.Print("XENO_MOVEMENT_CLASS_PASS runtime_bytes=", bytes, " repeat=1024 class_from_live_flag=1 on_foot_blocked=1 cleared_class_crosses=1");
    }

    /// <summary>fe 25: with the byte zero (field entry) a follow target stopped by the camera layer keeps the ground
    /// height of the tick it was stopped; nonzero keeps following the lifted body height.</summary>
    private void CameraHeight()
    {
        // The ground climbs half a unit per unit of X. The camera layer (last, inverted) spans [-2, 2].
        var field = Scene("""
            {"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[
            {"vertices":[[-100,-50,-100],[100,50,-100],[100,50,100],[-100,-50,100]],"triangles":[{"vertices":[0,2,1],"neighbours":[1,-1,-1]},{"vertices":[0,3,2],"neighbours":[-1,-1,0]}]},
            {"vertices":[[-2,0,-2],[2,0,-2],[2,0,2],[-2,0,2]],"triangles":[{"vertices":[0,2,1],"neighbours":[1,-1,-1],"walkable":false},{"vertices":[0,3,2],"neighbours":[-1,-1,0],"walkable":false}]}]}
            """);
        var world = World(0);
        var bindings = Bind("""{"source":{"field":402,"variable_signed":{}},"world":{"vars":{},"entities":{"0":ENTITY}},"catalog":[LIMITS,TRACK,HOLD]}"""
            .Replace("ENTITY", Body(0x4000))
            .Replace("LIMITS", Flow("limits", """ "commands":[{"type":"camera.limits","args":{"minimum":{"x":-1,"z":-1},"maximum":{"x":1,"z":1}}}] """))
            .Replace("TRACK", Flow("track", """ "effects":[{"op":"set","path":["presentation","camera","follow","track_height"],"value":1}] """))
            .Replace("HOLD", Flow("hold", """ "effects":[{"op":"set","path":["presentation","camera","follow","track_height"],"value":0}] """)), field, world);
        var state = bindings.Field;
        if (state.Camera.TrackHeight != 0 || !field.CameraFollowHeightHold) throw new Exception("A new field did not start holding the stopped follow height.");
        if (field.AttachPlayer("0", field.WalkmeshLayers[0], 0) != Error.Ok) throw new Exception("The controller could not attach its body.");
        field.ControlEnabled = true; field.EventControlledInput = true; Run(0);
        Vector3 Target(float x)
        {
            field.SetActorPosition("0", new(x, x / 2, 0)); field.PlayerTriangle = -1; field.AdvancePresentation(); return field.CameraTarget;
        }
        var free = Target(1.5f); if (!Near(free.X, 1.5f) || !Near(free.Y, 1.25f)) throw new Exception("A free follow target did not sit half a unit above the body: " + free);
        var stopped = Target(5); if (!Near(stopped.X, 2) || !Near(stopped.Y, 2.5f)) throw new Exception("A stopped follow target did not take the body's ground height: " + stopped);
        var held = Target(8); if (!Near(held.X, 2) || !Near(held.Y, 2.5f)) throw new Exception("A stopped follow target did not keep its height: " + held);
        var lower = Target(3); if (!Near(lower.Y, 2.5f)) throw new Exception("The held height moved while the target stayed stopped: " + lower);
        var released = Target(1); if (!Near(released.X, 1) || !Near(released.Y, 1)) throw new Exception("A released follow target did not return to the body: " + released);
        var again = Target(-6); if (!Near(again.X, -2) || !Near(again.Y, -3)) throw new Exception("A second stop did not take a new height: " + again);
        Run(1); if (state.Camera.TrackHeight != 1 || field.CameraFollowHeightHold) throw new Exception("fe 25 01 did not reach the follow camera.");
        var tracked = Target(8); if (!Near(tracked.X, 2) || !Near(tracked.Y, 4.5f)) throw new Exception("A tracking follow target did not follow the lifted body height: " + tracked);
        Run(2); Target(1); var fixedAgain = Target(6); var kept = Target(8);
        if (state.Camera.TrackHeight != 0 || !Near(fixedAgain.Y, 3) || !Near(kept.Y, 3)) throw new Exception("fe 25 00 did not restore the held height: " + fixedAgain + " " + kept);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 1024; repeat++) { field.SetActorPosition("0", new(repeat % 2 == 0 ? 5 : 1, 0, 0)); field.PlayerTriangle = -1; field.AdvancePresentation(); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before; if (bytes != 0) throw new Exception("The held follow height allocates: " + bytes);
        state.Events = null; field.Free();
        GD.Print("XENO_FOLLOW_HEIGHT_PASS runtime_bytes=", bytes, " updates=1024 field_default_holds=1 free_target_lifted=1 stopped_takes_ground_height=1 held_while_stopped=1 released=1 relatched=1 tracking_mode=1 restored=1");
    }

    /// <summary>fe d1: bit 0x4000 of +22b6 is campaign state, clear in a new campaign and kept by saves.</summary>
    private void Deathblows()
    {
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""");
        var world = new XenoWorld(); for (int id = 0; id < 11; id++) world.Roster.AddInactive(new CharacterState(id)); world.Roster.SetActive(new[] { 0 });foreach(var fielded in world.Roster.Active)fielded.Available=true;
        int[] capacities = [150, 100, 200, 100, 150]; world.Inventory.Categories = new ItemStack[5][];
        for (int category = 0; category < 5; category++) world.Inventory.Categories[category] = new ItemStack[capacities[category]];
        var bindings = Bind("""{"source":{"field":454,"variable_signed":{"1024":true}},"world":{"vars":{"1024":0},"entities":{}},"catalog":[UNLOCK,TEST]}"""
            .Replace("UNLOCK", Flow("unlock", """ "effects":[{"op":"set","path":["advanced_deathblows"],"value":true}] """))
            .Replace("TEST", Flow("test", """ "when":{"path":["advanced_deathblows"],"value":true},"effects":[{"op":"add","path":["vars","1024"],"value":1}] """)), field, world);
        var state = bindings.Field;
        if (world.AdvancedDeathblows) throw new Exception("A new campaign started with advanced deathblows.");
        XenoWorld Saved()
        {
            using var bytes = new MemoryStream(); using (var writer = new Utf8JsonWriter(bytes)) world.WriteSave(writer);
            using var saved = JsonDocument.Parse(bytes.GetBuffer().AsMemory(0, (int)bytes.Length)); return XenoWorld.ReadSave(saved.RootElement);
        }
        if (Saved().AdvancedDeathblows) throw new Exception("A save invented the deathblow flag.");
        Run(1); if (_events.Status(1) == FlowStatus.Complete) throw new Exception("The clear flag already read as set.");
        Run(0); _events.Drain();
        if (!world.AdvancedDeathblows || _events.Status(1) != FlowStatus.Complete || state.Variables.Read(1024, true) != 1) throw new Exception("fe d1 did not set the campaign flag or wake its observer.");
        Run(0); if (!world.AdvancedDeathblows || !Saved().AdvancedDeathblows) throw new Exception("The deathblow flag was lost by a repeat or a save.");
        // The Result rule reads the campaign flag: AP per turn passes 6 only while it is set.
        var executor = new Wol.Engine.Combat.CommandExecutor<XenoWorld, Xeno.Combat.CombatCommand>(new Xeno.Combat.XenogearsCombatRules());
        int ApAfterResult(bool unlocked)
        {
            world.AdvancedDeathblows = unlocked; var member = world.Roster.Get(0); member.ApPerTurn = 6; member.Level = 80;
            var thresholds = new int[11][]; for (int id = 0; id < 11; id++) thresholds[id] = [10, 20, 30, 70];
            var battle = world.BeginBattle(); battle.Rewards = new Xeno.Combat.BattleRewards { ApThresholds = thresholds };
            var result = executor.ExecuteImmediate(world, new Xeno.Combat.CombatCommand(Xeno.Combat.CombatOperation.ApplyApLevels)); world.EndBattle();
            if (!result.Succeeded) throw new Exception(result.Error); return member.ApPerTurn;
        }
        if (ApAfterResult(false) != 6 || ApAfterResult(true) != 7) throw new Exception("The Result rule did not read the campaign deathblow flag.");
        state.Events = null; field.Free();
        GD.Print("XENO_ADVANCED_DEATHBLOWS_PASS new_campaign_clear=1 set_once=1 observed=1 saved=1 result_rule_reads_campaign_flag=1");
    }
}
