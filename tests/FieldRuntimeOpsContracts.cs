using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Game clock, instant party placement, screen clip, walkmesh-layer branch, pad-walk scale,
/// rig bone points and bound background colours, run through compiled instructions on the real renderer.</summary>
public partial class FieldRuntimeOpsContracts : Node, IFlowPresentation<XenoPresentation>
{
    private const string Entity = """{"initialized":true,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}""";
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    private FieldScene _field = null!;
    public override async void _Ready()
    {
        try
        {
            _audio = new AudioDirector(); AddChild(_audio); _audio.PresentationHz = 30;
            Clock(); PartyPlacement(); LayerBranch(); SpeedScale(); BonePoint();
            await ClipAndBackground();
            GD.Print("XENO_FIELD_RUNTIME_OPS_CONTRACT_OK clock=1 party_placement=1 layer_branch=1 speed_scale=1 bone_point=1 clip=1 background=1");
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

    private FieldScene Scene(string geometry)
    {
        var field = _field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        using var document = Json.ParseString(geometry).AsGodotDictionary(); using var textures = new Godot.Collections.Dictionary();
        if (field.LoadField(document, textures) != Error.Ok) throw new Exception("Contract geometry did not load."); return field;
    }
    private XenoSceneBindings Bind(JsonElement program, FieldScene field, XenoWorld world, System.Collections.Generic.IReadOnlyDictionary<int, string>? party = null)
    {
        var bindings = new XenoSceneBindings(program, field, _audio, static (_, _) => null, partyActors: party);
        var catalog = program.GetProperty("catalog"); var compiled = new FlowProgram<XenoWorld, XenoPresentation>[catalog.GetArrayLength()];
        for (int slot = 0; slot < compiled.Length; slot++) compiled[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(catalog[slot], bindings, waitSignal: slot, observerSlot: slot);
        bindings.Seal(); _events = new(world, compiled, this, bindings.ClockObservers); bindings.Field.Events = _events; return bindings;
    }
    private static XenoWorld World(params int[] party)
    {
        var world = new XenoWorld(); foreach (int id in party) world.Roster.AddInactive(new CharacterState(id)); world.Roster.SetActive(party); return world;
    }

    /// <summary>94/95/96 and the 800a325c frame routine: 31 field frames per step, 61 steps per minute counting up,
    /// a borrowing countdown that rests at zero, bit 0x80 stopped, and an observed variable 10.</summary>
    private void Clock()
    {
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""");
        var world = World(0); if (world.ClockMode != 0xff || world.ClockTicks != 0) throw new Exception("A new campaign did not start with the stopped boot clock.");
        XenoSceneBindings bindings;
        using (var source = JsonDocument.Parse("""
            {"source":{"field":137,"variable_signed":{"10":false,"1024":true}},"world":{"vars":{"10":0,"1024":0},"entities":{}},"catalog":[
             {"id":"set","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["clock","ticks"],"value":0},{"op":"set","path":["clock","mode"],"value":255},{"op":"set","path":["vars","10"],"value":258},{"op":"set","path":["clock","mode"],"value":7}],"end":"complete"}]}}},
             {"id":"expired","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"when":{"path":["vars","10"],"op":"eq","value":0},"effects":[{"op":"add","path":["vars","1024"],"value":1}],"end":"complete"}]}}},
             {"id":"stop","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["clock","ticks"],"value":0},{"op":"set","path":["clock","mode"],"value":255}],"end":"complete"}]}}}]}
            """)) bindings = Bind(source.RootElement, field, world);
        var state = bindings.Field;
        world.ClockTicks = 17; _events.Start(0); _events.Drain();
        if (world.ClockMode != 7 || world.ClockTicks != 0 || world.Variables.Read(10, false) != 0x0102) throw new Exception("The clock instructions did not reach the campaign clock.");
        _events.Start(1); _events.Drain();
        if (_events.Status(1) == FlowStatus.Complete) throw new Exception("A running countdown already reported expiry.");
        void Frames(int count) { for (int frame = 0; frame < count; frame++) { bindings.AdvanceClock(world); _events.AdvanceTick(); } }
        Frames(30); if (world.Variables.Read(10, false) != 0x0102 || world.ClockTicks != 30) throw new Exception("The clock stepped before its 31st field frame.");
        Frames(1); if (world.Variables.Read(10, false) != 0x0101 || world.ClockTicks != 0) throw new Exception("The 31st field frame did not count one second down.");
        Frames(62); if (world.Variables.Read(10, false) != 0x003b) throw new Exception("The countdown did not borrow 59 seconds from its minute: " + world.Variables.Read(10, false));
        Frames(58 * 31); if (world.Variables.Read(10, false) != 0x0001 || _events.Status(1) == FlowStatus.Complete) throw new Exception("The countdown lost a second.");
        Frames(31); if (world.Variables.Read(10, false) != 0 || _events.Status(1) != FlowStatus.Complete || state.Variables.Read(1024, true) != 1) throw new Exception("The expired countdown did not wake its observing script.");
        Frames(310); if (world.Variables.Read(10, false) != 0) throw new Exception("An expired countdown moved off zero.");
        // Counting up compares the incremented seconds with 0x3d: 0..60, then the next minute.
        world.ClockMode = 0; world.ClockTicks = 0; world.Variables.Write(10, 0x0200);
        Frames(60 * 31); if (world.Variables.Read(10, false) != 0x023c) throw new Exception("The upward clock did not reach its 61st second value.");
        Frames(31); if (world.Variables.Read(10, false) != 0x0300) throw new Exception("The upward clock did not carry into the minute.");
        world.ClockMode = 0x84; Frames(93); if (world.Variables.Read(10, false) != 0x0300 || world.ClockTicks != 0) throw new Exception("A stopped clock stepped or kept a stale frame counter.");
        world.ClockMode = 4; world.ClockTicks = 9; _events.Start(2); _events.Drain();
        if (world.ClockMode != 0xff || world.ClockTicks != 0) throw new Exception("Opcode 96 did not stop and rewind the clock.");
        world.ClockMode = 0; long bytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread(); Frames(4096); bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        if (bytes != 0) throw new Exception("The game clock allocates per field frame: " + bytes);
        // Battles run another overlay; their programs never step the campaign clock.
        using (var battle = JsonDocument.Parse("""{"source":{"field":137,"battle":1,"variable_signed":{"10":false}},"world":{"vars":{"10":0},"entities":{}},"catalog":[]}"""))
        {
            var other = new XenoSceneBindings(battle.RootElement, field, _audio, static (_, _) => null); other.Seal();
            world.ClockTicks = 30; int word = world.Variables.Read(10, false); other.AdvanceClock(world);
            if (world.ClockTicks != 30 || world.Variables.Read(10, false) != word) throw new Exception("A battle program stepped the field clock.");
        }
        state.Events = null; field.Free();
        GD.Print("XENO_FIELD_GAME_CLOCK_PASS runtime_bytes=", bytes, " frames_per_step=31 countdown_borrow=1 rest_at_zero=1 upward_61_steps=1 stop_bit=1 observed_variable=1 campaign_owner=1 battle_excluded=1");
    }

    /// <summary>fe b5: fe 23 / fe 24 place members on their destination's ground with the arrival facing, in the same frame.</summary>
    private void PartyPlacement()
    {
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,5,0],"sprite":true},{"id":1,"position":[2,5,0],"sprite":true}],"walkmeshes":[{"vertices":[[-100,0,-100],[100,0,-100],[100,0,100],[-100,0,100]],"triangles":[{"vertices":[0,2,1]},{"vertices":[0,3,2]}]}]}""");
        var world = World(0, 2); var actors = new System.Collections.Generic.Dictionary<int, string> { [0] = "0", [2] = "1" };
        XenoSceneBindings bindings;
        using (var source = JsonDocument.Parse("""
            {"source":{"field":21,"variable_signed":{"1024":true}},"world":{"vars":{"1024":0},"entities":{}},"catalog":[
             {"id":"request","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"math","path":["party_move_instant"],"operator":"add","value":1,"bits":16,"signed":false}],"end":"complete"}]}}},
             {"id":"formation","entry":"move","nodes":{
              "move":{"transitions":[{"automatic":true,"commands":[
               {"type":"party.move","args":{"slot":0,"x":64,"z":128,"angle":2,"coordinate_scale":0.015625},"await":true},
               {"type":"party.move","args":{"slot":1,"x":256,"z":0,"angle":6,"coordinate_scale":0.015625},"await":true},
               {"type":"party.move","args":{"slot":2,"x":512,"z":0,"coordinate_scale":0.015625},"await":true}],"to":"waiting"}]},
              "waiting":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","formation"]},"effects":[{"op":"set","path":["party_move_instant"],"value":0},{"op":"add","path":["vars","1024"],"value":1}],"end":"complete"}]}}},
             {"id":"gather","entry":"move","nodes":{
              "move":{"transitions":[{"automatic":true,"commands":[{"type":"party.move","args":{"slot":1,"gather":true},"await":true},{"type":"party.move","args":{"slot":2,"gather":true},"await":true}],"to":"waiting"}]},
              "waiting":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","gather"]},"effects":[{"op":"set","path":["party_move_instant"],"value":0},{"op":"add","path":["vars","1024"],"value":1}],"end":"complete"}]}}}]}
            """)) bindings = Bind(source.RootElement, field, world, actors);
        var state = bindings.Field; field.SetActorSpeed("0", 1); field.SetActorSpeed("1", 1);
        field.Actors["1"].Visible = false;
        _events.Start(0); _events.Drain();
        if (state.PartyMoveInstant != 1) throw new Exception("fe b5 did not raise the placement request.");
        _events.Start(1); _events.Drain();
        var first = field.Actors["0"].Position; var second = field.Actors["1"].Position;
        if (_events.Status(1) != FlowStatus.Complete || field.ActorJobs.Count != 0 || state.Variables.Read(1024, true) != 1 || state.PartyMoveInstant != 0) throw new Exception("An instant formation walked, waited or kept its request: " + _events.Status(1));
        if (!first.IsEqualApprox(new(1, 0, 2)) || !second.IsEqualApprox(new(4, 0, 0))) throw new Exception("Placed members missed their destination or its ground: " + first + " " + second);
        if (!Mathf.IsEqualApprox(field.ActorHeadings["0"], Mathf.Pi / 2) || !Mathf.IsEqualApprox(field.ActorHeadings["1"], 3 * Mathf.Pi / 2) || !field.Actors["1"].Visible) throw new Exception("Placed members lost their arrival facing or stayed hidden.");
        // Without the request the same formation walks again.
        field.SetActorPosition("0", Vector3.Zero); _events.Start(1); _events.Drain();
        if (_events.Status(1) != FlowStatus.AwaitingPresentation || !field.ActorJobs.ContainsKey("0")) throw new Exception("A cleared request still placed the party.");
        _events.Cancel(1);
        _events.Start(0); _events.Drain(); _events.Start(2); _events.Drain();
        if (_events.Status(2) != FlowStatus.Complete || state.PartyMoveInstant != 0 || field.Actors["1"].Visible || !field.Actors["1"].Position.IsEqualApprox(field.Actors["0"].Position)) throw new Exception("An instant gathering did not join and hide the follower.");
        long bytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 1024; repeat++) { _events.Start(0); _events.Drain(); _events.Start(1); _events.Drain(); }
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        if (bytes != 0) throw new Exception("Instant party placement allocates: " + bytes);
        state.Events = null; field.Free();
        GD.Print("XENO_FIELD_PARTY_PLACEMENT_PASS runtime_bytes=", bytes, " repeat=1024 same_frame=1 ground=1 arrival_facing=1 absent_slot=1 gather_hides=1 request_cleared=1 walk_without_request=1");
    }

    /// <summary>fe 05 compares the renderer's live walkmesh layer of an actor.</summary>
    private void LayerBranch()
    {
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[{"vertices":[[-100,0,-100],[100,0,-100],[100,0,100],[-100,0,100]],"triangles":[{"vertices":[0,2,1]},{"vertices":[0,3,2]}]},{"vertices":[[-100,3,-100],[100,3,-100],[100,3,100],[-100,3,100]],"triangles":[{"vertices":[0,2,1]},{"vertices":[0,3,2]}]}]}""");
        var world = World(0); XenoSceneBindings bindings;
        using (var source = JsonDocument.Parse("""
            {"source":{"field":133,"variable_signed":{"1024":true,"1026":true}},"world":{"vars":{"1024":0,"1026":1},"entities":{"0":ENTITY}},"catalog":[
             {"id":"layer","entry":"start","nodes":{"start":{"transitions":[
              {"automatic":true,"when":{"path":["entities","0","walkmesh_layer"],"op":"eq","value_path":["vars","1026"]},"effects":[{"op":"set","path":["vars","1024"],"value":1}],"end":"complete"},
              {"automatic":true,"effects":[{"op":"set","path":["vars","1024"],"value":2}],"end":"complete"}]}}},
             {"id":"climb","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.walkmesh","args":{"actor":"0","layer":1}}],"end":"complete"}]}}}]}
            """.Replace("ENTITY", Entity))) bindings = Bind(source.RootElement, field, world);
        var state = bindings.Field;
        _events.Start(0); _events.Drain(); if (state.Variables.Read(1024, true) != 2) throw new Exception("A body on layer 0 matched layer 1.");
        _events.Start(1); _events.Drain(); _events.AdvanceTick(); _events.Start(0); _events.Drain();
        if (state.Variables.Read(1024, true) != 1 || field.ActorWalkmeshes["0"] != 1) throw new Exception("The layer branch did not follow the renderer's walkmesh selection.");
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 4096; repeat++) { _events.Start(0); _events.Drain(); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before; if (bytes != 0) throw new Exception("The layer branch allocates: " + bytes);
        state.Events = null; field.Free();
        GD.Print("XENO_FIELD_LAYER_BRANCH_PASS runtime_bytes=", bytes, " repeat=4096 live_renderer_layer=1 bound_operand=1");
    }

    /// <summary>fe 39 scales pad-walk displacement of the controlled body only.</summary>
    private void SpeedScale()
    {
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true},{"id":1,"position":[10,0,0],"sprite":true}],"walkmeshes":[{"vertices":[[-100,0,-100],[100,0,-100],[100,0,100],[-100,0,100]],"triangles":[{"vertices":[0,2,1]},{"vertices":[0,3,2]}]}]}""");
        var world = World(0); XenoSceneBindings bindings;
        using (var source = JsonDocument.Parse("""
            {"source":{"field":46,"variable_signed":{"1024":true}},"world":{"vars":{"1024":8192},"entities":{"0":ENTITY,"1":ENTITY}},"catalog":[
             {"id":"player","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.update","args":{"actor":"0","continuous":true}}],"end":"complete"}]}}},
             {"id":"half","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["presentation","player_speed_scale"],"value":2048}],"end":"complete"}]}}},
             {"id":"bound","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"copy","path":["presentation","player_speed_scale"],"value_path":["vars","1024"]}],"end":"complete"}]}}},
             {"id":"walker","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.move","args":{"actor":"1","destination":{"x":13,"z":0},"ticks":30}}],"end":"complete"}]}}}]}
            """.Replace("ENTITY", Entity))) bindings = Bind(source.RootElement, field, world);
        var state = bindings.Field;
        if (state.PlayerSpeedScale != 0x1000) throw new Exception("A new field did not start at the unit pad-walk scale.");
        if (field.AttachPlayer("0", field.WalkmeshLayers[0], 0) != Error.Ok) throw new Exception("The controller could not attach its body.");
        field.ControlEnabled = true; field.CameraScriptMode = true; field.Camera.GlobalTransform = Transform3D.Identity;
        static bool Near(float left, float right) => Math.Abs(left - right) < .001f;
        float Walk(int buttons)
        {
            // Start well inside the first triangle; the fixture declares no neighbours.
            field.SetActorPosition("0", new(40, 0, -40)); field.PlayerTriangle = 0;
            for (int tick = 0; tick < 30; tick++) { state.Input.SetButtons(buttons); _events.Start(0); _events.Drain(); field.AdvancePresentation(); state.Input.Pressed = 0; }
            return field.Actors["0"].Position.X - 40;
        }
        float unit = Walk(0x2000); if (!Near(unit, field.MovementSpeed)) throw new Exception("The unit scale changed the pad walk: " + unit);
        _events.Start(1); _events.Drain(); float half = Walk(0x2000);
        if (state.PlayerSpeedScale != 0x800 || !Near(half, unit / 2)) throw new Exception("A halved scale did not halve the pad walk: " + half);
        float run = Walk(0x2040); if (!Near(run, unit)) throw new Exception("The scale did not multiply the run speed: " + run);
        _events.Start(2); _events.Drain(); float twice = Walk(0x2000);
        if (state.PlayerSpeedScale != 0x2000 || !Near(twice, unit * 2)) throw new Exception("A bound scale did not double the pad walk: " + twice);
        // Scripted travel of another body ignores the scale.
        _events.Start(3); _events.Drain(); for (int tick = 0; tick < 30; tick++) field.AdvancePresentation();
        if (!field.Actors["1"].Position.IsEqualApprox(new(13, 0, 0))) throw new Exception("The pad-walk scale changed scripted travel: " + field.Actors["1"].Position);
        state.PlayerSpeedScale = 0; if (!Near(Walk(0x2000), 0)) throw new Exception("A zero scale moved the body.");
        state.PlayerSpeedScale = -0x1000; float reversed = Walk(0x2000); if (!Near(reversed, -unit)) throw new Exception("A negative scale did not reverse the pad walk: " + reversed + " " + unit);
        state.PlayerSpeedScale = 0x800; long bytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 4096; repeat++) { state.Input.SetButtons(repeat % 2 == 0 ? 0x2000 : 0x8000); _events.Start(0); _events.Drain(); field.AdvancePresentation(); state.Input.Pressed = 0; }
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        if (bytes != 0) throw new Exception("Scaled pad walking allocates: " + bytes);
        state.Events = null; field.Free();
        GD.Print("XENO_FIELD_SPEED_SCALE_PASS runtime_bytes=", bytes, " updates=4096 unit_default=1 literal_half=1 bound_double=1 run_scaled=1 player_only=1 zero_stops=1 negative_reverses=1");
    }

    /// <summary>fe af: a bone-local source point becomes a world point in source units.</summary>
    private void BonePoint()
    {
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[2,0,3],"sprite":true}],"walkmeshes":[]}""");
        var rig = new Node3D { Name = "Gear" }; rig.AddChild(new Node3D { Name = "Bone1", Position = Vector3.Up, Rotation = new(0, Mathf.Pi / 2, 0) }); rig.AddChild(new AnimationPlayer());
        if (field.PrepareRigBank("0", "default", rig) != Error.Ok || field.ActivateRig(field.Rigs["0"]) != Error.Ok) throw new Exception("The contract rig did not install.");
        var world = World(0); XenoSceneBindings bindings;
        using (var source = JsonDocument.Parse("""
            {"source":{"field":511,"variable_signed":{"1024":true,"1026":true,"1028":true,"1030":true}},"world":{"vars":{"1024":0,"1026":0,"1028":0,"1030":128},"entities":{}},"catalog":[
             {"id":"bone","entry":"start","nodes":{
              "start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.bone_point","args":{"actor":"0","anchor":"Bone1","point":[64,-32,0]},"args_from":{"z":["vars","1030"]},"await":true}],"to":"waiting"}]},
              "waiting":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","bone"]},"effects":[
               {"op":"copy","scope":"facts","path":["vars","1024"],"value_path":["x"],"rounding":"floor","bits":16,"signed":true},
               {"op":"copy","scope":"facts","path":["vars","1026"],"value_path":["y"],"rounding":"floor","bits":16,"signed":true},
               {"op":"copy","scope":"facts","path":["vars","1028"],"value_path":["z"],"rounding":"floor","bits":16,"signed":true}],"end":"complete"}]}}},
             {"id":"root","entry":"start","nodes":{
              "start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.bone_point","args":{"actor":"0","anchor":"Gear","point":[0,0,0]},"await":true}],"to":"waiting"}]},
              "waiting":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","root"]},"effects":[
               {"op":"copy","scope":"facts","path":["vars","1024"],"value_path":["x"],"rounding":"floor","bits":16,"signed":true},
               {"op":"copy","scope":"facts","path":["vars","1026"],"value_path":["y"],"rounding":"floor","bits":16,"signed":true},
               {"op":"copy","scope":"facts","path":["vars","1028"],"value_path":["z"],"rounding":"floor","bits":16,"signed":true}],"end":"complete"}]}}}]}
            """)) bindings = Bind(source.RootElement, field, world);
        var state = bindings.Field;
        // Bone1 sits one unit above the body and is turned a quarter about Y: local +X is world -Z, local +Z is world +X.
        // Local source (64,-32,128) is (1,0.5,2) in renderer units, so the world point is (2+2, 1+0.5, 3-1).
        _events.Start(0); _events.Drain();
        int x = state.Variables.Read(1024, true), y = state.Variables.Read(1026, true), z = state.Variables.Read(1028, true);
        if (_events.Status(0) != FlowStatus.Complete || x != 256 || y != -96 || z != 128) throw new Exception("The bone point lost its frame or source units: " + x + " " + y + " " + z);
        _events.Start(1); _events.Drain();
        if (state.Variables.Read(1024, true) != 128 || state.Variables.Read(1026, true) != 0 || state.Variables.Read(1028, true) != 192) throw new Exception("Bone 0 did not report the rig root.");
        for (int warm = 0; warm < 64; warm++) { _events.Start(0); _events.Drain(); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 4096; repeat++) { _events.Start(0); _events.Drain(); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before; if (bytes != 0) throw new Exception("The bone query allocates: " + bytes);
        using (var missing = JsonDocument.Parse("""{"type":"rig.bone_point","args":{"actor":"0","anchor":"Bone9","point":[0,0,0]},"await":true}"""))
        {
            bool rejected = false; try { bindings.BindPresentation(missing.RootElement, default); } catch (ArgumentException) { rejected = true; }
            if (!rejected) throw new Exception("A missing rig bone bound.");
        }
        state.Events = null; field.Free();
        GD.Print("XENO_FIELD_BONE_POINT_PASS runtime_bytes=", bytes, " repeat=4096 bone_frame=1 root_bone=1 source_units=1 bound_coordinate=1 typed_result=1 rejected_missing_bone=1");
    }

    /// <summary>fe 9e blacks out everything outside the clip rectangle; e7 / fe 3f take bound colour bytes.</summary>
    private async System.Threading.Tasks.Task ClipAndBackground()
    {
        var field = Scene("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""");
        var world = World(0); XenoSceneBindings bindings;
        using (var source = JsonDocument.Parse("""
            {"source":{"field":131,"variable_signed":{"1024":true,"1026":true}},"world":{"vars":{"1024":80,"1026":160},"entities":{"0":ENTITY}},"catalog":[
             {"id":"colour","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["entities","0","query_color","r"],"value":1},{"op":"set","path":["entities","0","query_color","b"],"value":0}],
              "commands":[{"type":"screen.background","args":{"color":[0,0,0]},"args_from":{"red":["entities","0","query_color","r"],"blue":["entities","0","query_color","b"]}}],"end":"complete"}]}}},
             {"id":"window","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"screen.clip","args":{"rectangle":[0,56,0,112]},"args_from":{"x":["vars","1024"],"width":["vars","1026"]}}],"end":"complete"}]}}},
             {"id":"closed","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"screen.clip","args":{"rectangle":[111,159,0,0]}}],"end":"complete"}]}}},
             {"id":"whole","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"screen.clip","args":{"rectangle":[0,0,320,224]}}],"end":"complete"}]}}}]}
            """.Replace("ENTITY", Entity))) bindings = Bind(source.RootElement, field, world);
        var state = bindings.Field; var mask = bindings.ScreenClip ?? throw new Exception("The clip instruction prepared no mask.");
        if (mask.Visible || state.ClipWidth != 320 || state.ClipHeight != 224) throw new Exception("A new field did not start with the whole frame.");
        field.Camera.Current = true; _events.Start(0); _events.Drain();
        if (!field.FieldEnvironment!.Environment.BackgroundColor.IsEqualApprox(new(1, 0, 0))) throw new Exception("Bound colour bytes did not reach the clear colour.");
        async System.Threading.Tasks.Task<(Color Inside, Color Outside, Color Margin)> Sample()
        {
            for (int frame = 0; frame < 3; frame++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage(); var visible = GetViewport().GetVisibleRect().Size;
            var pixels = new Vector2(image.GetWidth(), image.GetHeight()) / visible; var scale = field.DialogueLayer.Scale; var origin = field.DialogueLayer.Position;
            Color At(float x, float y) { var point = (origin + new Vector2(x, y) * scale) * pixels; return image.GetPixel(Math.Clamp((int)point.X, 0, image.GetWidth() - 1), Math.Clamp((int)point.Y, 0, image.GetHeight() - 1)); }
            return (At(160, 112), At(40, 112), At(160, 20));
        }
        static bool Red(Color color) => color.R > .9f && color.G < .1f && color.B < .1f;
        static bool Black(Color color) => color.R < .05f && color.G < .05f && color.B < .05f;
        var open = await Sample(); if (!Red(open.Inside) || !Red(open.Outside) || !Red(open.Margin)) throw new Exception("The unclipped frame is not the bound clear colour: " + open);
        _events.Start(1); _events.Drain();
        if (!mask.Visible || mask.Source != new Rect2(80, 56, 160, 112) || state.ClipX != 80 || state.ClipWidth != 160) throw new Exception("The clip rectangle lost a literal or bound operand: " + mask.Source);
        var clipped = await Sample(); if (!Red(clipped.Inside) || !Black(clipped.Outside) || !Black(clipped.Margin)) throw new Exception("The clip rectangle did not black out its outside: " + clipped);
        _events.Start(2); _events.Drain(); var closed = await Sample();
        if (!Black(closed.Inside) || !Black(closed.Outside)) throw new Exception("An empty clip rectangle still showed the frame: " + closed);
        _events.Start(3); _events.Drain(); var restored = await Sample();
        if (mask.Visible || !Red(restored.Inside) || !Red(restored.Outside) || !Red(restored.Margin)) throw new Exception("Restoring the whole frame kept the mask: " + restored);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 1024; repeat++) { _events.Start(1); _events.Drain(); _events.Start(3); _events.Drain(); _events.Start(0); _events.Drain(); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before; if (bytes != 0) throw new Exception("Clip or background changes allocate: " + bytes);
        state.Events = null; field.Free();
        GD.Print("XENO_FIELD_SCREEN_CLIP_PASS runtime_bytes=", bytes, " repeat=1024 rendered_inside=1 rendered_outside_black=1 empty_rectangle=1 restored=1 bound_operands=1 bound_background_bytes=1");
    }
}
