using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Source Gear OP1D (scripted bone tracks) and OP65/66/67/69 (camera tracks and their wait) as compiled
/// instructions on the real renderer, against integer models of the retail updates 800a0838 and 800b026c. Both step
/// once per 30 Hz bone step; the scene runs the 60 Hz presentation clock of a Gear battle.</summary>
public partial class GearPresentationContracts : Node, IFlowPresentation<XenoPresentation>
{
    private const float Turn = Mathf.Tau / 4096, Unit = 1f / 64;
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    private FieldScene _field = null!;
    public override void _Ready()
    {
        try
        {
            _audio = new AudioDirector(); AddChild(_audio); _audio.PresentationHz = 60;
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
    public void Cancel(in PresentationReceipt receipt) { _field.CancelCameraWait(receipt); }

    private static int Wrap(int units) => ((units % 4096) + 4096) % 4096;
    private static bool Near(float left, float right, float tolerance = .0005f) => Math.Abs(left - right) < tolerance;
    private static bool SameAngle(float left, float right) { float difference = Mathf.PosMod(left - right + 2048, 4096) - 2048; return Math.Abs(difference) < .02f; }

    private void Run()
    {
        var field = _field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        using (var geometry = Json.ParseString("""{"schema":1,"presentation_hz":60,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true},{"id":1,"position":[3,0,-5],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary())
        using (var textures = new Godot.Collections.Dictionary())
            if (field.LoadField(geometry, textures) != Error.Ok) throw new Exception("Contract geometry did not load.");
        if (field.PresentationHz != 60) throw new Exception("The contract needs the 60 Hz battle presentation clock.");
        // A two-bone rig whose looping clip keeps turning both bones about Z, so a track has a playing clip to override.
        var root = new Node3D { Name = "Gear" }; var bone = new Node3D { Name = "Bone0" }; var child = new Node3D { Name = "Bone1", Position = Vector3.Up }; root.AddChild(bone); bone.AddChild(child);
        var player = new AnimationPlayer(); var library = new AnimationLibrary();
        foreach (string name in new[] { "turning", "rest" })
        {
            var animation = new Animation { Length = 1 };
            foreach (string path in new[] { "Bone0", "Bone0/Bone1" })
            {
                int track = animation.AddTrack(Animation.TrackType.Rotation3D); animation.TrackSetPath(track, path);
                animation.RotationTrackInsertKey(track, 0, Quaternion.Identity); animation.RotationTrackInsertKey(track, 1, new Quaternion(Vector3.Back, name == "turning" ? 1 : 0));
            }
            library.AddAnimation(name, animation);
        }
        player.AddAnimationLibrary("", library); root.AddChild(player);
        if (field.PrepareRigBank("0", "default", root) != Error.Ok || field.ActivateRig(field.Rigs["0"]) != Error.Ok) throw new Exception("The contract rig did not bind.");
        var world = new XenoWorld(); XenoSceneBindings bindings;
        const string Programs = """
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{}},"catalog":[
             {"id":"clip","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.animation","args":{"actor":"0","clips":["turning"],"loop":true}}],"end":"complete"}]}}},
             {"id":"spin","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.track","args":{"actor":"0","node":"Bone0","channel":"rotation","curve":"accelerate","start":[0,0,0],"end":[SPIN,0,0],"steps":16,"period":2,"continue":true,"rotation_order":"xyz","quantum":TURN}}],"end":"complete"}]}}},
             {"id":"stop","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.stop","args":{"actor":"0"}}],"end":"complete"}]}}},
             {"id":"rest","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.animation","args":{"actor":"0","clips":["rest"],"loop":true}}],"end":"complete"}]}}},
             {"id":"brake","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.track","args":{"actor":"0","node":"Bone0","channel":"rotation","curve":"accelerate","start":[BRAKE,0,0],"end":[EASE,0,0],"steps":20,"period":2,"rotation_order":"xyz","quantum":TURN}}],"end":"complete"}]}}},
             {"id":"ramp","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.track","args":{"actor":"0","node":"Bone1","channel":"position","curve":"linear","start":[0.5,0,0],"end":[0.5,-1.5625,0],"steps":7,"period":2,"relative_start":true,"relative_end":true,"quantum":0.015625}}],"end":"complete"}]}}},
             {"id":"cycle","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.track","args":{"actor":"0","node":"Bone1","channel":"position","curve":"linear","start":[0,0,0],"end":[1,0,0],"steps":3,"period":2,"continue":true,"quantum":0.015625}}],"end":"complete"}]}}},
             {"id":"settle","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.track","args":{"actor":"0","node":"Bone0","channel":"rotation","curve":"approach","start":[0,0,0],"end":[SETTLE,0,0],"steps":8,"period":2,"rotation_order":"xyz","quantum":TURN}}],"end":"complete"}]}}},
             {"id":"zoom","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.frame","args":{}},
               {"type":"camera.channel","args":{"channel":"distance","start":8,"end":12,"ticks":16,"period":2,"group":1,"mode":"approach","quantum":0.015625}},
               {"type":"camera.wait","args":{"components":[],"frame_group":1,"period":2},"await":true}],"end":"complete"}]}}},
             {"id":"other","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.frame","args":{}},
               {"type":"camera.channel","args":{"channel":"distance","start":8,"end":12,"ticks":16,"period":2,"group":1,"mode":"approach","quantum":0.015625}},
               {"type":"camera.wait","args":{"components":[],"frame_group":2,"period":2},"await":true}],"end":"complete"}]}}},
             {"id":"dolly","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.frame","args":{}},
               {"type":"camera.channel","args":{"channel":"distance","start":8,"end":12,"ticks":10,"period":2,"group":0,"mode":"linear"}},
               {"type":"camera.wait","args":{"components":[],"frame_group":0,"period":2},"await":true}],"end":"complete"}]}}},
             {"id":"follow","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.frame","args":{}},
               {"type":"camera.bind","args":{"component":"target","actor":"1","height":1,"ticks":16,"period":2,"group":0,"mode":"approach"}},
               {"type":"camera.wait","args":{"components":[],"frame_group":0,"period":2},"await":true}],"end":"complete"}]}}},
             {"id":"release","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.restore","args":{}}],"end":"complete"}]}}}]}
            """;
        string[] names;
        using (var source = JsonDocument.Parse(Programs.Replace("SPIN", (-64 * Turn).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Replace("BRAKE", (-300 * Turn).ToString("R", System.Globalization.CultureInfo.InvariantCulture))
            .Replace("EASE", (10 * Turn).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Replace("SETTLE", (-1000 * Turn).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Replace("TURN", Turn.ToString("R", System.Globalization.CultureInfo.InvariantCulture))))
        {
            bindings = new XenoSceneBindings(source.RootElement, field, _audio, static (_, _) => null);
            var catalog = source.RootElement.GetProperty("catalog"); var compiled = new FlowProgram<XenoWorld, XenoPresentation>[catalog.GetArrayLength()]; names = new string[compiled.Length];
            for (int slot = 0; slot < compiled.Length; slot++) { compiled[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(catalog[slot], bindings, waitSignal: slot, observerSlot: slot); names[slot] = catalog[slot].GetProperty("id").GetString()!; }
            bindings.Seal(); _events = new(world, compiled, this, bindings.ClockObservers); bindings.Field.Events = _events;
        }
        void Start(string name) { int slot = Array.IndexOf(names, name); _events.Start(slot); _events.Drain(); }
        bool Done(string name) => _events.Status(Array.IndexOf(names, name)) == FlowStatus.Complete;
        void Tick() { field.AdvancePresentation(); _events.AdvanceTick(); }

        // --- OP1D kind 2 with repeat (Clawknight action 39: 1d 2a 00 02 00 01 | 0 0 0 | 40 0 0 | 10).
        // Retail 800a0d2c per bone step: velocity += change; angle += velocity; at step 16 the change is zeroed (800a0fe8).
        Start("clip"); for (int tick = 0; tick < 6; tick++) Tick();
        if (Near(bone.Rotation.Z, 0) || Near(child.Rotation.Z, 0)) throw new Exception("The looping clip did not move the rig.");
        Start("spin");
        int angle = 0, velocity = 0, change = 64, checkedSteps = 0, halfSteps = 0;
        // The clip turned the bone about Z only, so its X angle starts at zero and Z is held by the track.
        var held = bone.Basis.Orthonormalized().GetEuler(EulerOrder.Xyz);
        if (!Near(held.X, 0)) throw new Exception("The fixture bone did not start without an X angle.");
        for (int step = 1; step <= 40; step++)
        {
            int previous = angle; if (step == 17) change = 0; velocity += change; angle += velocity;
            Tick(); var half = bone.Basis.Orthonormalized().GetEuler(EulerOrder.Xyz);
            if (!SameAngle(Mathf.PosMod(-half.X, Mathf.Tau) / Turn, Wrap(previous) + (angle - previous) / 2f)) throw new Exception($"Between bone steps {step - 1} and {step} the spin was not drawn halfway.");
            halfSteps++;
            Tick(); var whole = bone.Basis.Orthonormalized().GetEuler(EulerOrder.Xyz);
            if (!SameAngle(Mathf.PosMod(-whole.X, Mathf.Tau) / Turn, Wrap(angle))) throw new Exception($"Bone step {step}: spin {Mathf.PosMod(-whole.X, Mathf.Tau) / Turn} instead of {Wrap(angle)}.");
            if (!Near(Mathf.AngleDifference(whole.Z, held.Z), 0, .002f) || !Near(whole.Y, held.Y, .002f)) throw new Exception("The spin changed an axis it does not own, or the clip kept driving the bone.");
            checkedSteps++;
        }
        if (velocity != 1024 || angle != 64 * 136 + 1024 * 24) throw new Exception("The retail model lost its terminal velocity.");
        float childTurn = child.Rotation.Z; Tick(); Tick();
        if (Near(child.Rotation.Z, childTurn)) throw new Exception("A bone track stopped the clip on the rig's other bones.");
        // rig.stop (OP08) releases the track: the bone holds. A new animation gives the channel back to its clip.
        Start("stop"); var stopped = bone.Basis; for (int tick = 0; tick < 4; tick++) Tick();
        if (!bone.Basis.IsEqualApprox(stopped)) throw new Exception("A stopped rig kept turning its tracked bone.");
        Start("spin"); Tick(); Tick(); Start("rest"); Tick(); Tick(); Tick();
        if (!Near(bone.Basis.Orthonormalized().GetEuler(EulerOrder.Xyz).X, 0) || !Near(bone.Rotation.Z, 0, .002f)) throw new Exception("A new animation did not take the tracked channel back.");
        GD.Print("XENO_GEAR_BONE_SPIN_PASS bone_steps=", checkedSteps, " half_steps=", halfSteps, " terminal_velocity=", velocity, " accelerating_steps=16 overrides_clip=1 other_bones_animate=1 stop_releases=1 animation_releases=1");

        // --- OP1D kind 2 without repeat (Brigandier action 62: start 300, change -10, 20 steps): ends after `duration` steps.
        Start("brake"); angle = 0; velocity = 300;
        for (int step = 1; step <= 26; step++)
        {
            if (step <= 20) { velocity -= 10; angle += velocity; }
            Tick(); Tick();
            if (!SameAngle(Mathf.PosMod(-bone.Basis.Orthonormalized().GetEuler(EulerOrder.Xyz).X, Mathf.Tau) / Turn, Wrap(angle))) throw new Exception($"Bone step {step}: braking spin left the retail sum {Wrap(angle)}.");
        }
        GD.Print("XENO_GEAR_BONE_BRAKE_PASS steps=20 held_steps=6 final=", Wrap(angle));

        // --- OP1D kind 0 on translation with both relative flags (retail 800a1368): start + (end-start)*(n+1)/duration, truncated.
        Start("rest"); Tick();
        Start("ramp"); var origin = new Vector3(.5f, 1, 0);
        if (!child.Position.IsEqualApprox(origin)) throw new Exception("A linear track did not write its relative start at once (800af8e4).");
        for (int step = 1; step <= 10; step++)
        {
            Tick(); Tick(); int units = -100 * Math.Min(step, 7) / 7;
            if (!Near(child.Position.Y, 1 + units * Unit) || !Near(child.Position.X, .5f)) throw new Exception($"Bone step {step}: ramp at {child.Position.Y} instead of {1 + units * Unit}.");
        }
        // With repeat the ramp restarts from its start one step after its end (800a0fe0: counter -1).
        Start("cycle"); int[] expected = { 21, 42, 64, 0, 21, 42, 64, 0, 21 };
        for (int step = 0; step < expected.Length; step++)
        {
            Tick(); Tick();
            if (!Near(child.Position.X, expected[step] * Unit)) throw new Exception($"Repeat step {step + 1}: {child.Position.X * 64} instead of {expected[step]}.");
        }
        GD.Print("XENO_GEAR_BONE_LINEAR_PASS relative_start=1 relative_end=1 truncated_units=1 held_after_end=1 repeat_period=4");

        // --- OP1D kind 1 (retail 800a0bfc): value += (end-value)/duration until that is zero, then the end is written.
        Start("stop"); bone.Basis = Basis.Identity; Start("settle"); int value = 0, settleSteps = 0;
        for (int step = 1; step <= 60; step++)
        {
            int share = (1000 - value) / 8; if (share == 0) value = 1000; else { value += share; settleSteps++; }
            Tick(); Tick();
            if (!SameAngle(Mathf.PosMod(-bone.Basis.Orthonormalized().GetEuler(EulerOrder.Xyz).X, Mathf.Tau) / Turn, value)) throw new Exception($"Bone step {step}: approach {Mathf.PosMod(-bone.Basis.Orthonormalized().GetEuler(EulerOrder.Xyz).X, Mathf.Tau) / Turn} instead of {value}.");
        }
        if (value != 1000) throw new Exception("The retail approach model did not settle.");
        GD.Print("XENO_GEAR_BONE_APPROACH_PASS moving_steps=", settleSteps, " settles_on_end=1");

        // --- OP67 approach + OP69 (retail 800b0784..800b0898): each 30 Hz camera step adds (end-current)/duration.
        field.CameraScriptMode = true; field.CameraEye = new(0, 2, 8); field.CameraTarget = Vector3.Zero;
        Start("zoom"); int distance = 512, moving = 0, ticks = 0;
        while (!Done("zoom") && ticks < 400)
        {
            Tick(); ticks++;
            if (ticks % 2 != 0) continue;
            int share = (768 - distance) / 8; if (share != 0) { distance += share; moving++; } else distance = 768;
            if (!Near(field.CameraFrame.Distance, distance * Unit)) throw new Exception($"Camera step {ticks / 2}: distance {field.CameraFrame.Distance * 64} instead of {distance}.");
        }
        // The wait returns on the camera step after the one whose share was zero.
        int steps = 0; for (int probe = 512; (768 - probe) / 8 != 0; probe += (768 - probe) / 8) steps++;
        if (!Done("zoom") || ticks != 2 * (steps + 1) || field.CameraWaitCount != 0) throw new Exception($"The camera wait took {ticks} ticks for {steps} moving steps.");
        GD.Print("XENO_GEAR_CAMERA_APPROACH_PASS moving_steps=", steps, " wait_ticks=", ticks, " step_period=2 raw_duration=8");
        // A tag no track carries, and a linear track: one step, and the track's own length.
        Start("release"); Start("other"); ticks = 0; while (!Done("other") && ticks < 400) { Tick(); ticks++; }
        if (ticks != 2 || !field.CameraFrame.Moving(1)) throw new Exception("A camera wait for another tag did not take one camera step: " + ticks);
        Start("release"); Start("dolly"); ticks = 0;
        while (!Done("dolly") && ticks < 400) { Tick(); ticks++; if (!Near(field.CameraFrame.Distance, 8 + 4 * Math.Min(1, ticks / 10f))) throw new Exception("A linear camera track left its line at tick " + ticks); }
        if (ticks != 10) throw new Exception("A five-step linear camera track held its wait for " + ticks + " ticks.");
        // --- OP65 approach binding (fp 8, 800b0784): the target closes 1/8 of the way to the actor per camera step.
        Start("release"); field.CameraTarget = Vector3.Zero; Start("follow"); ticks = 0;
        var goal = field.Actors["1"].Position + Vector3.Up; int[] current = { 0, 0, 0 }, end = { (int)(goal.X * 64), (int)(goal.Y * 64), (int)(goal.Z * 64) }; int followSteps = 0;
        while (!Done("follow") && ticks < 400)
        {
            Tick(); ticks++;
            if (ticks % 2 != 0) continue;
            bool settled = true; for (int axis = 0; axis < 3; axis++) settled &= (end[axis] - current[axis]) / 8 == 0;
            if (settled) for (int axis = 0; axis < 3; axis++) current[axis] = end[axis]; else { followSteps++; for (int axis = 0; axis < 3; axis++) current[axis] += (end[axis] - current[axis]) / 8; }
            for (int axis = 0; axis < 3; axis++) if (!Near(field.CameraTarget[axis], current[axis] * Unit)) throw new Exception($"Camera step {ticks / 2}: target axis {axis} at {field.CameraTarget[axis] * 64} instead of {current[axis]}.");
        }
        if (!Done("follow") || ticks != 2 * (followSteps + 1)) throw new Exception($"The binding wait took {ticks} ticks for {followSteps} moving steps.");
        GD.Print("XENO_GEAR_CAMERA_WAIT_PASS empty_tag_ticks=2 linear_ticks=10 binding_moving_steps=", followSteps, " binding_wait_ticks=", ticks);
        GD.Print("XENO_GEAR_PRESENTATION_PASS");
    }
}
