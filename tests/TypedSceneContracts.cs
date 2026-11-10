using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Runs compiled game instructions against the actual shared renderer and audio owners.</summary>
public partial class TypedSceneContracts : Node, IFlowPresentation<XenoPresentation>
{
    public override async void _Ready()
    {
        try
        {
            Run(this);
            // Audio playback retires on the host mixer. Keep its buses alive across that retirement.
            await ToSignal(GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
            _audio.Free();
            await ToSignal(GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    private FieldScene _field = null!;
    private FieldTransitionState? _transition;
    private FieldMovieState? _movie;
    private FieldMenuState? _menu;
    private BattleHandoffState? _battleHandoff;
    private int _completions;
    public void Present(in PresentationReceipt receipt, in XenoPresentation command)
    {
        if (command.Execute(_events.World, receipt) != Error.Ok) throw new Exception("A bound scene command failed.");
        if (receipt.Awaited && !command.OwnsCompletion && !_events.Complete(receipt)) throw new Exception("An immediate scene command lost its owner.");
    }
    public void Cancel(in PresentationReceipt receipt) { _audio.Cancel(receipt); _field.CancelDialogueWait(receipt); _field.CancelActorTravel(receipt); _field.CancelActorAnimationWait(receipt); _field.CancelActorRotation(receipt); _field.CancelCameraTrack(receipt); _field.CancelCameraWait(receipt); _field.CancelActorCondition(receipt); _field.CancelRigWait(receipt); _field.CancelScreenDistortionWait(receipt); _transition?.Cancel(receipt); _movie?.Cancel(receipt); _menu?.Cancel(receipt); _battleHandoff?.Cancel(receipt); }
    private void AudioCompleted(PresentationReceipt receipt, bool interrupted)
    {
        if (!_events.Complete(receipt)) throw new Exception("An audio receipt did not belong to the live field event.");
        _completions++;
    }
    public void Run(Node host)
    {
        var field = _field = new FieldScene(); host.AddChild(field); field.SetPhysicsProcess(false);
        using var document = Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true},{"id":1,"position":[10,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary();
        using var textures = new Godot.Collections.Dictionary(); if (field.LoadField(document, textures) != Error.Ok) throw new Exception("Typed scene fixture failed to load.");
        _audio = new AudioDirector(); host.AddChild(_audio); _audio.PresentationHz = 30;
        using var stream = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = 6000, Data = new byte[400] };
        var world = new XenoWorld(); var actor = new CharacterState(0) { Hp = 10000, MaxHp = 10000 }; world.Roster.AddInactive(actor); world.Roster.SetActive(new[] { 0 });foreach(var fielded in world.Roster.Active)fielded.Available=true;
        var programs = new FlowProgram<XenoWorld, XenoPresentation>[2]; XenoFieldState state;
        using (var source = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true,"1026":true,"1028":true}},"world":{"vars":{"1024":3,"1026":0,"1028":0},"character_stats":{"0":{"hp":10000}},
             "entities":{"0":{"initialized":false,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},
             "catalog":[{"id":"bound-scene","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,
              "effects":[{"op":"set","path":["entities","0","dialogue_style"],"value":{"x":12,"y":9,"width":12,"height":10,"flags":0}},{"op":"set","path":["entities","0","position"],"value":{"x":6,"y":0,"z":0}},{"op":"set","path":["entities","0","position","x"],"value":7},{"op":"add","path":["character_stats","0","hp"],"value":-1}],
              "commands":[{"type":"camera.limits","args":{"minimum":{"x":-2,"z":-3},"maximum":{"x":2,"z":3}}},
               {"type":"camera.bounds_padding","args":{"x":4,"z":5}},
               {"type":"camera.height_check","args":{"enabled":false}},
               {"type":"actor.collision_layers","args":{"actor":"0","disabled_layers":[3,1],"unrestricted_layers":[4,2]}},
               {"type":"actor.bounds","args":{"actor":"0","shape":"box","width":2,"height":1.5}},
               {"type":"actor.bounds","args":{"actor":"0"},"args_from":{"radius":["vars","1024"]}},
               {"type":"actor.interaction","args":{"actor":"0","enabled":false}},
               {"type":"actor.interaction","args":{"actor":"0","enabled":false}},
               {"type":"actor.rotate_by","args":{"actor":"0","axis":"y","radians":0.25}},
               {"type":"actor.rotate_by","args":{"actor":"0","axis":"y","radians":-0.25}},
               {"type":"actor.rotate_by","args":{"actor":"0","axis":"y","radians_scale":-0.25},"args_from":{"radians":["vars","1024"]}},
               {"type":"actor.rotate_by","args":{"actor":"0","axis":"y","radians":0.75}},
               {"type":"actor.face_point","args":{"actor":"0","position":{"x":8,"y":0,"z":0},"away":true}},
               {"type":"actor.face","args":{"actor":"0","angle":2}},{"type":"actor.visible","args":{"actor":"0","visible":false}},
               {"type":"actor.position","args":{"actor":"0"},"args_from":{"position":["entities","0","position"]}},
               {"type":"sound.play","args":{"asset":17,"channel":3,"pan":0.5}},
               {"type":"sound.wait","args":{"channels":[3]},"await":true},
               {"type":"wait","args":{},"args_from":{"ticks":["vars","1024"]},"await":true}],"to":"finish"}]},
              "finish":{"transitions":[{"automatic":true,"commands":[{"type":"actor.visible","args":{"actor":"0","visible":true}}],
               "effects":[{"op":"add","path":["vars","1026"],"value":1}],"to":"heading"}]},
              "heading":{"transitions":[{"automatic":true,"commands":[{"type":"actor.heading","args":{"actor":"0"},"await":true}],"to":"heading.waiting"}]},
              "heading.waiting":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","bound-scene"]},
               "effects":[{"op":"copy","scope":"facts","path":["vars","1028"],"value_path":["sector"],"rounding":"floor","bits":16,"signed":true}],"end":"complete"}]}}},
             {"id":"choice-test","entry":"waiting","nodes":{"waiting":{"transitions":[{"automatic":true,"commands":[{"type":"dialogue.open","args":{"actor":"0","message":{"text":"Choose\nA\nB\nC","tokens":[],"auto_close_ticks":0,"dimensions":{"width":12,"height":13}}},"args_from":{"style":["entities","0","dialogue_style"]}},
               {"type":"dialogue.choices","args":{"actor":"0","first":1,"last":3}},{"type":"dialogue.wait","args":{"actor":"0"},"await":true}],"to":"answer"}]},
              "answer":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","choice-test"]},
               "effects":[{"op":"copy","scope":"facts","path":["vars","1028"],"value_path":["choice"],"rounding":"floor","bits":16,"signed":true},{"op":"copy","scope":"facts","path":["entities","0","enabled"],"value_path":["interrupted"]}],"end":"complete"}]}}}]}
            """))
        {
            var bindings = new XenoSceneBindings(source.RootElement, field, _audio, (family, id) => family == "sound" && id == "17" ? stream : null);
            for (int slot = 0; slot < programs.Length; slot++) programs[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[slot], bindings, waitSignal: slot, observerSlot: slot);
            bindings.Seal(); state = bindings.Field;
            _events = new(world, programs, this, bindings.ClockObservers); state.Events = _events;
        }
        if (!ReferenceEquals(field.ActorPhysics["0"],state.Entities[0])) throw new Exception("The source actor and native physics do not share their actual owner.");
        state.Entities[0].Flags0|=0x80;
        if (field.ActorPhysics["0"].Collision!=false) throw new Exception("The native body does not read its source collision flag.");
        field.SetActorPhysics("0",collision:true);
        if ((state.Entities[0].Flags0&0x80)!=0 || field.ActorPhysics["0"].Collision!=true) throw new Exception("Native physics writes did not update the canonical source actor.");
        state.Entities[0].Enabled=false;
        if ((state.Entities[0].Flags0&1)==0 || field.ActorPhysics["0"].Collision!=false) throw new Exception("Disabled actors diverged from their native collision owner.");
        state.Entities[0].Enabled=true;
        GD.Print("XENO_TYPED_ACTOR_BODY_PASS same_record=1 native_collision_view=1 source_flags=1 canonical_enabled=1 no_physics_synchronization=1");
        _audio.CommandCompleted += AudioCompleted;
        _events.Start(0); _events.Drain();
        if (field.Actors["0"].Visible || field.Actors["0"].Position.X != 7 || actor.Hp != 9999) throw new Exception("Compiled presentation did not address the actual actor and canonical roster.");
        if (state.Entities[0].Dialogue.X != 12 || state.Entities[0].Dialogue.Height != 10) throw new Exception("Whole-style assignment missed its actual entity struct.");
        var originalLimits = field.CameraLimits;
        if (!originalLimits.HasValue || originalLimits.Value.Position != new Vector3(-2, 0, -3) || originalLimits.Value.Size != new Vector3(4, 0, 6) || field.CameraBoundsPadding != new Vector2(4, 5) || field.CameraHeightCheck) throw new Exception("Typed camera constraints changed their coordinates.");
        if (field.SetCameraLimits(Vector2.One, Vector2.Zero) != Error.InvalidParameter || field.CameraLimits != originalLimits) throw new Exception("Invalid camera limits mutated live constraints.");
        var retainedLayers = field.ActorCollisionLayers["0"];
        if (!retainedLayers.Disabled(1) || !retainedLayers.Disabled(3) || retainedLayers.Disabled(2) || !retainedLayers.Unrestricted(2) || !retainedLayers.Unrestricted(4) || retainedLayers.Unrestricted(3)) throw new Exception("Prepared layer policy changed membership.");
        var retainedBounds = field.ActorBounds["0"];
        if (retainedBounds.Shape != ActorBoundsShape.Box || retainedBounds.Width != 2 || retainedBounds.Height != 1.5f || retainedBounds.Radius != 3 || field.ActorInteractions["0"]) throw new Exception("Typed collision or interaction commands lost a partial update.");
        if (field.SetActorBounds("0", width: 5, height: float.NaN) != Error.InvalidParameter || retainedBounds.Width != 2 || field.SetActorInteraction("0", enabled: true, facingRadians: -1) != Error.InvalidParameter || field.ActorInteractions["0"]) throw new Exception("Invalid geometry partially mutated live state.");
        _audio.AdvancePresentation(); _events.AdvanceTick();
        if (_completions != 1 || field.Actors["0"].Visible) throw new Exception("Audio completion skipped the authored source wait.");
        _events.AdvanceTick(); if (field.Actors["0"].Visible) throw new Exception("The original source wait ended early.");
        _events.AdvanceTick();
        if (!field.Actors["0"].Visible || state.Variables.Read(1026, true) != 1 || state.Variables.Read(1028, true) != 2 || _events.Status(0) != FlowStatus.Complete) throw new Exception("The bound scene did not finish exactly once.");
        long bytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 256; iteration++)
            {
                _events.Start(0); _events.Drain();
                for (int tick = 0; tick < 3; tick++) { _audio.AdvancePresentation(); _events.AdvanceTick(); }
            }
            bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        }
        if (bytes != 0 || actor.Hp != 9487 || state.Variables.Read(1026, true) != 513 || _completions != 513) throw new Exception("Compiled scene commands allocate or diverge from canonical state: " + bytes);
        if (!ReferenceEquals(retainedLayers, field.ActorCollisionLayers["0"]) || !ReferenceEquals(retainedBounds, field.ActorBounds["0"])) throw new Exception("Bounds updates replaced their authoritative volume.");
        GD.Print("XENO_TYPED_ACTOR_GEOMETRY_PASS retained_volume=1 partial_updates=1 bound_operand=1 invalid_before_mutation=1 runtime_bytes=", bytes);
        var open = new DialogueMessage("A");
        _events.Start(1); _events.Drain(); field.SelectDialogue(2); field.AdvanceDialogue();
        if (_events.Status(1) != FlowStatus.AwaitingPresentation) throw new Exception("Revealing text incorrectly completed its dialogue wait.");
        field.SelectDialogue(1); if (field.DialogueChoices["0"].Selected != 1) throw new Exception("Original downward choice wrap was lost.");
        field.SelectDialogue(-1); if (field.DialogueChoices["0"].Selected != 3 || field.Dialogues["0"].Label.Text != field.Dialogues["0"].Current.Text) throw new Exception("Choice navigation changed authored text or upward wrap.");
        field.AdvanceDialogue(); _events.Drain();
        if (_events.Status(1) != FlowStatus.Complete || state.Variables.Read(1028, true) != 3 || state.Entities[0].Enabled) throw new Exception("The typed dialogue result did not update its actual source word.");
        long conversationBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 256; iteration++) { _events.Start(1); _events.Drain(); field.AdvanceDialogue(); field.SelectDialogue(2); field.AdvanceDialogue(); _events.Drain(); }
            conversationBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        }
        if (conversationBytes != 0 || state.Variables.Read(1028, true) != 3) throw new Exception("The compiled conversation allocates or loses its choice: " + conversationBytes);
        GD.Print("XENO_TYPED_CONVERSATION_PASS runtime_bytes=", conversationBytes, " open_select_confirm=1 original_wrap=1 immutable_text=1 typed_result=1");
        field.OpenDialogue("0", open, DialogueStyle.Default); int cancelledWaits = 0;
        DialogueCompletion cancelled = (in PresentationReceipt _, in DialogueAnswer answer) => { if (!answer.Interrupted) throw new Exception("Dialogue wait cancellation lost its reason."); cancelledWaits++; };
        var waitReceipt = new PresentationReceipt(999, 0, 1); long waitBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 256; iteration++)
            {
                if (field.WaitForDialogue("0", waitReceipt, cancelled) != Error.Ok || !field.CancelDialogueWait(waitReceipt)) throw new Exception("A typed dialogue lease was lost.");
            }
            waitBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        }
        if (waitBytes != 0 || cancelledWaits != 512 || field.CancelDialogueWait(waitReceipt)) throw new Exception("Dialogue wait ownership allocates or cancels twice: " + waitBytes);
        var retainedBox = field.Dialogues["0"].Panel; field.CloseDialogue("0"); long reopenBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 256; iteration++) { field.OpenDialogue("0", open, DialogueStyle.Default); field.CloseDialogue("0"); }
            reopenBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        }
        field.OpenDialogue("0", open, DialogueStyle.Default);
        if (reopenBytes != 0 || field.Dialogues["0"].Panel != retainedBox) throw new Exception("Reopening typed dialogue allocated temporary layout or replaced its box: " + reopenBytes);
        field.CloseDialogue("0"); GD.Print("XENO_TYPED_DIALOGUE_REOPEN_PASS runtime_bytes=", reopenBytes, " retained_box=1 prepared_pages=1");
        GD.Print("XENO_TYPED_DIALOGUE_RESULT_PASS wait_bytes=", waitBytes, " source_choice=1 exact_cancel=1 no_pending_scan=1");
        var pausedMessage = new DialogueMessage("ABCD", new[] { new DialogueToken(DialogueTokenKind.ConfirmPause, 2) });
        field.OpenDialogue("0", pausedMessage, DialogueStyle.Default); var pausedBox = field.Dialogues["0"].Panel;
        field.AdvanceDialogue();
        if (field.Dialogues["0"].Label.VisibleCharacters != 2 || !field.Dialogues["0"].AwaitingConfirm) throw new Exception("Fast reveal skipped the original confirm pause.");
        for (int tick = 0; tick < 10; tick++) field.AdvancePresentation();
        if (field.Dialogues["0"].Label.VisibleCharacters != 2) throw new Exception("A source confirm pause elapsed as a timer.");
        field.AdvanceDialogue(); field.AdvancePresentation();
        if (field.Dialogues["0"].Label.VisibleCharacters != 3 || field.Dialogues["0"].Panel != pausedBox || field.Dialogues["0"].Page != 0) throw new Exception("Confirm cleared the original page or skipped resumed typeout.");
        field.AdvanceDialogue(); field.AdvanceDialogue();
        if (field.Dialogues.ContainsKey("0")) throw new Exception("A resumed confirm pause prevented normal dismissal.");
        GD.Print("XENO_TYPED_CONFIRM_PAUSE_PASS retained_text=1 no_timer=1 confirm_resume=1 original_page=1");
        DialogueMessage delayedMessage;
        using (var textSource = JsonDocument.Parse("""{"text":"AB","tokens":[{"type":"character_delay","offset":0,"value":2},{"type":"rate","offset":1,"value":0},{"type":"auto_close","offset":2,"ticks":61}],"auto_close_ticks":61}""")) delayedMessage = DialogueMessage.Load(textSource.RootElement);
        field.OpenDialogue("0", delayedMessage, DialogueStyle.Default); var delayed = field.Dialogues["0"];
        for (int tick = 1; tick <= 73; tick++)
        {
            field.AdvancePresentation();
            int expected = tick < 4 ? 0 : tick < 10 ? 1 : 2;
            if (!field.Dialogues.ContainsKey("0") || delayed.Label.VisibleCharacters != expected) throw new Exception("Typed text lost a source character-delay, saved-rate or auto-close frame: " + tick);
        }
        field.AdvancePresentation(); if (field.Dialogues.ContainsKey("0")) throw new Exception("Typed auto-close did not finish on its exact normalized source frame.");
        var rateMessage = new DialogueMessage("ABCDE", [new(DialogueTokenKind.Rate, 0, 3), new(DialogueTokenKind.Rate, 4, 0)]);
        field.OpenDialogue("0", rateMessage, DialogueStyle.Default); field.AdvancePresentation();
        if (field.Dialogues["0"].Label.VisibleCharacters != 3 || field.Dialogues["0"].Speed != 3) throw new Exception("A reveal rate did not use the remaining budget in its source update.");
        field.AdvancePresentation(); if (field.Dialogues["0"].Label.VisibleCharacters != 5 || field.Dialogues["0"].Speed != 1) throw new Exception("Restoring the saved rate lost a control's remaining glyph budget."); field.CloseDialogue("0");
        long characterTimingBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long characterBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 1024; repeat++)
            {
                field.OpenDialogue("0", delayedMessage, DialogueStyle.Default); field.AdvancePresentation(); field.AdvanceDialogue();
                if (field.Dialogues["0"].Label.VisibleCharacters != 2) throw new Exception("Confirm did not reveal delayed text immediately.");
                field.AdvanceDialogue(); if (field.Dialogues.ContainsKey("0")) throw new Exception("Confirm waited for a source character or close delay after revealing all text.");
            }
            characterTimingBytes = GC.GetAllocatedBytesForCurrentThread() - characterBefore;
        }
        if (characterTimingBytes != 0) throw new Exception("Prepared character timing, reveal or dismissal allocate: " + characterTimingBytes);
        GD.Print("XENO_TYPED_CHARACTER_TIMING_PASS runtime_bytes=", characterTimingBytes, " repeat=1024 exact_frames=74 saved_rate=1 source_delay=2 auto_close=61 confirm_reveal=1 confirm_dismiss=1 released_json=1");
        using (var motionSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":0},
             "entities":{"0":{"initialized":false,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},
             "catalog":[{"id":"native-motion","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
              {"type":"actor.motion_reset","args":{"actor":"0"}},
              {"type":"actor.motion","args":{"actor":"0","velocity":[0,1,0],"acceleration":[0,-3,0],"integration":"explicit"}},
              {"type":"actor.motion","args":{"actor":"0","velocity_z":2,"destination_from_actor":"0","destination_offset":[2,0,0],"capture_destination":true},"args_from":{"velocity_x":["vars","1024"]}},
              {"type":"actor.physics","args":{"actor":"0","collision":false,"ground":false,"elevation":false,"walkmesh":false,"restitution":0.5}},
              {"type":"actor.speed","args":{"actor":"0","value":2}},
              {"type":"actor.turn_rate","args":{"actor":"0","radians_per_tick":0.1}},
              {"type":"actor.interaction_offset","args":{"actor":"0","distance":1.5,"direction":[1,0,0]}},
              {"type":"actor.movement_zone","args":{"actor":"0","polygon":[[0,0],[100,0],[100,100],[0,100]]}},
              {"type":"actor.steer","args":{"actor":"0","period":16,"turn_radians":0.5,"turn_probability":0,"stop_when_straight":true}}
             ],"end":"complete"}]}}}]}
            """))
        {
            var motionBindings = new XenoSceneBindings(motionSource.RootElement, field, _audio, static (_, _) => null);
            var motionProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(motionSource.RootElement.GetProperty("catalog")[0], motionBindings);
            motionBindings.Seal();
            _events = new(world, new[] { motionProgram }, this, motionBindings.ClockObservers); motionBindings.Field.Events = _events; state = motionBindings.Field;
        }
        state.Variables.Write(1024, 3); _events.Start(0); _events.Drain();
        var integrator = field.ActorMotion["0"]; var capturedPosition = field.Actors["0"].Position;
        var physics = field.ActorPhysics["0"]; var zone = field.ActorZones["0"]; var steering = field.ActorSteering["0"];
        if (physics.Ground || physics.Elevation || physics.Walkmesh || physics.Collision != false || physics.Restitution != .5f || field.ActorSpeeds["0"] != 2 || field.ActorTurnRates["0"] != .1f || !field.ActorInteractionOffsets["0"].IsEqualApprox(new(1.5f, 0, 0))) throw new Exception("Typed movement configuration missed the authoritative scene owners.");
        if (field.SetActorPhysics("0", ground: true, restitution: float.NaN) != Error.InvalidParameter || physics.Ground || physics.Restitution != .5f || field.SteerActor("0", 0, 0, 0, true) != Error.InvalidParameter || steering.Calls != 1) throw new Exception("Invalid movement configuration mutated physics or steering.");
        if (integrator.Velocity != new Vector3(3, 1, 2) || integrator.Acceleration != new Vector3(0, -3, 0) || integrator.Integration != MotionIntegration.Explicit || integrator.Destination != capturedPosition + Vector3.Right * 2) throw new Exception("Compiled motion lost dynamic operands, component preservation or destination capture.");
        if (field.SetActorMotion("0", new(Velocity: new(X: 99), Acceleration: new(Y: float.NaN))) != Error.InvalidParameter || integrator.Velocity != new Vector3(3, 1, 2) || integrator.Acceleration.Y != -3) throw new Exception("Invalid motion partially mutated the actual integrator.");
        if (field.SetActorMotion("0", new(DestinationFromActor: "missing")) != Error.DoesNotExist || integrator.Destination != capturedPosition + Vector3.Right * 2) throw new Exception("Missing motion target replaced the captured destination.");
        field.AdvancePresentation();
        if (!field.Actors["0"].Position.IsEqualApprox(capturedPosition + new Vector3(3, 1, 2) / 30) || !Mathf.IsEqualApprox(integrator.Velocity.Y, .9f)) throw new Exception("Typed motion changed original explicit source-clock integration.");
        state.Variables.Write(1024, 9);
        for (int warm = 0; warm < 64; warm++) { _events.Start(0); _events.Drain(); }
        long motionBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < 4096; iteration++) { _events.Start(0); _events.Drain(); }
        long motionBytes = GC.GetAllocatedBytesForCurrentThread() - motionBefore;
        if (motionBytes != 0 || !ReferenceEquals(integrator, field.ActorMotion["0"]) || integrator.Velocity != new Vector3(9, 1, 2)) throw new Exception("Motion commands allocate, replace the actual integrator or retain stale operands: " + motionBytes);
        if (!ReferenceEquals(physics, field.ActorPhysics["0"]) || !ReferenceEquals(steering, field.ActorSteering["0"]) || !ReferenceEquals(zone, field.ActorZones["0"]) || steering.Calls != 4161 || steering.Walking) throw new Exception("Movement commands replace their owners or change steering cadence.");
        GD.Print("XENO_TYPED_MOTION_PASS runtime_bytes=", motionBytes, " repeat=4096 retained_integrator=1 bound_operands=1 captured_destination=1 explicit_source_clock=1 invalid_before_mutation=1 released_json=1");
        GD.Print("XENO_TYPED_MOVEMENT_PASS runtime_bytes=", motionBytes, " retained_physics=1 retained_steering=1 prepared_polygon=1 partial_updates=1 invalid_before_mutation=1");
        using (var travelSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{"0":{"initialized":false,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},
             "catalog":[{"id":"travel-batch","entry":"start","nodes":{
              "start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.stop","args":{"actor":"0"}},{"type":"actor.stop","args":{"actor":"1"}},
               {"type":"actor.move","args":{"actor":"0","destination":{"x":2,"z":3},"ticks":2},"await":true},
               {"type":"actor.move","args":{"actor":"1","destination":{"x":4,"y":1,"z":3},"ticks":4},"await":true}],"to":"arrived"}]},
              "arrived":{"transitions":[{"automatic":true,"commands":[{"type":"actor.face","args":{"actor":"1","angle":2}}],"end":"complete"}]}}},
             {"id":"source-jump","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,
              "effects":[{"op":"set","path":["entities","0","destination","x"],"value":4},{"op":"set","path":["entities","0","destination","y"],"value":2},{"op":"set","path":["entities","0","destination","z"],"value":6},{"op":"set","path":["entities","0","destination","ticks"],"value":4}],
              "commands":[{"type":"actor.jump","args":{"actor":"0","gravity":0.5},"args_from":{"destination":["entities","0","destination"],"ticks":["entities","0","destination","ticks"]},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var travelBindings = new XenoSceneBindings(travelSource.RootElement, field, _audio, static (_, _) => null);
            var travelPrograms = new FlowProgram<XenoWorld, XenoPresentation>[2];
            for (int slot = 0; slot < travelPrograms.Length; slot++) travelPrograms[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(travelSource.RootElement.GetProperty("catalog")[slot], travelBindings, waitSignal: slot, observerSlot: slot);
            travelBindings.Seal(); _events = new(world, travelPrograms, this, travelBindings.ClockObservers); travelBindings.Field.Events = _events; state = travelBindings.Field;
        }
        _events.Start(0); _events.Drain(); var retainedTravel = field.ActorJobs["0"];
        for (int tick = 0; tick < 3; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (_events.Status(0) != FlowStatus.AwaitingPresentation || field.ActorJobs.ContainsKey("0") || !field.ActorJobs.ContainsKey("1")) throw new Exception("A travel batch advanced before its last member.");
        field.AdvancePresentation(); _events.AdvanceTick();
        if (_events.Status(0) != FlowStatus.Complete || field.Actors["1"].Position != new Vector3(4, 1, 3) || !Mathf.IsEqualApprox(field.ActorHeadings["1"], Mathf.Pi / 2)) throw new Exception("Typed travel lost its last-member barrier, destination or continuation.");
        _events.Start(1); _events.Drain(); var jumpStart = field.Actors["0"].Position;
        for (int tick = 0; tick < 2; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (!field.Actors["0"].Position.IsEqualApprox(jumpStart.Lerp(new(4, 2, 6), .5f) + Vector3.Up)) throw new Exception("The source jump lost height, duration or its original gravity arc.");
        for (int tick = 0; tick < 2; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (_events.Status(1) != FlowStatus.Complete || field.Actors["0"].Position != new Vector3(4, 2, 6)) throw new Exception("A source jump did not finish at its bound three-dimensional destination.");
        _events.Start(0); _events.Drain(); var retiredTravelReceipt = field.ActorJobs["0"].Receipt!.Value;
        _events.Cancel(0);
        if (field.ActorJobs.Count != 0 || field.CancelActorTravel(retiredTravelReceipt)) throw new Exception("Travel retirement left a native job or accepted a stale receipt.");
        long travelBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long travelBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 1024; iteration++)
            {
                _events.Start(0); _events.Drain();
                if (!ReferenceEquals(field.ActorJobs["0"], retainedTravel)) throw new Exception("Travel replaced its authoritative actor record.");
                for (int tick = 0; tick < 4; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
            }
            travelBytes = GC.GetAllocatedBytesForCurrentThread() - travelBefore;
        }
        if (travelBytes != 0 || _events.Status(0) != FlowStatus.Complete) throw new Exception("Typed travel dispatch, source ticks or completion allocate: " + travelBytes);
        GD.Print("XENO_TYPED_TRAVEL_PASS runtime_bytes=", travelBytes, " repeat=1024 native_ticks=4096 shared_batch=1 jump_height=1 source_duration=1 retained_travel=1 exact_cancel=1 released_json=1");
        var citan=new CharacterState(2); world.Roster.AddInactive(citan); world.Roster.SetActive(new[]{0,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;
        var partyActors=new System.Collections.Generic.Dictionary<int,string> { [0]="0",[2]="1" };
        using (var source=JsonDocument.Parse("""
            {"source":{"field":21,"variable_signed":{"1024":true}},"world":{"vars":{"1024":0},"entities":{}},"catalog":[{"id":"party-formation","entry":"move","nodes":{
             "move":{"transitions":[{"automatic":true,"commands":[
              {"type":"party.move","args":{"slot":0,"x":1,"z":0,"angle":2},"await":true},
              {"type":"party.move","args":{"slot":1,"x":4,"z":0,"angle":6},"await":true},
              {"type":"party.move","args":{"slot":2,"x":8,"z":0},"await":true}],"to":"finish"}]},
             "finish":{"transitions":[{"automatic":true,"effects":[{"op":"add","path":["vars","1024"],"value":1}],"end":"complete"}]}}}]}
            """))
        {
            var bindings=new XenoSceneBindings(source.RootElement,field,_audio,static(_,_)=>null,partyActors:partyActors);
            var compiled=FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[0],bindings);
            bindings.Seal(); _events=new(world,new[]{compiled},this,bindings.ClockObservers); state=bindings.Field; state.Events=_events;
        }
        field.SetActorSpeed("0",30); field.SetActorSpeed("1",30);
        field.SetActorPosition("0",Vector3.Zero); field.SetActorPosition("1",new(2,0,0));
        _events.Start(0); _events.Drain();
        if (_events.Status(0)!=FlowStatus.AwaitingPresentation || field.ActorJobs.Count!=2) throw new Exception("An absent party slot completed the formation before its actual members.");
        field.AdvancePresentation(); _events.AdvanceTick();
        if (_events.Status(0)!=FlowStatus.AwaitingPresentation || field.ActorJobs.ContainsKey("0") || !field.ActorJobs.ContainsKey("1")) throw new Exception("Party formation lost its independent member completion: status="+_events.Status(0)+" jobs="+field.ActorJobs.Count+" first="+(field.ActorJobs.TryGetValue("0",out var early)?early.Ticks:-1)+" second="+(field.ActorJobs.TryGetValue("1",out var later)?later.Ticks:-1)+" position="+field.Actors["0"].Position);
        field.AdvancePresentation(); _events.AdvanceTick();
        if (_events.Status(0)!=FlowStatus.Complete || state.Variables.Read(1024,true)!=1 || !Mathf.IsEqualApprox(field.ActorHeadings["0"],Mathf.Pi/2) || !Mathf.IsEqualApprox(field.ActorHeadings["1"],3*Mathf.Pi/2)) throw new Exception("Party formation lost a source ending angle or resumed before the last member.");
        long partyBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                field.SetActorPosition("0",Vector3.Zero); field.SetActorPosition("1",new(2,0,0));
                _events.Start(0); _events.Drain();
                for (int tick=0;tick<2;tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
            }
            partyBytes=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        field.SetActorPosition("0",Vector3.Zero); field.SetActorPosition("1",new(2,0,0));
        _events.Start(0); _events.Drain(); var firstPartyReceipt=field.ActorJobs["0"].Receipt!.Value; _events.Cancel(0);
        if (field.ActorJobs.Count!=0 || field.CancelActorTravel(firstPartyReceipt) || partyBytes!=0 || !ReferenceEquals(citan,world.Roster.Active[1])) throw new Exception("Party travel allocated, copied character state or retained a cancelled child: "+partyBytes);
        world.Roster.SetActive(new[]{0});foreach(var fielded in world.Roster.Active)fielded.Available=true;
        GD.Print("XENO_TYPED_PARTY_TRAVEL_PASS runtime_bytes=",partyBytes," repeat=1024 native_batch=1 absent_slot=1 independent_completion=1 source_end_angles=1 exact_cancel=1 same_roster=1 released_json=1");
        using (var cameraSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{}},"catalog":[{"id":"camera-capture","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["presentation","camera","target","end"],"value":{"x":1,"y":2,"z":3}}],
              "commands":[{"type":"camera.geometry","args":{"distance":24,"vertical_fov":45,"azimuth":0.5,"pitch":30,"sprite_near":0.25}},
               {"type":"camera.script","args":{"enabled":true}},
               {"type":"camera.point","args":{"component":"eye","role":"end","position":{"x":7,"y":8,"z":9}}},
               {"type":"camera.point","args":{"component":"target","role":"end"},"args_from":{"position":["presentation","camera","eye","end"]}},
               {"type":"camera.capture","args":{"target":true,"position":true},"await":true}],"to":"captured"}]},
             "captured":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","camera-capture"]},
              "effects":[{"op":"copy","scope":"facts","path":["presentation","camera","eye","end"],"value_path":["eye"]},{"op":"copy","scope":"facts","path":["presentation","camera","target","end"],"value_path":["target"]}],
              "commands":[{"type":"camera.follow","args":{"actor":"0","ticks":2}}],"end":"complete"}]}}}]}
            """))
        {
            var cameraBindings = new XenoSceneBindings(cameraSource.RootElement, field, _audio, static (_, _) => null);
            var cameraProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(cameraSource.RootElement.GetProperty("catalog")[0], cameraBindings);
            cameraBindings.Seal(); _events = new(world, new[] { cameraProgram }, this, cameraBindings.ClockObservers); cameraBindings.Field.Events = _events; state = cameraBindings.Field;
        }
        field.CameraEye = new(9, 10, 11); field.CameraTarget = new(1, 2, 3);
        _events.Start(0); _events.Drain();
        if (_events.Status(0) != FlowStatus.Complete || field.CameraPoints[(int)CameraPart.Eye] != new CameraPoint(field.CameraEye, field.CameraEye) || field.CameraPoints[(int)CameraPart.Target] != new CameraPoint(field.CameraTarget, field.CameraTarget) || field.CameraScriptMode || field.CameraFollowId != "0" || field.CameraFollowTicks != 2 || field.Camera.Fov != 45 || field.SpriteNearClip != .25f) throw new Exception("Typed camera capture or point operands missed the actual camera endpoints.");
        float retainedDistance = field.CameraDistance;
        if (field.SetCameraGeometry(99, 0, 0, 0) != Error.InvalidParameter || field.CameraDistance != retainedDistance || field.SetCameraPoint(CameraPart.Eye, true, new(float.NaN, 0, 0)) != Error.InvalidParameter || field.CameraPoints[(int)CameraPart.Eye].End != field.CameraEye) throw new Exception("Invalid camera inputs partially changed the native camera.");
        for (int warm = 0; warm < 64; warm++) { _events.Start(0); _events.Drain(); }
        long cameraBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < 4096; iteration++) { _events.Start(0); _events.Drain(); }
        long cameraBytes = GC.GetAllocatedBytesForCurrentThread() - cameraBefore;
        if (cameraBytes != 0 || _events.Status(0) != FlowStatus.Complete) throw new Exception("Typed camera commands or record completion allocate: " + cameraBytes);
        GD.Print("XENO_TYPED_CAMERA_CAPTURE_PASS runtime_bytes=", cameraBytes, " repeat=4096 native_endpoints=1 bound_point=1 typed_record_results=1 owned_completion=1 invalid_before_mutation=1 released_json=1");
        using var drawingImage = Image.CreateEmpty(2, 2, false, Image.Format.Rgba8); drawingImage.Fill(Colors.White);
        using var drawingTexture = ImageTexture.CreateFromImage(drawingImage);
        CharacterAsset animationBank = null!, overlayBank = null!;
        using (var characterDefinition = Json.ParseString("""{"schema":1,"animation_hz":30,"frames":{"1":{"size":[2,2],"offset":[0,1]}},"animations":{}}""").AsGodotDictionary())
        using (var drawings = new Godot.Collections.Dictionary { ["1"] = drawingTexture })
        {
            using var animations = characterDefinition["animations"].AsGodotDictionary();
            for (int view = 0; view < 5; view++)
                foreach (string animation in new[] { "idle", "walk", "animation.7" })
                { using var frames = Json.ParseString("""[{"frame":1,"ticks":3}]""").AsGodotArray(); animations[animation + "." + view] = frames; }
            if (CharacterAsset.Load(characterDefinition, drawings, 30, out animationBank) != Error.Ok || CharacterAsset.Load(characterDefinition, drawings, 30, out overlayBank, "special.") != Error.Ok) throw new Exception("Native animation fixture failed to import.");
            animationBank.AnchorDepthBias = overlayBank.AnchorDepthBias = .125f;
            if (field.SetCharacter("0", animationBank) != Error.Ok) throw new Exception("Native animation fixture failed to bind.");
        }
        using (var animationSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{}},"catalog":[{"id":"native-animation","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,
             "commands":[{"type":"actor.animation","args":{"actor":"0","animation":7}},{"type":"actor.animation_wait","args":{"actor":"0"},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var animationBindings = new XenoSceneBindings(animationSource.RootElement, field, _audio, static (_, _) => null);
            var animationProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(animationSource.RootElement.GetProperty("catalog")[0], animationBindings);
            animationBindings.Seal(); _events = new(world, new[] { animationProgram }, this, animationBindings.ClockObservers); animationBindings.Field.Events = _events; state = animationBindings.Field;
        }
        _events.Start(0); _events.Drain();
        for (int tick = 0; tick < 2; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (_events.Status(0) != FlowStatus.AwaitingPresentation) throw new Exception("A source animation completed early.");
        field.AdvancePresentation(); _events.AdvanceTick();
        if (_events.Status(0) != FlowStatus.Complete || field.ActorForcedAnimations.ContainsKey("0")) throw new Exception("Native animation completion did not release its owned source wait.");
        _events.Start(0); _events.Drain(); _events.Cancel(0);
        for (int tick = 0; tick < 4; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (_events.Status(0) != FlowStatus.Cancelled) throw new Exception("A cancelled animation wait resumed its retired owner.");
        long animationBytes = 0, animationDispatchBytes = 0, animationTickBytes = 0, animationEventBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long animationBefore = GC.GetAllocatedBytesForCurrentThread();
            animationDispatchBytes = animationTickBytes = animationEventBytes = 0;
            for (int iteration = 0; iteration < 1024; iteration++)
            {
                long phase = GC.GetAllocatedBytesForCurrentThread(); _events.Start(0); _events.Drain(); animationDispatchBytes += GC.GetAllocatedBytesForCurrentThread() - phase;
                for (int tick = 0; tick < 3; tick++)
                {
                    phase = GC.GetAllocatedBytesForCurrentThread(); field.AdvancePresentation(); animationTickBytes += GC.GetAllocatedBytesForCurrentThread() - phase;
                    phase = GC.GetAllocatedBytesForCurrentThread(); _events.AdvanceTick(); animationEventBytes += GC.GetAllocatedBytesForCurrentThread() - phase;
                }
            }
            animationBytes = GC.GetAllocatedBytesForCurrentThread() - animationBefore;
        }
        if (animationBytes != 0 || _events.Status(0) != FlowStatus.Complete) throw new Exception($"Native actor animation allocates: total={animationBytes}, dispatch={animationDispatchBytes}, native_tick={animationTickBytes}, event_tick={animationEventBytes}.");
        GD.Print("XENO_TYPED_ANIMATION_WAIT_PASS runtime_bytes=", animationBytes, " repeat=1024 native_ticks=3072 actor_completion=1 exact_cancel=1 original_release=1 pending_command_scan=0 released_json=1");
        if (field.SetCharacter("1", animationBank) != Error.Ok || field.SetCharacter("0", overlayBank) != Error.Ok) throw new Exception("Prepared character banks failed to compose.");
        var firstSprite = field.Actors["0"].GetNode<AnimatedSprite3D>("Sprite"); var secondSprite = field.Actors["1"].GetNode<AnimatedSprite3D>("Sprite");
        var compositeFrames = firstSprite.SpriteFrames; var actualHeader = field.CharacterDefinitions["0"]; int bankCount = field.CharacterAssets.Count;
        if (!compositeFrames.HasAnimation("special.animation.7.4") || secondSprite.SpriteFrames.HasAnimation("special.animation.7.4") || bankCount != 3) throw new Exception("A prepared overlay changed another actor or duplicated its source banks.");
        for (int warm = 0; warm < 64; warm++) { field.SetCharacter("0", animationBank); field.SetCharacter("0", overlayBank); }
        long bankBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < 1024; iteration++)
            if (field.SetCharacter("0", animationBank) != Error.Ok || field.SetCharacter("0", overlayBank) != Error.Ok) throw new Exception("A cached character bank failed to bind.");
        long bankBytes = GC.GetAllocatedBytesForCurrentThread() - bankBefore;
        if (bankBytes != 0 || field.CharacterAssets.Count != bankCount || firstSprite.SpriteFrames != compositeFrames || !ReferenceEquals(actualHeader, field.CharacterDefinitions["0"])) throw new Exception("Character assignment copies banks, grows asset storage or replaces the actor header: " + bankBytes);
        actualHeader.ViewAxis = "x";
        if (field.RemoveActorAnimationBank("0", "special.") != Error.Ok || firstSprite.SpriteFrames.HasAnimation("special.animation.7.4") || actualHeader.ViewAxis != "x" || secondSprite.SpriteFrames != animationBank.Frames) throw new Exception("Removing an overlay changed actor settings or another actor's bank.");
        bankCount = field.CharacterAssets.Count;
        for (int repeat = 0; repeat < 16; repeat++) field.RemoveActorAnimationBank("0", "special.");
        if (field.CharacterAssets.Count != bankCount) throw new Exception("Removing an absent bank keeps creating resources.");
        GD.Print("XENO_TYPED_CHARACTER_BANK_PASS runtime_bytes=", bankBytes, " assignments=2048 retained_header=1 cached_composition=1 shared_drawings=1 independent_actors=1 bounded_removal=1");
        using (var doorSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{}},"catalog":[
             {"id":"door-open","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.door","args":{"actor":"0","open":true,"radians":1.2,"ticks":4},"await":true}],"end":"complete"}]}}},
             {"id":"door-close","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.door","args":{"actor":"0","open":false,"radians":1.2,"ticks":4},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var doorBindings = new XenoSceneBindings(doorSource.RootElement, field, _audio, static (_, _) => null);
            var doorPrograms = new FlowProgram<XenoWorld, XenoPresentation>[2];
            for (int slot = 0; slot < doorPrograms.Length; slot++) doorPrograms[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(doorSource.RootElement.GetProperty("catalog")[slot], doorBindings, waitSignal: slot, observerSlot: slot);
            doorBindings.Seal(); _events = new(world, doorPrograms, this, doorBindings.ClockObservers); doorBindings.Field.Events = _events; state = doorBindings.Field;
        }
        field.Actors["0"].Rotation = new(0, .1f, 0); _events.Start(0); _events.Drain();
        for (int tick = 0; tick < 2; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (_events.Status(0) != FlowStatus.AwaitingPresentation || !Mathf.IsEqualApprox(field.Actors["0"].Rotation.Y, .7f)) throw new Exception("The door lost its original closed angle or source duration.");
        for (int tick = 0; tick < 2; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (_events.Status(0) != FlowStatus.Complete || !Mathf.IsEqualApprox(field.Actors["0"].Rotation.Y, 1.3f)) throw new Exception("The door did not finish at its authored open angle.");
        _events.Start(1); _events.Drain(); field.AdvancePresentation(); _events.AdvanceTick(); var cancelledDoor = field.ActorRotations["0"].Receipt!.Value;
        _events.Cancel(1); float stoppedDoor = field.Actors["0"].Rotation.Y;
        field.AdvancePresentation(); _events.AdvanceTick();
        if (field.CancelActorRotation(cancelledDoor) || field.Actors["0"].Rotation.Y != stoppedDoor || _events.Status(1) != FlowStatus.Cancelled) throw new Exception("Door cancellation moved the actor or accepted a stale receipt.");
        long doorBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long doorBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 512; iteration++)
                for (int slot = 0; slot < 2; slot++)
                {
                    _events.Start(slot); _events.Drain();
                    for (int tick = 0; tick < 4; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
                }
            doorBytes = GC.GetAllocatedBytesForCurrentThread() - doorBefore;
        }
        if (doorBytes != 0 || !Mathf.IsEqualApprox(field.Actors["0"].Rotation.Y, .1f) || field.ActorRotations.Count != 0) throw new Exception("Door source ticks or completion allocate or drift from the original closed pose: " + doorBytes);
        _events.Start(0); _events.Drain(); field.RemoveActor("0"); _events.Drain();
        if (_events.Status(0) != FlowStatus.Complete || field.ActorRotations.Count != 0) throw new Exception("Removing a door left an owned wait blocked.");
        GD.Print("XENO_TYPED_DOOR_PASS runtime_bytes=", doorBytes, " cycles=512 source_ticks=4096 closed_pose=1 exact_cancel=1 removed_completion=1 released_json=1");
        using (var cameraTrackSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{}},"catalog":[{"id":"camera-tracks","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"effects":[
              {"op":"set","path":["presentation","camera","eye","start"],"value":{"x":0,"y":0,"z":10}},
              {"op":"set","path":["presentation","camera","eye","end"],"value":{"x":4,"y":0,"z":10}},
              {"op":"set","path":["presentation","camera","target","start"],"value":{"x":0,"y":0,"z":0}},
              {"op":"set","path":["presentation","camera","target","end"],"value":{"x":4,"y":0,"z":0}}],"commands":[
              {"type":"camera.geometry","args":{"distance":24,"vertical_fov":45,"azimuth":0,"pitch":30}},
              {"type":"camera.script","args":{"enabled":true}},
              {"type":"camera.snap","args":{"component":"eye","destination":{"x":0,"y":0,"z":10}}},
              {"type":"camera.snap","args":{"component":"target","destination":{"x":0,"y":0,"z":0}}},
              {"type":"screen.fade","args":{"direction":"out","ticks":4}},
              {"type":"screen.color_effect","args":{"color":[1,0,0],"ticks":4,"blend":"add","clock":"actors"}},
              {"type":"camera.interpolate","args":{"component":"eye","ticks":4,"snap_start":true},"await":true},
              {"type":"camera.interpolate","args":{"component":"target","ticks":4,"snap_start":true},"await":true},
              {"type":"camera.scale","args":{"value":2,"ticks":4},"await":true},
              {"type":"camera.orbit","args":{"sector":2,"ticks":4},"await":true}],"to":"end"}]},
             "end":{"transitions":[{"automatic":true,"commands":[{"type":"screen.prompt","args":{"text":"Ready","visible":true}}],"end":"complete"}]}}}]}
            """))
        {
            var trackBindings = new XenoSceneBindings(cameraTrackSource.RootElement, field, _audio, static (_, _) => null);
            var trackProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(cameraTrackSource.RootElement.GetProperty("catalog")[0], trackBindings);
            trackBindings.Seal(); _events = new(world, new[] { trackProgram }, this, trackBindings.ClockObservers); trackBindings.Field.Events = _events; state = trackBindings.Field;
        }
        _events.Start(0); _events.Drain();
        for (int tick = 0; tick < 2; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (_events.Status(0) != FlowStatus.AwaitingPresentation || !field.CameraEye.IsEqualApprox(new(2, 0, 10)) || !field.CameraTarget.IsEqualApprox(new(2, 0, 0)) || !Mathf.IsEqualApprox(field.CameraScale, 1.5f) || !Mathf.IsEqualApprox(field.OrbitHeading, Mathf.Pi / 4) || !Mathf.IsEqualApprox(field.ScreenFade.Color.A, .5f)) throw new Exception("Typed camera tracks lost a source key or completed their shared batch early.");
        for (int tick = 0; tick < 2; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (_events.Status(0) != FlowStatus.Complete || field.CameraEye != new Vector3(4, 0, 10) || field.CameraTarget != new Vector3(4, 0, 0) || field.ScreenFade.Color.A != 1 || field.InputPrompt.Text != "Ready") throw new Exception("Native camera or screen completion missed its final source key.");
        _events.Start(0); _events.Drain(); field.AdvancePresentation(); _events.AdvanceTick();
        var cameraLease = field.CameraTracks[(int)CameraPart.Eye].Receipt!.Value; var stoppedCamera = field.CameraEye;
        _events.Cancel(0); field.AdvancePresentation(); _events.AdvanceTick();
        if (field.CancelCameraTrack(cameraLease) || field.CameraEye != stoppedCamera || Array.Exists(field.CameraTracks, static track => track.Active)) throw new Exception("Camera cancellation moved the source pose or left a channel active.");
        long cameraTrackBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long trackBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 1024; iteration++)
            {
                _events.Start(0); _events.Drain();
                for (int tick = 0; tick < 4; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
            }
            cameraTrackBytes = GC.GetAllocatedBytesForCurrentThread() - trackBefore;
        }
        if (cameraTrackBytes != 0 || _events.Status(0) != FlowStatus.Complete) throw new Exception("Camera or screen dispatch, native source ticks or completion allocate: " + cameraTrackBytes);
        GD.Print("XENO_TYPED_CAMERA_TRACKS_PASS runtime_bytes=", cameraTrackBytes, " repeat=1024 source_ticks=4096 shared_batch=4 original_keys=1 exact_cancel=1 typed_fades=1 retained_blend_material=1 released_json=1");
        field.Camera.SetPerspective(60, .05f, 1000);
        using (var framingSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":3},"entities":{}},"catalog":[{"id":"typed-framing","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[
              {"type":"camera.fit","args":{"actors":["1"],"reference_distance":8,"minimum_distance":2,"radius":80,"reference_size":[320,224],"response":0.5,"snap":true}},
              {"type":"camera.frame","args":{}},
              {"type":"lighting.directional","args":{"id":"source-key","color":[0.125,0.125,0.125],"color_space":"linear","direction":[1,-1,0]}},
              {"type":"environment.ambient","args":{"color":[0.125,0.125,0.125],"color_space":"linear"}},
              {"type":"environment.fog","args":{"color":[0.25,0.5,0.75],"near":1,"far":100}},
              {"type":"camera.shake","args":{"amplitude":[1,2,3],"ticks":4,"pattern":"alternate","space":"world","period":2}},
              {"type":"presentation.pause","args":{"domain":"actors","ticks":2}},
              {"type":"camera.bind","args":{"component":"target","actor":"1","other_actor":"1","height":1,"ticks":4}},
              {"type":"camera.channel","args":{"channel":"distance","start":8,"end":12,"ticks":4}},
              {"type":"camera.channel","args":{"channel":"heading","start":0,"end":1,"ticks":4,"relative_start":true,"relative_end":true}},
              {"type":"camera.channel","args":{"channel":"target_height","ticks":4},"args_from":{"end":["vars","1024"]}},
              {"type":"camera.scale","args":{"value":1,"ticks":4},"await":true},
              {"type":"camera.wait","args":{"components":["scale"],"clock":"actors"},"await":true}],"to":"end"}]},
             "end":{"transitions":[{"automatic":true,"commands":[{"type":"camera.restore","args":{}}],"end":"complete"}]}}}]}
            """))
        {
            var framingBindings = new XenoSceneBindings(framingSource.RootElement, field, _audio, static (_, _) => null);
            var framingProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(framingSource.RootElement.GetProperty("catalog")[0], framingBindings);
            framingBindings.Seal(); _events = new(world, new[] { framingProgram }, this, framingBindings.ClockObservers); framingBindings.Field.Events = _events; state = framingBindings.Field;
        }
        _events.Start(0); _events.Drain();
        var authoredAmbient = field.FieldEnvironment.Environment.AmbientLightColor;
        if (!Mathf.IsEqualApprox(authoredAmbient.R, new Color(.125f, .125f, .125f).LinearToSrgb().R) || !field.FieldEnvironment.Environment.FogEnabled || field.FieldEnvironment.Environment.FogDepthEnd != 100) throw new Exception("Typed environment commands lost color conversion or fog configuration.");
        if (field.SetAmbientLight(new(float.NaN, 0, 0)) != Error.InvalidParameter || field.FieldEnvironment.Environment.AmbientLightColor != authoredAmbient || field.SetDepthFog(Colors.Red, 10, 5) != Error.InvalidParameter || field.FieldEnvironment.Environment.FogDepthEnd != 100) throw new Exception("Invalid environment commands partially changed native rendering state.");
        float frameHeading = field.CameraFrame.Heading;
        if (!field.CameraFrame.Active || field.CameraFit != null || field.CameraWaitCount != 1) throw new Exception("Typed framing did not suspend its actual fit owner or register its camera subscription.");
        for (int tick = 0; tick < 2; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (!Mathf.IsEqualApprox(field.CameraFrame.Distance, 10) || !Mathf.IsEqualApprox(field.CameraFrame.Heading, frameHeading + .5f) || !Mathf.IsEqualApprox(field.CameraFrame.TargetHeight, 1.5f)) throw new Exception("Typed camera frame channels lost source-clock interpolation or their bound operand.");
        for (int tick = 0; tick < 2; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
        if (_events.Status(0) != FlowStatus.Complete || field.CameraFrame.Active || field.CameraFit == null || field.CameraWaitCount != 0) throw new Exception("Typed frame restoration or camera subscription completion lost its owner.");
        if (field.CameraShakeAmplitude != new Vector3(1, 2, 3)) throw new Exception("Typed camera shake lost its final source key.");
        _events.Start(0); _events.Drain(); _events.Cancel(0);
        if (field.CameraWaitCount != 0) throw new Exception("Cancelled flow left an active camera subscription.");
        long framingBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long framingBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 1024; iteration++)
            {
                _events.Start(0); _events.Drain();
                for (int tick = 0; tick < 4; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
            }
            framingBytes = GC.GetAllocatedBytesForCurrentThread() - framingBefore;
        }
        if (framingBytes != 0 || _events.Status(0) != FlowStatus.Complete || field.CameraWaitCount != 0) throw new Exception("Typed native camera framing or wait completion allocate: " + framingBytes);
        GD.Print("XENO_TYPED_CAMERA_FRAMING_PASS runtime_bytes=", framingBytes, " repeat=1024 source_ticks=4096 bound_channels=1 retained_fit=1 restored_owner=1 exact_wait_cancel=1 typed_lighting=1 typed_fog=1 typed_shake=1 actor_pause=1 released_json=1");
        var originalFit=field.CameraFit;var maskActor=new Node3D { Position=new(100,0,0) };field.Geometry.AddChild(maskActor);field.Actors.Add("camera-mask-test",maskActor);
        var selectedFit=new CameraFitting { Actors=["camera-mask-test","unloaded","1"],SelectionMask=1,ReferenceSize=new(320,224),ReferenceDistance=8,MinimumDistance=2,Radius=80,Response=1,Snap=true,VisibleOnly=false };
        if (field.FitCamera(selectedFit)!=Error.Ok) throw new Exception("An unselected camera candidate required a loaded actor.");
        field.AdvancePresentation();if (field.CameraTarget!=maskActor.Position) throw new Exception("Camera framing included an unselected actor.");
        selectedFit.SelectionMask=4;
        if (field.FitCamera(selectedFit)!=Error.Ok) throw new Exception("Camera selection could not change in place.");
        field.AdvancePresentation();if (field.CameraTarget!=field.Actors["1"].Position) throw new Exception("Camera selection did not follow its actual actor.");
        long cameraMaskBytes=0;
        for (int pass=0;pass<2;pass++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++) { selectedFit.SelectionMask=(repeat&1)==0?1UL:4UL;if (field.FitCamera(selectedFit)!=Error.Ok) throw new Exception("Prepared camera selection failed.");field.AdvancePresentation(); }
            cameraMaskBytes=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (cameraMaskBytes!=0 || field.FitCamera(originalFit)!=Error.Ok) throw new Exception("Camera selection allocated or replaced its original fit owner.");
        field.RemoveActor("camera-mask-test");
        GD.Print("XENO_TYPED_CAMERA_SELECTION_PASS runtime_bytes=",cameraMaskBytes," in_place_mask=1 unloaded_unselected=1 actual_actors=1");
        using (var querySource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1026":true,"1028":true}},"world":{"vars":{"1026":0,"1028":0},"entities":{"1":{"initialized":false,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},"catalog":[{"id":"scene-query","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.collision_surface","args":{"actor":"1","enabled":true}},{"type":"actor.surface_probe","args":{"actor":"1","target":"1"},"await":true}],"to":"contact"}]},
             "contact":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","scene-query"]},"effects":[{"op":"copy","scope":"facts","path":["entities","1","surface_contact"],"value_path":["intersects"]},{"op":"copy","scope":"facts","path":["vars","1026"],"value_path":["height"]}],"commands":[{"type":"camera.measure_orbit","args":{},"await":true}],"to":"orbit"}]},
             "orbit":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","scene-query"]},"effects":[{"op":"copy","scope":"facts","path":["vars","1028"],"value_path":["distance"],"scale":32}],"commands":[{"type":"actor.in_view","args":{"actor":"1","viewport":[320,224],"rectangle":[33,33,255,159]},"await":true}],"to":"visible"}]},
             "visible":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","scene-query"]},"effects":[{"op":"copy","scope":"facts","path":["entities","1","enabled"],"value_path":["visible"]}],"to":"decision"}]},
             "decision":{"transitions":[{"automatic":true,"when":{"path":["entities","1","enabled"],"value":true},"effects":[{"op":"set","path":["vars","1026"],"value":7}],"end":"complete"},{"automatic":true,"effects":[{"op":"set","path":["vars","1026"],"value":8}],"end":"complete"}]}}}]}
            """))
        {
            var queryBindings = new XenoSceneBindings(querySource.RootElement, field, _audio, static (_, _) => null);
            var queryProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(querySource.RootElement.GetProperty("catalog")[0], queryBindings);
            queryBindings.Seal(); _events = new(world, new[] { queryProgram }, this, queryBindings.ClockObservers); queryBindings.Field.Events = _events; state = queryBindings.Field;
        }
        field.Camera.Position = Vector3.Zero; field.Camera.Rotation = Vector3.Zero; field.Actors["1"].Position = new(0, 0, -5);
        field.SetCameraPoint(CameraPart.Eye, true, new(0, 3, 4)); field.SetCameraPoint(CameraPart.Target, true, Vector3.Zero);
        _events.Start(0); _events.Drain();
        if (_events.Status(0) != FlowStatus.Complete || state.Entities[1].SurfaceContact || !state.Entities[1].Enabled || state.Variables.Read(1026, true) != 7 || state.Variables.Read(1028, true) != 160) throw new Exception("Typed native queries lost boolean, numeric, or source-scaled results.");
        field.Actors["1"].Position = new(0, 0, 5); _events.Start(0); _events.Drain();
        if (state.Entities[1].Enabled || state.Variables.Read(1026, true) != 8) throw new Exception("A false visibility result took the true branch.");
        field.Actors["1"].Position = new(0, 0, -5);
        for (int warm = 0; warm < 64; warm++) { _events.Start(0); _events.Drain(); }
        long queryBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < 4096; iteration++) { _events.Start(0); _events.Drain(); }
        long queryBytes = GC.GetAllocatedBytesForCurrentThread() - queryBefore;
        if (queryBytes != 0) throw new Exception("Typed native scene queries or result delivery allocate: " + queryBytes);
        GD.Print("XENO_TYPED_SCENE_QUERIES_PASS runtime_bytes=", queryBytes, " repeat=4096 typed_queries=3 boolean_results=1 numeric_results=1 scaled_source_words=1 prepared_faces=1 released_json=1");
        using (var regionSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1028":true}},"world":{"vars":{"1028":0},"entities":{"1":{"initialized":false,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},"catalog":[{"id":"region-check","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"when":{"path":["entities","1","position"],"op":"inside_polygon","value":[[-1,-1],[1,-1],[1,1],[-1,1]],"plane_height":0},"effects":[{"op":"add","path":["vars","1028"],"value":1}],"end":"complete"}]}}}]}
            """))
        {
            var regionBindings = new XenoSceneBindings(regionSource.RootElement, field, _audio, static (_, _) => null);
            var regionProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(regionSource.RootElement.GetProperty("catalog")[0], regionBindings, waitSignal: 0, observerSlot: 0);
            regionBindings.Seal(); _events = new(world, new[] { regionProgram }, this, regionBindings.ClockObservers); regionBindings.Field.Events = _events; state = regionBindings.Field;
        }
        field.SetActorBounds("1", height: .75f); field.Actors["1"].Position = Vector3.Zero;
        _events.Start(0); _events.Drain(); _events.AdvanceTick();
        if (_events.Status(0) != FlowStatus.AwaitingSignal) throw new Exception("A trigger plane included a foot exactly on its plane.");
        field.Actors["1"].Position = new(0, -.75f, 0); _events.AdvanceTick();
        if (_events.Status(0) != FlowStatus.AwaitingSignal) throw new Exception("A trigger plane included the top boundary of its actor span.");
        field.Actors["1"].Position = new(0, -.5f, 0); field.SetActorBounds("1", height: .25f); _events.AdvanceTick();
        if (_events.Status(0) != FlowStatus.AwaitingSignal) throw new Exception("A region condition used a copied actor height.");
        field.SetActorBounds("1", height: .75f);
        for (int render = 0; render < 16; render++) field._Process(1d / 240);
        if (_events.Status(0) != FlowStatus.AwaitingSignal) throw new Exception("Render interpolation advanced a source trigger.");
        _events.AdvanceTick(); if (_events.Status(0) != FlowStatus.Complete) throw new Exception("A native actor position or height change did not wake its indexed source-clock condition.");
        long regionBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long regionBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 1024; repeat++)
            {
                field.Actors["1"].Position = new(2, -.5f, 0); _events.Start(0); _events.Drain();
                field.Actors["1"].Position = new(1.01f, -.5f, 0); _events.AdvanceTick();
                if (_events.Status(0) != FlowStatus.Complete) throw new Exception("A source region lost inclusive quantized boundaries.");
            }
            regionBytes = GC.GetAllocatedBytesForCurrentThread() - regionBefore;
        }
        if (regionBytes != 0) throw new Exception("Source region observation or native position reads allocate: " + regionBytes);
        GD.Print("XENO_TYPED_SOURCE_REGIONS_PASS runtime_bytes=", regionBytes, " repeat=1024 actual_position=1 actual_height=1 strict_plane=1 source_quantization=1 indexed_clock=1 released_json=1");
        using (var conditionSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true,"1026":true,"1028":true}},"world":{"vars":{"1024":4,"1026":0,"1028":0},"entities":{}},"catalog":[{"id":"native-conditions","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[
              {"type":"actor.position","args":{"actor":"1","position":{"x":0,"y":0,"z":0}}},
              {"type":"actor.physics","args":{"actor":"1","ground":false,"walkmesh":false}},
              {"type":"actor.motion","args":{"actor":"1","velocity":[30,0,0],"acceleration":[0,0,0],"angular_velocity":[0,0,0],"angular_acceleration":[0,0,0],"local":false,"destination":{"x":4,"y":0,"z":0},"capture_destination":true}},
              {"type":"actor.motion_wait","args":{"actor":"1","component":"position_x","comparison":"gte"},"args_from":{"value":["vars","1024"]},"await":true},
              {"type":"actor.distance_wait","args":{"actor":"1","motion_destination":true,"radius":0.25,"comparison":"lt","axes":"xz","position_quantum":0.015625},"await":true}],"to":"stopping"}]},
             "stopping":{"transitions":[{"automatic":true,"commands":[{"type":"actor.motion_reset","args":{"actor":"1"}},{"type":"actor.motion_wait","args":{"actor":"1","component":"velocity_x","value":0},"await":true}],"to":"stopped"}]},
             "stopped":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","native-conditions"]},"effects":[{"op":"copy","scope":"facts","path":["vars","1026"],"value_path":["value"]},{"op":"copy","scope":"facts","path":["vars","1028"],"value_path":["actor_tick"]}],"commands":[{"type":"actor.face_point","args":{"actor":"1","position":{"x":4,"y":0,"z":4},"ticks":4}},{"type":"actor.turn_wait","args":{"actor":"1"},"await":true}],"to":"turned"}]},
             "turned":{"transitions":[{"automatic":true,"end":"complete"}]}}}]}
            """))
        {
            var conditionBindings = new XenoSceneBindings(conditionSource.RootElement, field, _audio, static (_, _) => null);
            var conditionProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(conditionSource.RootElement.GetProperty("catalog")[0], conditionBindings);
            conditionBindings.Seal(); _events = new(world, new[] { conditionProgram }, this, conditionBindings.ClockObservers); conditionBindings.Field.Events = _events; state = conditionBindings.Field;
        }
        _events.Start(0); _events.Drain();
        if (field.ActorConditionCount != 2) throw new Exception("A source batch did not own both native motion conditions.");
        for (int tick = 0; tick < 3; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); if (field.ActorConditionCount != 2) throw new Exception("An actor condition completed before its source key."); }
        field.AdvancePresentation(); _events.AdvanceTick();
        if (field.ActorConditionCount != 1 || field.Actors["1"].Position != new Vector3(4,0,0) || field.ActorMotion.ContainsKey("1")) throw new Exception("Motion/distance completion lost its shared barrier or continuation.");
        field.AdvancePresentation(); _events.AdvanceTick();
        if (_events.Status(0) != FlowStatus.AwaitingPresentation || field.ActorConditionCount != 1 || state.Variables.Read(1026, true) != 0 || state.Variables.Read(1028, false) != (ushort)field.ActorPresentationTick) throw new Exception("An actor condition lost its typed value, source-tick result or turn continuation.");
        for (int tick = 0; tick < 3; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); if (_events.Status(0) != FlowStatus.AwaitingPresentation) throw new Exception("A native turn completed before its authored duration."); }
        field.AdvancePresentation(); _events.AdvanceTick();
        if (_events.Status(0) != FlowStatus.Complete || field.ActorConditionCount != 0) throw new Exception("A native turn did not release its source condition exactly once.");
        _events.Start(0); _events.Drain(); _events.Cancel(0); field.ResetActorMotion("1");
        if (field.ActorConditionCount != 0) throw new Exception("Cancelling a batch left a native actor condition active.");
        long conditionBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long conditionBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 1024; repeat++)
            {
                _events.Start(0); _events.Drain();
                for (int tick = 0; tick < 9; tick++) { field.AdvancePresentation(); _events.AdvanceTick(); }
                if (_events.Status(0) != FlowStatus.Complete || field.ActorConditionCount != 0) throw new Exception("An actor condition slot was lost during reuse.");
            }
            conditionBytes = GC.GetAllocatedBytesForCurrentThread() - conditionBefore;
        }
        if (conditionBytes != 0) throw new Exception("Native actor conditions or result delivery allocate: " + conditionBytes);
        field.PrepareActorConditions(4); var transientActor = new Node3D(); field.Geometry.AddChild(transientActor); field.Actors.Add("77", transientActor);
        int removedConditions = 0; ActorConditionCompletion removedCondition = (in PresentationReceipt _, in ActorConditionResult result) => { if (result.End == ActorConditionEnd.Removed) removedConditions++; };
        field.WaitForActorMotion("77", MotionMeasure.PositionX, new(100, ThresholdComparison.Greater), new PresentationReceipt(4000,0,1), removedCondition);
        field.WaitForActorDistance("1", new(new(0, ThresholdComparison.Less), Target: "77"), new PresentationReceipt(4001,0,1), removedCondition);
        field.WaitForActorMotion("1", MotionMeasure.PositionY, new(100, ThresholdComparison.Greater), new PresentationReceipt(4002,0,1), removedCondition);
        field.RemoveActor("77");
        if (removedConditions != 2 || field.ActorConditionCount != 1 || !field.CancelActorCondition(new PresentationReceipt(4002,0,1)) || field.ActorConditionCount != 0) throw new Exception("Removal did not release the source/target subscriptions while retaining an unrelated condition.");
        GD.Print("XENO_TYPED_ACTOR_CONDITIONS_PASS runtime_bytes=", conditionBytes, " repeat=1024 source_ticks=9216 shared_batch=2 typed_value=1 typed_tick=1 turn_wait=1 fixed_slots=1 constant_time_cancel=1 removed_source_and_target=1 no_key_copies=1 released_json=1");
        var cueOwner = new Node3D(); field.Geometry.AddChild(cueOwner); field.Actors.Add("77", cueOwner);
        using (var trackSource = Json.ParseString("""{"positions":[[0,0,0],[1,0,0],[2,0,0]],"rotations":[[0,0,0,1],[0,0,0,1],[0,0,0,1]],"hz":30}""").AsGodotDictionary())
            if (field.SetTransformTrack("cue.step", trackSource) != Error.Ok) throw new Exception("The prepared native cue track did not load.");
        using (var cueSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":1},"entities":{},"checkpoint":{"pending":false,"position":{"x":0.5,"y":0,"z":0},"layer":0,"heading":0,"camera_sector":0}},"catalog":[{"id":"native-cues","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.owner","args":{"actor":"1","owner":"77"}},{"type":"actor.visible","args":{"actor":"1","visible":true}},
              {"type":"actor.transform_track","args":{"actor":"1","track":"cue.step"}},{"type":"actor.offset","args":{"actor":"1"},"args_from":{"offset":["checkpoint","position"]}},
              {"type":"actor.protect","args":{"actor":"1"},"args_from":{"ticks":["vars","1024"]}},{"type":"actor.clear_owned","args":{"actor":"77"}},{"type":"wait","args":{"ticks":1},"await":true}],"to":"clear"}]},
             "clear":{"transitions":[{"automatic":true,"commands":[{"type":"actor.clear_owned","args":{"actor":"77"}}],"end":"complete"}]}}}]}
            """))
        {
            var cueBindings = new XenoSceneBindings(cueSource.RootElement, field, _audio, static (_, _) => null);
            var cueProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(cueSource.RootElement.GetProperty("catalog")[0], cueBindings);
            cueBindings.Seal(); _events = new(world, new[] { cueProgram }, this, cueBindings.ClockObservers); cueBindings.Field.Events = _events; state = cueBindings.Field;
        }
        _events.Start(0); _events.Drain();
        if (!field.Actors["1"].Visible || field.Actors["1"].Position != new Vector3(.5f,0,0)) throw new Exception("Typed protection or bound offsets lost the actual native actor.");
        double protection = field.ActorProtectionUntil["1"];
        if (field.ApplyCharacterCue(new() { Kind = CharacterCueKind.Owner, Actor = "77", Target = "1" }) != Error.CyclicLink || field.ApplyCharacterCue(new() { Kind = CharacterCueKind.Protect, Actor = "1", Ticks = double.NaN }) != Error.InvalidParameter || field.ActorProtectionUntil["1"] != protection) throw new Exception("Invalid cue ownership or timing partially changed presentation state.");
        field.AdvancePresentation(); _events.AdvanceTick();
        if (_events.Status(0) != FlowStatus.Complete || field.Actors["1"].Visible || field.Actors["1"].Position != Vector3.Right) throw new Exception("Typed ownership cleanup lost its source protection deadline or retained a stopped transform track.");
        long cueBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long cueBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 1024; repeat++) { _events.Start(0); _events.Drain(); field.AdvancePresentation(); _events.AdvanceTick(); }
            cueBytes = GC.GetAllocatedBytesForCurrentThread() - cueBefore;
        }
        if (cueBytes != 0 || field.Actors["1"].Visible) throw new Exception("Native cue dispatch, ownership cleanup or transform playback allocate: " + cueBytes);
        field.RemoveActor("77"); field.ApplyCharacterCue(new() { Kind = CharacterCueKind.Visible, Actor = "1", Flag = true });
        GD.Print("XENO_TYPED_ACTOR_CUES_PASS runtime_bytes=", cueBytes, " repeat=1024 bound_offset=1 protected_ownership=1 native_track=1 retained_playback=1 in_place_ticks=1 value_commands=1 released_json=1");
        using (var checkpointSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"checkpoint":{"pending":true,"position":{"x":3,"y":0.5,"z":4},"layer":0,"heading":0,"camera_sector":0},"entities":{"1":{"initialized":false,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},"catalog":[{"id":"checkpoint-position","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"effects":[{"op":"copy","path":["entities","1","position"],"value_path":["checkpoint","position"]}],"commands":[{"type":"actor.position","args":{"actor":"1"},"args_from":{"position":["checkpoint","position"]}}],"end":"complete"}]}}}]}
            """))
        {
            var checkpointBindings = new XenoSceneBindings(checkpointSource.RootElement, field, _audio, static (_, _) => null);
            var checkpointProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(checkpointSource.RootElement.GetProperty("catalog")[0], checkpointBindings);
            checkpointBindings.Seal(); _events = new(world, new[] { checkpointProgram }, this, checkpointBindings.ClockObservers); checkpointBindings.Field.Events = _events; state = checkpointBindings.Field;
        }
        _events.Start(0); _events.Drain(); if (field.Actors["1"].Position != new Vector3(3, .5f, 4)) throw new Exception("A typed checkpoint did not restore the actual actor position.");
        state.Checkpoint.Position = new(7, 1, 8);
        long checkpointBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long checkpointBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 1024; repeat++) { _events.Start(0); _events.Drain(); }
            checkpointBytes = GC.GetAllocatedBytesForCurrentThread() - checkpointBefore;
        }
        if (checkpointBytes != 0 || field.Actors["1"].Position != new Vector3(7, 1, 8)) throw new Exception("Checkpoint restoration copied an independent pose or allocates: " + checkpointBytes);
        GD.Print("XENO_TYPED_CHECKPOINT_POSITION_PASS runtime_bytes=", checkpointBytes, " repeat=1024 actual_actor=1 actual_checkpoint=1 no_shadow_pose=1 released_json=1");
        var deformationScene = new FieldScene(); host.AddChild(deformationScene); deformationScene.SetPhysicsProcess(false);
        using (var modelSource = Json.ParseString("""
            {"schema":1,"models":[{"blocks":[{"groups":[{"texture":"","vertices":[[0,0,0],[1,0,0],[0,1,0]],"uv":[[0,0],[0,0],[0,0]],"colors":[[1,1,1,1],[1,1,1,1],[1,1,1,1]],"morphs":[[[1,0,0],[1,0,0],[1,0,0]]]}]}]}],"walkmeshes":[{"vertices":[[0,0,0],[10,0,0],[0,0,10]],"triangles":[{"vertices":[0,1,2],"neighbours":[-1,-1,-1],"walkable":true}]}],"objects":[{"id":0,"model":0,"position":[0,0,0]},{"id":1,"model":0,"position":[2,0,0]}]}
            """).AsGodotDictionary())
        using (var modelTextures = new Godot.Collections.Dictionary())
            if (deformationScene.LoadField(modelSource, modelTextures) != Error.Ok) throw new Exception("Native deformation geometry did not load.");
        XenoFieldState deformationState;
        using (var deformationSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":0},"entities":{}},"catalog":[{"id":"deformation","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
             {"type":"actor.deformation","args":{"actor":"0","index":0,"divisor":4096,"maximum":4095},"args_from":{"value":["unsigned_vars","1024"]}},
             {"type":"actor.deformation","args":{"actor":"1","index":0,"value":0.25}}],"end":"complete"}]}}}]}
            """))
        {
            var deformationBindings = new XenoSceneBindings(deformationSource.RootElement, deformationScene, _audio, static (_, _) => null);
            var deformationProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(deformationSource.RootElement.GetProperty("catalog")[0], deformationBindings);
            deformationBindings.Seal(); _events = new(world, new[] { deformationProgram }, this, deformationBindings.ClockObservers); deformationBindings.Field.Events = _events; state = deformationBindings.Field; deformationState = deformationBindings.Field;
        }
        deformationState.Variables.Write(1024, -1); _events.Start(0); _events.Drain();
        var modelZero = deformationScene.Actors["0"].GetChild<MeshInstance3D>(0); var modelOne = deformationScene.Actors["1"].GetChild<MeshInstance3D>(0);
        if (modelZero.Mesh != modelOne.Mesh || modelZero.GetBlendShapeValue(0) != 4095f / 4096 || modelOne.GetBlendShapeValue(0) != .25f) throw new Exception("Deformation duplicated geometry, shared actor weights or lost the unsigned source clamp.");
        deformationState.Variables.Write(1024, 2048); _events.Start(0); _events.Drain();
        if (deformationScene.SetActorDeformation("0", -1, .75f) != Error.InvalidParameter || deformationScene.SetActorDeformation("0", 0, float.NaN) != Error.InvalidParameter || modelZero.GetBlendShapeValue(0) != .5f) throw new Exception("Invalid deformation input changed an actor's actual weight.");
        if (deformationScene.SetModel("0", 0) != Error.Ok) throw new Exception("Deformation model replacement failed.");
        modelZero = deformationScene.Actors["0"].GetChild<MeshInstance3D>(0);
        if (modelZero.GetBlendShapeValue(0) != .5f || modelOne.GetBlendShapeValue(0) != .25f) throw new Exception("Model replacement lost actor-owned deformation or changed another actor.");
        long deformationBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long deformationBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 4096; repeat++) { _events.Start(0); _events.Drain(); }
            deformationBytes = GC.GetAllocatedBytesForCurrentThread() - deformationBefore;
        }
        if (deformationBytes != 0 || modelZero.GetBlendShapeValue(0) != .5f) throw new Exception("Native deformation dispatch allocates: " + deformationBytes);
        GD.Print("XENO_TYPED_DEFORMATION_PASS runtime_bytes=", deformationBytes, " repeat=4096 native_morphs=1 shared_mesh=1 independent_weights=1 retained_on_replacement=1 unsigned_source_word=1 no_scene_search=1 released_json=1");
        deformationState.Events = null;
        using (var surfaceSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"checkpoint":{"pending":false,"position":{"x":3,"y":20,"z":4},"layer":0,"heading":0,"camera_sector":0},"entities":{"1":{"initialized":false,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},"catalog":[{"id":"surface-and-facing","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"surface.sample","args":{"layer":0},"args_from":{"position":["checkpoint","position"]},"await":true}],"to":"sampled"}]},
             "sampled":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","surface-and-facing"]},"effects":[{"op":"copy","scope":"facts","path":["checkpoint","position"],"value_path":["position"]}],"commands":[{"type":"actor.face_point","args":{"actor":"1"},"args_from":{"position":["checkpoint","position"]}},{"type":"actor.facing","args":{"actor":"1"},"args_from":{"position":["checkpoint","position"]},"await":true}],"to":"facing"}]},
             "facing":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","surface-and-facing"]},"effects":[{"op":"copy","scope":"facts","path":["entities","1","enabled"],"value_path":["facing"]}],"end":"complete"}]}}}]}
            """))
        {
            var surfaceBindings = new XenoSceneBindings(surfaceSource.RootElement, deformationScene, _audio, static (_, _) => null);
            var surfaceProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(surfaceSource.RootElement.GetProperty("catalog")[0], surfaceBindings);
            surfaceBindings.Seal(); _events = new(world, new[] { surfaceProgram }, this, surfaceBindings.ClockObservers); surfaceBindings.Field.Events = _events; state = surfaceBindings.Field; deformationState = surfaceBindings.Field;
        }
        _events.Start(0); _events.Drain();
        if (_events.Status(0) != FlowStatus.Complete || deformationState.Checkpoint.Position != new System.Numerics.Vector3(3,0,4) || !deformationState.Entities[1].Enabled) throw new Exception("Typed surface and facing queries lost their actual coordinates or result ownership.");
        deformationScene.ActorHeadings["1"] += Mathf.Pi / 2;
        if (deformationScene.QueryActorAlignment("1", new(3,0,4), out var misaligned) != Error.Ok || misaligned.Facing || deformationScene.SampleSurface(new(30,0,40), 0, out _) != Error.InvalidData || deformationScene.SampleSurface(Vector3.Zero, -1, out _) != Error.InvalidData) throw new Exception("A native position query reused cached facing or accepted an invalid surface.");
        long positionQueryBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long positionQueryBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 4096; repeat++) { _events.Start(0); _events.Drain(); }
            positionQueryBytes = GC.GetAllocatedBytesForCurrentThread() - positionQueryBefore;
        }
        if (positionQueryBytes != 0 || !deformationState.Entities[1].Enabled) throw new Exception("Typed surface/facing dispatch or result delivery allocate: " + positionQueryBytes);
        GD.Print("XENO_TYPED_POSITION_QUERIES_PASS runtime_bytes=", positionQueryBytes, " repeat=4096 actual_surface=1 live_facing=1 typed_record_result=1 typed_boolean_result=1 bound_coordinates=1 released_json=1");
        deformationState.Events = null; deformationScene.Free();
        var responseScene = _field = new FieldScene(); host.AddChild(responseScene); responseScene.SetPhysicsProcess(false);
        using (var responseGeometry = Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[12,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary())
        using (var responseTextures = new Godot.Collections.Dictionary())
            if (responseScene.LoadField(responseGeometry, responseTextures) != Error.Ok) throw new Exception("Camera response geometry did not load.");
        XenoFieldState responseState;
        using (var responseSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":2},"entities":{}},"catalog":[{"id":"camera-response","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.response","args":{"target":4,"quantum":0.015625,"fraction_bits":16,"invert_y":true},"args_from":{"eye":["vars","1024"]}},
              {"type":"camera.script","args":{"enabled":true}},{"type":"camera.snap","args":{"component":"eye","destination":{"x":0,"y":0,"z":0}}},
              {"type":"camera.point","args":{"component":"eye","role":"start","position":{"x":0,"y":0,"z":0}}},
              {"type":"camera.point","args":{"component":"eye","role":"end","position":{"x":12,"y":0,"z":0}}},
              {"type":"camera.interpolate","args":{"component":"eye","ticks":4}}],"end":"complete"}]}}}]}
            """))
        {
            var responseBindings = new XenoSceneBindings(responseSource.RootElement, responseScene, _audio, static (_, _) => null);
            var responseProgram = FlowProgram<XenoWorld, XenoPresentation>.Compile(responseSource.RootElement.GetProperty("catalog")[0], responseBindings);
            responseBindings.Seal(); _events = new(world, new[] { responseProgram }, this, responseBindings.ClockObservers); responseBindings.Field.Events = _events; state = responseBindings.Field; responseState = responseBindings.Field;
        }
        responseState.Variables.Write(1024, 0); _events.Start(0); _events.Drain();
        if (responseScene.EyeResponse.Rate != 1) throw new Exception("Zero source camera rates did not use the original divisor of one.");
        responseState.Variables.Write(1024, -1); _events.Start(0); _events.Drain(); responseScene.AdvancePresentation();
        if (responseScene.EyeResponse.Rate != -1 || responseScene.CameraEye.X != -3) throw new Exception("A signed source camera rate was silently clamped or reinterpreted as unsigned.");
        responseState.Variables.Write(1024, 2); _events.Start(0); _events.Drain();
        responseScene.AdvancePresentation();
        if (responseScene.CameraEye.X != 1.5f || responseScene.EyeResponse.Rate != 2 || responseScene.TargetResponse.Rate != 4) throw new Exception("Camera rates were swapped or the script bypassed source response.");
        var beforePhysics = responseScene.CameraEye; responseScene.PlayerId = "0"; responseScene.SetControlEnabled(false);
        responseScene.FollowCamera("0");
        for (int frame = 0; frame < 120; frame++) responseScene._PhysicsProcess(1.0 / 120);
        if (responseScene.CameraEye != beforePhysics) throw new Exception("Display/physics frequency advanced source camera response.");
        var expectedFollow = beforePhysics; responseScene.EyeResponse.Advance(ref expectedFollow, responseScene.Actors["0"].Position + responseScene.CameraOffset);
        responseScene.AdvancePresentation();
        if (responseScene.CameraEye.DistanceTo(expectedFollow) > .00001f) throw new Exception("Following did not use the same actual source camera response.");
        var retainedResponse = responseScene.EyeResponse;
        if (responseScene.SetCameraResponse(0, 2, 1.0 / 64) != Error.InvalidParameter || responseScene.EyeResponse.Rate != retainedResponse.Rate) throw new Exception("Invalid source response changed its live channel.");
        long responseBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long responseBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 1024; repeat++) { _events.Start(0); _events.Drain(); for (int tick = 0; tick < 4; tick++) responseScene.AdvancePresentation(); responseScene.FollowCamera("0"); responseScene.AdvancePresentation(); }
            responseBytes = GC.GetAllocatedBytesForCurrentThread() - responseBefore;
        }
        if (responseBytes != 0) throw new Exception("Native source camera response or following allocate: " + responseBytes);
        GD.Print("XENO_TYPED_CAMERA_RESPONSE_PASS runtime_bytes=", responseBytes, " repeat=1024 scripted_goal=1 native_follow=1 separate_rates=1 source_ticks=1 physics_120hz_no_extra_steps=1 released_json=1");
        using (var orbitSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":2},"entities":{}},"catalog":[{"id":"orbit-controls","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
             {"type":"camera.orbit_control","args":{"enabled":true,"step_radians":0.7853981633974483,"ticks":8}},
             {"type":"camera.orbit_stops","args":{},"args_from":{"mask":["unsigned_vars","1024"]}}],"end":"complete"}]}}}]}
            """))
        {
            var orbitBindings = new XenoSceneBindings(orbitSource.RootElement, responseScene, _audio, static (_, _) => null);
            var orbitProgram = FlowProgram<XenoWorld,XenoPresentation>.Compile(orbitSource.RootElement.GetProperty("catalog")[0], orbitBindings);
            orbitBindings.Seal(); _events = new(world,new[] { orbitProgram },this,orbitBindings.ClockObservers); orbitBindings.Field.Events = _events; state = orbitBindings.Field; responseState.Events = null; responseState = orbitBindings.Field;
        }
        _events.Start(0); _events.Drain();
        if (!responseScene.CameraOrbitControlEnabled || responseScene.CameraOrbitStopMask != 2 || responseScene.OrbitCameraFromInput(1) != Error.Unavailable) throw new Exception("Source camera sector restrictions were ignored or reversed.");
        responseScene.SetCameraOrbitStops(128);
        if (responseScene.OrbitCameraFromInput(-1) != Error.Unavailable) throw new Exception("Negative camera wrapping ignored its blocked source sector.");
        responseScene.SetCameraOrbitStops(0);
        bool addedLeft = !InputMap.HasAction("field_camera_left"); if (addedLeft) InputMap.AddAction("field_camera_left");
        Input.ActionPress("field_camera_left");
        for (int tick=1;tick<=8;tick++)
        {
            responseScene.AdvancePresentation();
            if (!Mathf.IsEqualApprox(responseScene.OrbitHeading,-tick*Mathf.Pi/32)) throw new Exception("Manual camera orbit lost its eight original source key positions.");
            if (tick<8 && responseScene.OrbitCameraFromInput(1) != Error.Busy) throw new Exception("An active manual orbit could be restarted.");
        }
        Input.ActionRelease("field_camera_left"); if (addedLeft) InputMap.EraseAction("field_camera_left");
        responseScene.SetCameraOrbitControl(false);
        if (responseScene.OrbitCameraFromInput(1) != Error.Busy || responseScene.SetCameraOrbitControl(true,float.NaN) != Error.InvalidParameter || responseScene.CameraOrbitControlEnabled) throw new Exception("A locked or invalid camera control request mutated its policy.");
        long orbitBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long orbitBefore=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                responseScene.SetCameraOrbitStops(0); responseScene.SetCameraOrbitControl(true); responseScene.OrbitCameraFromInput(repeat%2==0?1:-1);
                for (int tick=0;tick<8;tick++) responseScene.AdvancePresentation();
            }
            orbitBytes=GC.GetAllocatedBytesForCurrentThread()-orbitBefore;
        }
        if (orbitBytes!=0) throw new Exception("Manual camera orbit allocates: "+orbitBytes);
        GD.Print("XENO_TYPED_CAMERA_CONTROLS_PASS runtime_bytes=",orbitBytes," repeat=1024 source_keys=8 held_input=1 exact_sector_mask=1 wrapped_negative_sector=1 no_restart=1 script_lock=1 released_json=1");
        responseState.Events = null; responseScene.Free(); _field = field;
        var attachmentScene = _field = new FieldScene(); host.AddChild(attachmentScene); attachmentScene.SetPhysicsProcess(false);
        using (var attachmentGeometry = Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true},{"id":1,"position":[0,0,0],"sprite":true},{"id":2,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary())
        using (var attachmentTextures = new Godot.Collections.Dictionary())
            if (attachmentScene.LoadField(attachmentGeometry, attachmentTextures) != Error.Ok) throw new Exception("Attachment geometry did not load.");
        var anchorRig = new Node3D { Name = "Gear" }; anchorRig.AddChild(new Node3D { Name = "Bone1", Position = Vector3.Up }); anchorRig.AddChild(new AnimationPlayer());
        if (attachmentScene.PrepareRigBank("0","default",anchorRig) != Error.Ok || attachmentScene.ActivateRig(attachmentScene.Rigs["0"]) != Error.Ok) throw new Exception("The actual attachment rig did not install.");
        XenoFieldState attachmentState;
        using (var attachmentSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":2},"entities":{}},"catalog":[{"id":"attachments","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.attach","args":{"actor":"1","target":"2"},"args_from":{"offset_z":["vars","1024"]}},
              {"type":"actor.attach","args":{"actor":"2","target":"0","node":"Bone1"}}],"end":"complete"}]}}},
             {"id":"attachment-snapshot","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
              {"type":"actor.attach","args":{"actor":"1","target":"0","follow":false,"position_quantum":0.015625,"position_rounding":["floor","ceil","floor"]},"args_from":{"offset_y":["vars","1024"]}}],"end":"complete"}]}}}]}
            """))
        {
            var attachmentBindings = new XenoSceneBindings(attachmentSource.RootElement, attachmentScene, _audio, static (_, _) => null);
            var attachmentPrograms = new FlowProgram<XenoWorld,XenoPresentation>[2];
            for (int slot=0;slot<2;slot++) attachmentPrograms[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(attachmentSource.RootElement.GetProperty("catalog")[slot], attachmentBindings);
            attachmentBindings.Seal(); _events = new(world, attachmentPrograms, this, attachmentBindings.ClockObservers); attachmentBindings.Field.Events = _events; state = attachmentBindings.Field; attachmentState = attachmentBindings.Field;
        }
        attachmentState.Variables.Write(1024, 2); _events.Start(0); _events.Drain();
        attachmentScene.Actors["0"].Position = new(3,4,5); attachmentScene.AdvancePresentation();
        if (attachmentScene.Actors["2"].Position != new Vector3(3,5,5) || attachmentScene.Actors["1"].Position != new Vector3(3,5,7)) throw new Exception("Attachments failed parent-first traversal after reverse-order installation.");
        if (attachmentScene.AttachActor("0", "1") != Error.CyclicLink || attachmentScene.Actors["0"].Position != new Vector3(3,4,5)) throw new Exception("Attachment cycles changed live state.");
        attachmentScene.DetachActor("2"); attachmentScene.Actors["0"].Position = new(30,40,50); attachmentScene.AdvancePresentation();
        if (attachmentScene.Actors["1"].Position != new Vector3(3,5,7)) throw new Exception("Detaching an attachment's parent moved its retained world position.");
        attachmentScene.Actors["0"].Position = new Vector3(3.5f,2.25f,4.25f)/64; _events.Start(1); _events.Drain();
        if (attachmentScene.ActorAttachments.ContainsKey("1") || attachmentScene.Actors["1"].Position != new Vector3(3f/64,3f/64+2,4f/64)) throw new Exception("One-time attachment lost source quantization or full-precision offset.");
        long attachmentBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long attachmentBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 1024; repeat++) { _events.Start(0); _events.Drain(); attachmentScene.AdvancePresentation(); attachmentScene.DetachActor("2"); attachmentScene.AdvancePresentation(); _events.Start(1); _events.Drain(); }
            attachmentBytes = GC.GetAllocatedBytesForCurrentThread() - attachmentBefore;
        }
        if (attachmentBytes != 0) throw new Exception("Attachment binding, dependency changes or ticks allocate: " + attachmentBytes);
        var firstRig=attachmentScene.Rigs["0"];
        var replacementRig=new Node3D { Name="Gear" }; replacementRig.AddChild(new Node3D { Name="Bone1",Position=Vector3.Up*3 }); replacementRig.AddChild(new AnimationPlayer());
        var missingAnchorRig=new Node3D(); missingAnchorRig.AddChild(new AnimationPlayer());
        if (attachmentScene.PrepareRigBank("0","replacement",replacementRig)!=Error.Ok || attachmentScene.PrepareRigBank("0","missing-anchor",missingAnchorRig)!=Error.Ok) throw new Exception("Additional native anchor banks did not prepare.");
        var replacement=attachmentScene.RigBanks[("0","replacement")]; var missingAnchor=attachmentScene.RigBanks[("0","missing-anchor")];
        _events.Start(0); _events.Drain();
        if (attachmentScene.ActivateRig(replacement)!=Error.Ok) throw new Exception("An attached model could not select its prepared replacement bank.");
        attachmentScene.AdvancePresentation();
        if (!attachmentScene.Actors["2"].Position.IsEqualApprox(attachmentScene.Actors["0"].Position+Vector3.Up*3) || !ReferenceEquals(attachmentScene.ActorAttachments["2"].Anchor,replacementRig.GetNode<Node3D>("Bone1"))) throw new Exception("Model-bank selection retained a bone from the outgoing model.");
        if (attachmentScene.ActivateRig(missingAnchor)!=Error.FileMissingDependencies || attachmentScene.Rigs["0"]!=replacement || !replacement.Visible) throw new Exception("A missing destination anchor changed the active model or attachment.");
        long anchorSwitchBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long beforeSwitch=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                attachmentScene.ActivateRig(firstRig); attachmentScene.AdvancePresentation();
                attachmentScene.ActivateRig(replacement); attachmentScene.AdvancePresentation();
            }
            anchorSwitchBytes=GC.GetAllocatedBytesForCurrentThread()-beforeSwitch;
        }
        if (anchorSwitchBytes!=0) throw new Exception("Model-bank attachment selection reparses paths, copies caches or allocates: "+anchorSwitchBytes);
        GD.Print("XENO_TYPED_RIG_ANCHORS_PASS runtime_bytes=",anchorSwitchBytes," switches=2048 current_bank_bone=1 parent_first=1 bound_native_anchors=1 rejected_missing_anchor=1 no_runtime_search=1");
        _events.Start(0); _events.Drain(); attachmentScene.RemoveActor("0");
        if (attachmentScene.ActorAttachments.Count != 1 || attachmentScene.ActorAttachments.ContainsKey("2")) throw new Exception("Removing an anchor retained its direct attachment.");
        attachmentScene.RemoveActor("2");
        if (attachmentScene.ActorAttachments.Count != 0) throw new Exception("Removing a parent retained an orphan attachment.");
        GD.Print("XENO_TYPED_ATTACHMENTS_PASS runtime_bytes=", attachmentBytes, " repeat=1024 parent_first=1 bound_bone=1 dynamic_offset=1 source_rounding=1 exact_detach=1 rejected_cycle=1 removed_anchors=1 no_tick_key_copies=1 released_json=1");
        attachmentState.Events = null; attachmentScene.Free(); _field = field;
        var rigScene = _field = new FieldScene(); host.AddChild(rigScene); rigScene.SetPhysicsProcess(false);
        using (var rigGeometry = Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary())
        using (var rigTextures = new Godot.Collections.Dictionary())
            if (rigScene.LoadField(rigGeometry,rigTextures) != Error.Ok) throw new Exception("Rig event geometry did not load.");
        var rigRoot = new Node3D(); var rigJoint = new Node3D { Name = "Joint" }; rigRoot.AddChild(rigJoint);
        var rigPlayer = new AnimationPlayer(); var rigLibrary = new AnimationLibrary();
        foreach (var clipName in new[] { "a","b","pose" })
        {
            var animation = new Animation { Length = clipName == "a" ? 2.0/30 : 1.0/30 };
            int track = animation.AddTrack(Animation.TrackType.Rotation3D); animation.TrackSetPath(track,"Joint");
            animation.RotationTrackInsertKey(track,0,new Quaternion(Vector3.Back,clipName == "pose" ? Mathf.Pi/2 : 0));
            animation.RotationTrackInsertKey(track,animation.Length,new Quaternion(Vector3.Back,Mathf.Pi/2)); rigLibrary.AddAnimation(clipName,animation);
        }
        rigPlayer.AddAnimationLibrary("",rigLibrary); rigRoot.AddChild(rigPlayer);
        if (rigScene.PrepareRigBank("0","default",rigRoot) != Error.Ok || rigScene.ActivateRig(rigScene.Rigs["0"]) != Error.Ok) throw new Exception("The native event rig did not bind.");
        XenoFieldState rigState;
        using (var rigSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{}},"catalog":[{"id":"rig-sequence","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.position","args":{"actor":"0","position":{"x":0,"y":0,"z":0}}},
              {"type":"rig.animation","args":{"actor":"0","clips":["a","b"],"root_motion":{"deltas":[[1,0,0],[0,0,1]],"ticks_per_sample":1}},"await":true}],"end":"complete"}]} }},
             {"id":"rig-pose","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
              {"type":"rig.animation","args":{"actor":"0","clips":["pose"],"loop":true,"pose_transition":true,"blend_ticks":4}},
              {"type":"rig.wait","args":{"actor":"0","mode":"blend"},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var rigBindings = new XenoSceneBindings(rigSource.RootElement,rigScene,_audio,static (_,_) => null);
            var rigPrograms = new FlowProgram<XenoWorld,XenoPresentation>[2];
            for (int slot=0;slot<2;slot++) rigPrograms[slot]=FlowProgram<XenoWorld,XenoPresentation>.Compile(rigSource.RootElement.GetProperty("catalog")[slot],rigBindings,waitSignal:slot,observerSlot:slot);
            rigBindings.Seal(); _events=new(world,rigPrograms,this,rigBindings.ClockObservers); rigBindings.Field.Events=_events; rigState=rigBindings.Field;
        }
        _events.Start(0); _events.Drain();
        if (rigScene.RigWaitCount!=1) throw new Exception("The animation receipt did not attach to its actual rig.");
        int sequenceTicks=0;
        while (_events.Status(0)!=FlowStatus.Complete && sequenceTicks<8) { rigScene.AdvancePresentation(); _events.AdvanceTick(); sequenceTicks++; }
        if (sequenceTicks!=3 || rigScene.RigWaitCount!=0 || rigScene.Actors["0"].Position!=new Vector3(1,0,1)) throw new Exception("The native clip sequence lost its source keys, root deltas or exact completion: "+sequenceTicks);
        _events.Start(1); _events.Drain(); var poseStart=rigJoint.Quaternion;
        for (int tick=1;tick<=4;tick++)
        {
            rigScene.AdvancePresentation(); _events.AdvanceTick();
            if ((_events.Status(1)==FlowStatus.Complete)!=(tick==4)) throw new Exception("Rig blend completion did not follow its actual source clock.");
        }
        rigScene.CpuTimings=new();
        long rigBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long rigBefore=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                _events.Start(0); _events.Drain(); for (int tick=0;tick<3;tick++) { rigScene.AdvancePresentation(); _events.AdvanceTick(); }
                _events.Start(1); _events.Drain(); for (int tick=0;tick<4;tick++) { rigScene.AdvancePresentation(); _events.AdvanceTick(); }
            }
            rigBytes=GC.GetAllocatedBytesForCurrentThread()-rigBefore;
        }
        if (rigBytes!=0 || rigScene.CpuTimings.AllocatedBytes!=0 || rigScene.CpuTimings.Ticks!=14336 || rigScene.RigWaitCount!=0 || _events.Status(0)!=FlowStatus.Complete || _events.Status(1)!=FlowStatus.Complete) throw new Exception("Native rig dispatch, clip sequencing, pose blending or completion allocate: "+rigBytes);
        using (var ribbonSource = JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{}},"catalog":[{"id":"rig-ribbon","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[
              {"type":"rig.ribbon","args":{"actor":"0","slot":0,"enabled":true,"anchor":"Joint","start":[0,0,0],"end":[0,1,0],"initial_color":[1,0,0],"end_color":[0,0,0],"interval":1,"lifetime":8,"period":1,"fade_period":2,"color_fraction_bits":6}},
              {"type":"wait","args":{"ticks":4},"await":true}],"to":"stop"}]},
             "stop":{"transitions":[{"automatic":true,"commands":[{"type":"rig.ribbon","args":{"actor":"0","slot":0,"enabled":false}}],"end":"complete"}]}}}]}
            """))
        {
            var ribbonBindings = new XenoSceneBindings(ribbonSource.RootElement,rigScene,_audio,static (_,_)=>null);
            var ribbonProgram = FlowProgram<XenoWorld,XenoPresentation>.Compile(ribbonSource.RootElement.GetProperty("catalog")[0],ribbonBindings);
            ribbonBindings.Seal(); _events = new(world,new[] { ribbonProgram },this,ribbonBindings.ClockObservers); ribbonBindings.Field.Events=_events; rigState=ribbonBindings.Field;
        }
        if (rigScene.PrepareRigRibbon("0",0,9,out var boundRibbon)!=Error.Ok || boundRibbon==null) throw new Exception("The installed ribbon command lost its prepared owner.");
        long boundRibbonBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long beforeRibbon=GC.GetAllocatedBytesForCurrentThread();
            for(int repeat=0;repeat<128;repeat++)
            {
                _events.Start(0); _events.Drain();
                for(int tick=0;tick<4;tick++) { rigScene.AdvancePresentation(); _events.AdvanceTick(); }
                if(_events.Status(0)!=FlowStatus.Complete || boundRibbon.Emitting || boundRibbon.LiveSegments==0) throw new Exception("The typed ribbon stop cancelled its surviving strips or retained emission.");
                for(int tick=0;tick<18;tick++) { rigScene.AdvancePresentation(); _events.AdvanceTick(); }
                if(boundRibbon.LiveSegments!=0) throw new Exception("The typed ribbon did not finish its source-clock fade.");
            }
            boundRibbonBytes=GC.GetAllocatedBytesForCurrentThread()-beforeRibbon;
        }
        if(boundRibbonBytes!=0)throw new Exception("Typed ribbon start/stop allocated: "+boundRibbonBytes);
        GD.Print("XENO_TYPED_RIG_RIBBON_PASS runtime_bytes="+boundRibbonBytes+" repeat=128 released_json=1 bound_anchor=1 surviving_strips=1");
        {
            // Gear timed record type 3 (retail 800a0368 samples RTPS screen points; 800a2fd8 draws them unchanged):
            // a screen-space strip keeps each sample's screen position after the camera moves.
            if(rigScene.BindAttachmentAnchor("0","Joint",out var joint)!=Error.Ok || joint==null || boundRibbon.GetViewport().GetCamera3D() is not { } screenCamera) throw new Exception("The screen ribbon fixture has no anchor or camera.");
            boundRibbon.Clear();var saved=screenCamera.GlobalTransform;
            if(boundRibbon.Start(joint,Vector3.Zero,Vector3.Up,Colors.Red,Colors.Black,1,8,1,-1,0,true)!=Error.Ok || !boundRibbon.ScreenSpace) throw new Exception("The screen ribbon did not start.");
            boundRibbon.Advance(0);joint.GlobalPosition+=new Vector3(.5f,0,0);boundRibbon.Advance(1);
            Vector2 sampled=screenCamera.UnprojectPosition(joint.ToGlobal(Vector3.Up));
            MeshInstance3D? drawn=null;foreach(var child in boundRibbon.GetChildren())if(child is MeshInstance3D { Visible:true } mesh)drawn=mesh;
            if(drawn==null) throw new Exception("The screen ribbon drew no segment.");
            var corners=(Vector3[])drawn.Mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex];
            boundRibbon.Stop();screenCamera.GlobalTransform=saved.Translated(new Vector3(2,1,-1)).RotatedLocal(Vector3.Up,.3f);boundRibbon.Advance(2);
            Vector2 later=screenCamera.UnprojectPosition(boundRibbon.GlobalTransform*corners[3]);
            screenCamera.GlobalTransform=saved;
            if(boundRibbon.Start(joint,Vector3.Zero,Vector3.Up,Colors.Red,Colors.Black,1,8,1)!=Error.Busy) throw new Exception("A fading screen strip accepted a world-space restart.");
            boundRibbon.Clear();boundRibbon.Advance(3);
            if(sampled.DistanceTo(later)>.01f) throw new Exception($"The screen ribbon moved on screen with the camera: {sampled} -> {later}.");
            GD.Print($"XENO_TYPED_SCREEN_RIBBON_PASS sampled={sampled} after_camera_move={later} mode_switch_guard=1");
        }
        var interruptionClip=new RigAnimation { Clips=["a"],BlendTicks=4 }; var stopClip=new RigAnimation { Stop=true };
        if (rigScene.PrepareRigAnimation("0",interruptionClip)!=Error.Ok) throw new Exception("The retained interruption clip did not bind.");
        var rigResults=new System.Collections.Generic.List<(long Sequence,RigAnimationEnd End)>(8);
        RigCompletion captureRig=(in PresentationReceipt receipt,RigAnimationEnd end) => rigResults.Add((receipt.Sequence,end));
        rigScene.PlayRigAnimation("0",interruptionClip);
        rigScene.WaitForRig("0",RigWaitMode.Blend,new(3000,0,1),captureRig); rigScene.WaitForRig("0",RigWaitMode.Clip,new(3000,0,2),captureRig);
        rigScene.WaitForRig("0",RigWaitMode.Clip,new(3000,0,3),captureRig); rigScene.WaitForRig("0",RigWaitMode.Blend,new(3000,0,4),captureRig);
        if (!rigScene.CancelRigWait(new(3000,0,2)) || rigScene.CancelRigWait(new(3000,0,2))) throw new Exception("Rig cancellation lost its exact receipt.");
        rigScene.PlayRigAnimation("0",stopClip);
        if (rigResults.Count!=3 || rigResults[0]!=(1,RigAnimationEnd.Interrupted) || rigResults[1]!=(3,RigAnimationEnd.Interrupted) || rigResults[2]!=(4,RigAnimationEnd.Interrupted) || rigScene.RigWaitCount!=0) throw new Exception("Rig interruption reordered subscribers or completed a cancelled receipt.");
        rigScene.PlayRigAnimation("0",interruptionClip,new(3000,0,5),captureRig); rigScene.WaitForRig("0",RigWaitMode.Blend,new(3000,0,6),captureRig); rigScene.RemoveActor("0");
        if (rigResults.Count!=5 || rigResults[3]!=(5,RigAnimationEnd.Removed) || rigResults[4]!=(6,RigAnimationEnd.Removed) || rigScene.RigWaitCount!=0) throw new Exception("Rig removal kept subscriptions or lost their original order.");
        GD.Print("XENO_TYPED_RIG_EVENTS_PASS runtime_bytes=",rigBytes," repeat=1024 source_ticks=7168 clip_keys=3 blend_ticks=4 prepared_pose_buffers=1 bound_clip_resources=1 exact_cancel=1 ordered_interruptions=1 removed_owner=1 no_result_bags=1 no_pending_scans=1 no_root_key_copies=1 released_json=1");
        rigState.Events=null; rigScene.Free(); _field=field;
        var distortionScene=_field=new FieldScene(); host.AddChild(distortionScene); distortionScene.SetPhysicsProcess(false);
        using (var distortionGeometry=Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[],"walkmeshes":[]}""").AsGodotDictionary())
        using (var distortionTextures=new Godot.Collections.Dictionary())
            if (distortionScene.LoadField(distortionGeometry,distortionTextures)!=Error.Ok) throw new Exception("Distortion geometry did not load.");
        XenoFieldState distortionState;
        using (var distortionSource=JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":2},"entities":{}},"catalog":[{"id":"distortion","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"screen.distortion","args":{"amplitude":[0.1,0.2],"frequency":[1,2],"speed":[0.25,0.5],"grid":[2,2]},"args_from":{"ticks":["vars","1024"]}},
              {"type":"wait","args":{"ticks":2},"await":true}],"to":"fade"}]},
             "fade":{"transitions":[{"automatic":true,"commands":[{"type":"screen.distortion_stop","args":{"ticks":2}},
              {"type":"screen.distortion_wait","args":{},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var distortionBindings=new XenoSceneBindings(distortionSource.RootElement,distortionScene,_audio,static (_,_)=>null);
            var distortionProgram=FlowProgram<XenoWorld,XenoPresentation>.Compile(distortionSource.RootElement.GetProperty("catalog")[0],distortionBindings);
            distortionBindings.Seal(); _events=new(world,new[] { distortionProgram },this,distortionBindings.ClockObservers); distortionBindings.Field.Events=_events; distortionState=distortionBindings.Field;
        }
        distortionState.Variables.Write(1024,2); _events.Start(0); _events.Drain(); var distortionMesh=distortionScene.ScreenWarp.Mesh;
        if (!distortionScene.ScreenWarp.Visible || distortionMesh==null || distortionMesh.GetSurfaceCount()!=1) throw new Exception("The prepared distortion mesh did not activate.");
        if (distortionScene.SetScreenDistortion(new(3,3),Vector2.One,Vector2.One,Vector2.One,2)!=Error.Unconfigured || distortionScene.SetScreenDistortion(new(2,2),new(float.NaN,0),Vector2.One,Vector2.One,2)!=Error.InvalidParameter || distortionScene.StopScreenDistortion(-1)!=Error.InvalidParameter || distortionScene.ScreenWarp.Mesh!=distortionMesh) throw new Exception("Invalid distortion input changed its live owner.");
        for (int tick=1;tick<=5;tick++)
        {
            distortionScene.AdvancePresentation(); _events.AdvanceTick();
            if ((_events.Status(0)==FlowStatus.Complete)!=(tick==5) || distortionScene.ScreenWarp.Visible!=(tick<5)) throw new Exception("Distortion fade lost its original final settling tick: "+tick);
        }
        long distortionBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long distortionBefore=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++) { _events.Start(0); _events.Drain(); for (int tick=0;tick<5;tick++) { distortionScene.AdvancePresentation(); _events.AdvanceTick(); } }
            distortionBytes=GC.GetAllocatedBytesForCurrentThread()-distortionBefore;
        }
        if (distortionBytes!=0 || distortionScene.ScreenDistortionWaitCount!=0 || distortionScene.ScreenWarp.Mesh!=distortionMesh) throw new Exception("Distortion dispatch, mesh selection, shader updates or completion allocate: "+distortionBytes);
        distortionScene.SetScreenDistortion(new(2,2),Vector2.One,Vector2.One,Vector2.One,2); int distortionCompletions=0;
        ScreenDistortionCompletion distortionCompleted=(in PresentationReceipt _) => distortionCompletions++;
        distortionScene.WaitForScreenDistortion(new(4000,0,1),distortionCompleted); distortionScene.WaitForScreenDistortion(new(4000,0,2),distortionCompleted);
        if (!distortionScene.CancelScreenDistortionWait(new(4000,0,1)) || distortionScene.CancelScreenDistortionWait(new(4000,0,1))) throw new Exception("Distortion cancellation lost its exact owner.");
        distortionScene.StopScreenDistortion(release:true);
        if (distortionCompletions!=1 || distortionScene.ScreenWarp.Mesh!=null || distortionScene.ScreenDistortionWaitCount!=0) throw new Exception("Released distortion kept a receipt or completed a cancelled owner.");
        distortionScene.SetScreenDistortion(new(2,2),Vector2.One,Vector2.One,Vector2.One,2);
        if (distortionScene.ScreenWarp.Mesh!=distortionMesh) throw new Exception("Distortion reactivation rebuilt its immutable field resource.");
        GD.Print("XENO_TYPED_DISTORTION_PASS runtime_bytes=",distortionBytes," repeat=1024 source_ticks=5120 fade_settling_tick=1 prepared_mesh=1 retained_shader=1 exact_cancel=1 released_view=1 bounded_resource_reuse=1 no_result_bags=1 no_pending_scans=1 released_json=1");
        distortionState.Events=null; distortionScene.Free(); _field=field;
        field.ShadowTexture=drawingTexture; field.ShadowSize=new(.75f,.75f);
        using (var spriteSource=JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":1},"checkpoint":{"pending":false,"position":{"x":2,"y":0,"z":0},"layer":0,"heading":0,"camera_sector":0},"entities":{"1":{"initialized":true,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},"catalog":[{"id":"sprite-style","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
             {"type":"sprite.style","args":{"actor":"1","blend":"add","color":[0.2,0.3,0.4,0.5],"color_delta":[0.1,-0.1,0.25],"color_bounds":[0,1],"angle":0},
              "args_from":{"scale":["checkpoint","position","x"],"angle_delta":["vars","1024"],"transform_mirror":["entities","1","enabled"]}},
             {"type":"actor.sprite_scale","args":{"actor":"1","value":3}},
             {"type":"actor.shadow","args":{"actor":"1"},"args_from":{"visible":["entities","1","enabled"]}}],"end":"complete"}]}}}]}
            """))
        {
            var spriteBindings=new XenoSceneBindings(spriteSource.RootElement,field,_audio,static (_,_)=>null);
            var spriteProgram=FlowProgram<XenoWorld,XenoPresentation>.Compile(spriteSource.RootElement.GetProperty("catalog")[0],spriteBindings);
            spriteBindings.Seal(); _events=new(world,new[] { spriteProgram },this,spriteBindings.ClockObservers); spriteBindings.Field.Events=_events; state=spriteBindings.Field;
        }
        state.Variables.Write(1024,1); _events.Start(0); _events.Drain(); var styledSprite=field.Actors["1"].GetNode<AnimatedSprite3D>("Sprite"); var spriteTint=field.SpriteTints["1"];
        if (!spriteTint.Value.Drawing.IsEqualApprox(new(.3f,.2f,.65f,.5f)) || styledSprite.Scale!=Vector3.One*3 || field.SpriteStates["1"].TransformMirror!=true || field.SpriteStates["1"].Angle!=1) throw new Exception("Compiled sprite styling lost native tint precision, scale or bound mirror/angle operands.");
        if (!field.Actors["1"].GetNode<MeshInstance3D>("Shadow").Visible || field.SetSpriteVisualScale("1",float.NaN)!=Error.InvalidParameter || styledSprite.Scale!=Vector3.One*3) throw new Exception("Prepared shadow visibility or rejected visual scale changed native geometry.");
        if (field.ApplySpriteStyle("1",new() { Green=0,Opacity=double.NaN })!=Error.InvalidData || !spriteTint.Value.Drawing.IsEqualApprox(new(.3f,.2f,.65f,.5f))) throw new Exception("Invalid native style values changed the actual retained tint.");
        long spriteStyleBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long styleBefore=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<4096;repeat++) { _events.Start(0); _events.Drain(); }
            spriteStyleBytes=GC.GetAllocatedBytesForCurrentThread()-styleBefore;
        }
        if (spriteStyleBytes!=0 || !ReferenceEquals(spriteTint,field.SpriteTints["1"])) throw new Exception("Sprite style dispatch allocates, copies tint state or reparses parameters: "+spriteStyleBytes);
        GD.Print("XENO_TYPED_SPRITE_STYLE_PASS runtime_bytes=",spriteStyleBytes," repeat=4096 bound_numeric=1 bound_boolean=1 prepared_materials=1 prepared_shadow=1 visual_scale=1 retained_tint=1 preserved_channels=1 rejected_nan=1 no_style_reparsing=1 released_json=1");

        field.ParticleShapes["test"]=new(drawingTexture,Vector2.One,Vector2.Zero,false);
        using (var particleSource=JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":0},"entities":{"1":{"initialized":true,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},"catalog":[{"id":"particles","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["presentation","particle_values","start_x"],"value":2}],"commands":[
             {"type":"particles.reset","args":{"actor":"1","attachment":"1"}},
             {"type":"particles.bank","args":{"actor":"1","bank":0,"count":4,"values":[0,2]}},
             {"type":"particles.parameters","args":{"actor":"1","shape":"test","end_delay":4,"width":1,"start_x":0,"end_x":2},"args_from":{"start_x":["presentation","particle_values","start_x"]}},
             {"type":"particles.bank","args":{"actor":"1","bank":1,"count":1,"values":[0,2]}},
             {"type":"particles.parameters","args":{"actor":"1","shape":"test","end_delay":6,"start_x":2}},
             {"type":"particles.start","args":{"actor":"1"}}],"end":"complete"}]}}}]}
            """))
        {
            var particleBindings=new XenoSceneBindings(particleSource.RootElement,field,_audio,static (_,_)=>null);
            var particleProgram=FlowProgram<XenoWorld,XenoPresentation>.Compile(particleSource.RootElement.GetProperty("catalog")[0],particleBindings);
            particleBindings.Seal(); _events=new(world,new[] { particleProgram },this,particleBindings.ClockObservers); particleBindings.Field.Events=_events; state=particleBindings.Field;
        }
        int preparedParticles=field.PreparedParticleCount,preparedChildren=field.GetChildCount();
        _events.Start(0); _events.Drain(); field.AdvancePresentation();
        if (field.ActiveParticleGroups!=1 || field.ActiveParticleBanks!=2 || field.CurrentParticleBank.Start.X!=2 || preparedParticles!=320) throw new Exception("Compiled particles lost their bound source operands or bounded prepared capacity.");
        int firstParticleFrame=0,secondParticleFrame=0;
        foreach (var node in field.FindChildren("*","Sprite3D",true,false)) if (((Sprite3D)node).IsVisibleInTree()) firstParticleFrame++;
        field.AdvancePresentation();
        foreach (var node in field.FindChildren("*","Sprite3D",true,false)) if (((Sprite3D)node).IsVisibleInTree()) secondParticleFrame++;
        if (firstParticleFrame!=0 || secondParticleFrame!=2) throw new Exception("Particle births lost the original first-frame delay or per-bank stagger.");
        // Running effects own their parameters: authoring the next effect cannot retime one already playing.
        field.CurrentParticleBank.EndDelay=1000; field.CurrentParticleBank.Count=0;
        for (int tick=0;tick<12;tick++) field.AdvancePresentation();
        if (field.ActiveParticleGroups!=0) throw new Exception("Particle template mutation changed a running effect's captured lifetime.");
        long particleBytes=0; ulong particleUsec=0;
        for (int stage=0;stage<2;stage++)
        {
            ulong particleStarted=Time.GetTicksUsec(); long beforeParticles=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                _events.Start(0); _events.Drain();
                for (int tick=0;tick<12;tick++) field.AdvancePresentation();
                if (field.ActiveParticleGroups!=0) throw new Exception("A prepared effect did not drain its particles.");
            }
            particleBytes=GC.GetAllocatedBytesForCurrentThread()-beforeParticles; particleUsec=Time.GetTicksUsec()-particleStarted;
        }
        if (particleBytes!=0 || field.PreparedParticleCount!=preparedParticles || field.GetChildCount()!=preparedChildren) throw new Exception("Particle execution allocates or replaces native pool resources: "+particleBytes);
        field.CurrentParticleBank.EmissionTicks=32767;
        for (int group=0;group<64;group++) if (field.StartParticles("1")!=Error.Ok) throw new Exception("Original simultaneous particle capacity was lost.");
        if (field.StartParticles("1")!=Error.OutOfMemory || field.ActiveParticleGroups!=64) throw new Exception("Particle capacity overflow mutated the bounded pool.");
        field.StopParticles("1");
        for (int tick=0;tick<12;tick++) field.AdvancePresentation();
        if (field.ActiveParticleGroups!=0 || field.StartParticles("1")!=Error.Ok) throw new Exception("Overlapping effects failed to drain or release their exact group.");
        field.StopParticles("1",true);
        if (field.ActiveParticleGroups!=0 || field.ActiveParticleBanks!=0) throw new Exception("Immediate particle cancellation retained live groups.");
        // A cancelled large bank must not reveal its old particles when the same native
        // resources are reused by a smaller effect.
        field.ResetParticles("1"); field.SelectParticleBank(0,4,0,32767); field.CurrentParticleBank.Shape="test";
        field.StartParticles("1"); field.AdvancePresentation(); field.AdvancePresentation(); field.StopParticles("1",true);
        field.SelectParticleBank(0,1,0,32767); field.CurrentParticleBank.Shape="test";
        field.StartParticles("1"); field.AdvancePresentation(); field.AdvancePresentation(); int visibleParticles=0;
        foreach (var node in field.FindChildren("*","Sprite3D",true,false)) if (((Sprite3D)node).IsVisibleInTree()) visibleParticles++;
        if (visibleParticles!=1) throw new Exception("Reusing a smaller particle bank revealed cancelled particles: "+visibleParticles);
        field.StopParticles("1",true);
        field.CurrentParticleBank.Gravity=new(.1f,.2f,.3f); field.CurrentParticleBank.Color=new(.2f,.4f,.6f); field.CurrentParticleBank.SpeedScale=7; field.CurrentParticleBank.Angle=2;
        if (field.SelectParticleBank(0,1,2,3)!=Error.Ok || field.CurrentParticleBank.Gravity!=new Vector3(.1f,.2f,.3f) || field.CurrentParticleBank.Color!=new Vector3(.2f,.4f,.6f) || field.CurrentParticleBank.Shape!="test" || field.CurrentParticleBank.SpeedScale!=1 || field.CurrentParticleBank.Angle!=0) throw new Exception("Particle bank selection discarded source parameters or failed to reset its emission controls.");
        field.CurrentParticleBank.Speed=float.NaN;
        if (field.StartParticles("1")!=Error.InvalidData || field.ActiveParticleGroups!=0) throw new Exception("Invalid particle input changed the active pool.");
        GD.Print("XENO_TYPED_PARTICLES_PASS runtime_bytes=",particleBytes," repeat=1024 source_ticks=12288 usec_per_source_tick=",particleUsec/12288d," prepared_sprites=",preparedParticles," capacity_groups=64 overlapping_effects=1 captured_parameters=1 independent_bank_lifetimes=1 preserved_bank_setup=1 source_birth_wait=1 bound_operands=1 natural_drain=1 immediate_stop=1 shrinking_bank_reuse=1 bounded_reuse=1 invalid_before_mutation=1 no_material_keys=1 no_runtime_creation=1 released_json=1");

        var handoffFollower=new Node3D(); field.AddChild(handoffFollower); field.Actors.Add("2",handoffFollower);
        field.PrepareActorTravel("1"); field.PrepareActorTravel("2"); field.PrepareActorMovement("2");
        ActorTravelCompletion handoff=(in PresentationReceipt _,ActorTravelEnd end)=>
        {
            if (end!=ActorTravelEnd.Arrived || field.FollowActor("2","1",ticks:2)!=Error.Ok) throw new Exception("A completed move failed to start its next actor on this thread.");
        };
        long handoffBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long beforeHandoff=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                field.Actors["1"].Position=new(5,0,0); handoffFollower.Position=Vector3.Zero;
                if (field.TravelActor("1",new(new(6,0,0),Ticks:1),new PresentationReceipt(6000,0,repeat+1),handoff)!=Error.Ok) throw new Exception("A prepared chained move failed.");
                field.AdvancePresentation();
                if (handoffFollower.Position!=Vector3.Zero) throw new Exception("A callback-created movement advanced twice on its birth tick.");
                field.AdvancePresentation();
                if (handoffFollower.Position.X<=0) throw new Exception("A chained follower did not begin on the next source tick.");
                field.AdvancePresentation();
            }
            handoffBytes=GC.GetAllocatedBytesForCurrentThread()-beforeHandoff;
        }
        if (handoffBytes!=0 || field.ActorJobs.Count!=0) throw new Exception("Chained movement copies active IDs, allocates or leaves stale jobs: "+handoffBytes);
        field.PrepareDialogueWaits("1",32); field.PrepareDialogueWaits("2",2);
        var timedHandoffMessage=new DialogueMessage("A",autoCloseTicks:1);
        DialogueCompletion nextDialogue=(in PresentationReceipt _,in DialogueAnswer __)=>
        {
            if (field.OpenDialogue("2",open,DialogueStyle.Default)!=Error.Ok) throw new Exception("A dialogue completion could not open its next actor's message.");
        };
        long dialogueHandoffBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long beforeDialogueHandoff=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                field.OpenDialogue("1",open,DialogueStyle.Default); field.WaitForDialogue("1",new PresentationReceipt(7000,0,repeat+1),nextDialogue);
                field.AdvanceDialogue(); field.AdvanceDialogue();
                if (field.Dialogues.Count!=1 || !field.Dialogues.TryGetValue("2",out var next) || next.Label.VisibleCharacters!=0) throw new Exception("One confirm press consumed a callback-created dialogue or mutated an active iterator.");
                field.CloseDialogue("2");
                field.OpenDialogue("1",timedHandoffMessage,DialogueStyle.Default); field.WaitForDialogue("1",new PresentationReceipt(7001,0,repeat+1),nextDialogue);
                field.AdvanceDialogue(); field.AdvancePresentation();
                if (field.Dialogues.Count!=1 || !field.Dialogues.TryGetValue("2",out next) || next.Label.VisibleCharacters!=0) throw new Exception("A timed dialogue completion advanced its next message on the same source tick.");
                field.CloseDialogue("2");
            }
            dialogueHandoffBytes=GC.GetAllocatedBytesForCurrentThread()-beforeDialogueHandoff;
        }
        if (dialogueHandoffBytes!=0) throw new Exception("Dialogue handoffs copy IDs or allocate at dispatch: "+dialogueHandoffBytes);
        GD.Print("XENO_TYPED_DIALOGUE_HANDOFF_PASS runtime_bytes=",dialogueHandoffBytes," repeat=1024 confirm_once=1 source_tick_once=1 callbacks_after_update=1 no_key_copies=1");
        field.RemoveActor("2");
        GD.Print("XENO_TYPED_SOURCE_JOB_OWNERS_PASS runtime_bytes=",handoffBytes," repeat=1024 callback_handoff=1 next_source_tick=1 retained_actor_index=1 no_job_key_copies=1 no_dialogue_key_copies=1");
        var controlScene=_field=new FieldScene(); host.AddChild(controlScene); controlScene.SetPhysicsProcess(false);
        using (var geometry=Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true},{"id":1,"position":[10,0,0],"sprite":true}],"walkmeshes":[{"vertices":[[-100,0,-100],[100,0,-100],[100,0,100],[-100,0,100]],"triangles":[{"vertices":[0,2,1]},{"vertices":[0,3,2]}]}]}""").AsGodotDictionary())
        using (var images=new Godot.Collections.Dictionary()) if (controlScene.LoadField(geometry,images)!=Error.Ok) throw new Exception("Source-control geometry did not load.");
        XenoFieldState controlState;
        using (var controls=JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{
             "0":{"initialized":true,"enabled":true,"update_tick":0,"flags0":16384,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}},
             "1":{"initialized":true,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},
             "catalog":[{"id":"source-player","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.update","args":{"actor":"0","continuous":true}}],"end":"complete"}]}}},
              {"id":"source-follower","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.update","args":{"actor":"1","continuous":false}}],"end":"complete"}]}}}]}
            """))
        {
            var bindings=new XenoSceneBindings(controls.RootElement,controlScene,_audio,static (_,_)=>null);
            bindings.InputButtons(world,0x2080); bindings.InputButtons(world,0x2000);
            if (bindings.Field.Input.Buttons!=0x2000 || bindings.Field.Input.Pressed!=0x2080 || bindings.Field.Input.Accumulated!=0x2080 || bindings.Field.Input.Serial!=2) throw new Exception("A press/release between source ticks lost its edge or held state.");
            bindings.ClearInputEdges(world); bindings.InputButtons(world,0x2000);
            if (bindings.Field.Input.Pressed!=0 || bindings.Field.Input.Accumulated!=0x2080 || bindings.Field.Input.Serial!=2) throw new Exception("A held source button repeated its edge or clearing edges erased accumulated input.");
            bindings.InputButtons(world,0); bindings.ClearInputEdges(world);

            var compiled=new FlowProgram<XenoWorld,XenoPresentation>[2];
            for (int slot=0;slot<2;slot++) compiled[slot]=FlowProgram<XenoWorld,XenoPresentation>.Compile(controls.RootElement.GetProperty("catalog")[slot],bindings);
            bindings.Seal(); _events=new(world,compiled,this,bindings.ClockObservers); controlState=bindings.Field; controlState.Events=_events;
        }
        if (controlScene.AttachPlayer("0",controlScene.WalkmeshLayers[0],0)!=Error.Ok) throw new Exception("The source controller could not attach its native body.");
        controlScene.ControlEnabled=true; controlScene.CameraScriptMode=true; controlScene.Camera.GlobalTransform=Transform3D.Identity;
        controlScene.SetActorFacing("0",.75f);
        if (controlScene.SetActorFacingLock("0",true)!=Error.Ok || controlState.Entities[0].FixedFacing!=.75f || (controlState.Entities[0].Flags0&0x8000)==0) throw new Exception("The native facing lock did not capture the source body's heading.");
        controlScene.SetActorFacing("0",1.5f);
        if (controlState.Entities[0].FixedFacing!=.75f || controlScene.ActorHeadings["0"]!=1.5f) throw new Exception("Facing lock overwrote movement heading or changed its captured display heading.");
        if (controlScene.SetActorFacingLock("0",false)!=Error.Ok || controlState.Entities[0].FixedFacing!=null || (controlState.Entities[0].Flags0&0x8000)!=0) throw new Exception("Facing unlock retained a parallel source flag.");

        controlState.Entities[0].Jump.Origin=7; controlScene.PlayerJump.Elapsed=2; controlState.Entities[0].Jump.Active=true;
        if (controlScene.PlayerJump.Origin!=7 || controlState.Entities[0].Jump.Elapsed!=2 || (controlState.Entities[0].Flags0&0x800)==0) throw new Exception("The source jump flag and integrator do not share their actual body.");
        controlScene.PlayerJump=default;
        _events.Start(1); _events.Drain();
        if ((controlState.Entities[1].Flags0&0x01000000)==0) throw new Exception("The original NPC update did not enable party-follow eligibility.");
        foreach (int refresh in new[] { 30,60,120,240 })
        {
            controlScene.SetActorPosition("0",Vector3.Zero); controlScene.PlayerTriangle=0;
            for (int tick=0;tick<30;tick++)
            {
                controlState.Input.SetButtons(0x2000); _events.Start(0); _events.Drain(); _events.Start(0); _events.Drain();
                var beforeControlPhysics=controlScene.Actors["0"].Position;
                for (int frame=0;frame<refresh/30;frame++) controlScene._PhysicsProcess(1d/refresh);
                if (controlScene.Actors["0"].Position!=beforeControlPhysics) throw new Exception("Display physics advanced a source-owned player: "+refresh);
                controlScene.AdvancePresentation(); controlState.Input.Pressed=0;
            }
            if (!controlScene.Actors["0"].Position.IsEqualApprox(new(controlScene.MovementSpeed,0,0))) throw new Exception("Player movement depends on display rate or repeated source commands: "+refresh+" "+controlScene.Actors["0"].Position);
        }
        var beforeIdle=controlScene.Actors["0"].Position; controlScene.AdvancePresentation();
        if (controlScene.Actors["0"].Position!=beforeIdle) throw new Exception("An expired source control request moved the player again.");
        controlState.MenuOpen=true; _events.Start(0); _events.Drain(); controlScene.AdvancePresentation();
        if (controlScene.Actors["0"].Position!=beforeIdle) throw new Exception("A source menu failed to hold player control.");
        controlState.MenuOpen=false; long controlBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long beforeControl=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<4096;repeat++)
            {
                controlState.Input.SetButtons(repeat%2==0?0x2000:0x8000); _events.Start(0); _events.Drain(); controlScene.AdvancePresentation(); controlState.Input.Pressed=0;
            }
            controlBytes=GC.GetAllocatedBytesForCurrentThread()-beforeControl;
        }
        if (controlBytes!=0) throw new Exception("Native source control allocates, copies state or rebuilds movement commands: "+controlBytes);
        GD.Print("XENO_TYPED_SOURCE_CONTROL_PASS runtime_bytes=",controlBytes," updates=4096 refresh_rates=4 source_hz=30 duplicate_command_one_step=1 no_physics_double_step=1 canonical_jump_body=1 npc_follow_flag=1 menu_gate=1 expired_request_idle=1 released_json=1");
        controlState.Events=null;
        XenoFieldState exitState;
        using (var exits=JsonDocument.Parse("""
            {"source":{"field":1,"variable_signed":{"1024":true}},"world":{"vars":{"1024":0},"entities":{
             "0":{"initialized":true,"enabled":true,"update_tick":0,"flags0":16384,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}},
             "1":{"initialized":true,"enabled":true,"update_tick":0,"flags0":0,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},
             "catalog":[{"id":"direct-field","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"field.change","args":{"field":14,"entry":3,"mode":2,"ticks":12},"await":true}],"end":"complete"}]}}},
              {"id":"walk-field","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"field.exit","args":{"actor":"1","field":13,"entry":2},"await":true}],"end":"complete"}]}}},
              {"id":"world-map","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"worldmap.enter","args":{"return_field":1024,"position":1,"yaw":65535,"mode":1},"await":true}],"end":"complete"}]}}},
              {"id":"world-map-yaw","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"worldmap.enter","args":{"return_field":1024,"position":1,"mode":1},"args_from":{"yaw":["vars","1024"]},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var bindings=new XenoSceneBindings(exits.RootElement,controlScene,_audio,static (_,_)=>null);
            var compiled=new FlowProgram<XenoWorld,XenoPresentation>[4];
            for (int slot=0;slot<4;slot++) compiled[slot]=FlowProgram<XenoWorld,XenoPresentation>.Compile(exits.RootElement.GetProperty("catalog")[slot],bindings);
            bindings.Seal(); _events=new(world,compiled,this,bindings.ClockObservers); exitState=bindings.Field; exitState.Events=_events; _transition=exitState.Transition;
        }
        controlScene.SetActorFacing("0",0); controlScene.CameraEye=new(0,10,14); controlScene.CameraTarget=Vector3.Zero;
        world.Variables.Write(0x12,0); _events.Start(0); _events.Drain();
        if (_transition.Phase!=FieldTransitionPhase.Ready || _transition.Destination!=new FieldDestination(14,3,2,12) ||
            world.Variables.Read(2,false)!=3 || world.Variables.Read(4,false)!=1 || world.Variables.Read(6,false)!=0 ||
            world.Variables.Read(8,false)!=4 || world.Variables.Read(0x12,false)!=1 || _events.Status(0)==FlowStatus.Complete)
            throw new Exception("The terminal handoff lost source directions, transition styling, entry state, or its awaited owner.");
        var oldExitReceipt=_transition.Receipt; _events.Cancel(0);
        if (_transition.Phase!=FieldTransitionPhase.Idle || _transition.Cancel(oldExitReceipt)) throw new Exception("Field retirement left a stale terminal intent.");
        controlScene.OrbitHeading=Mathf.Pi/2;
        _events.Start(2); _events.Drain();
        if (_transition.Destination!=new FieldDestination(1024,1,WorldMap:new(1024,1)) || world.Variables.Read(0x12,false)!=1 || world.Variables.Read(2,false)!=3)
            throw new Exception("The world-map handoff lost the actual camera yaw, entry, travel mode, or changed field-only source variables.");
        _events.Cancel(2); exitState.Variables.Write(1024,512); _events.Start(3); _events.Drain();
        if (_transition.Destination.WorldMap!=new WorldMapArrival(2560,1)) throw new Exception("An explicit source world-map yaw lost its half-turn conversion.");
        _events.Cancel(3); exitState.Variables.Write(1024,-1); _events.Start(3); _events.Drain();
        if (_transition.Destination.WorldMap!=new WorldMapArrival(1024,1)) throw new Exception("A signed source sentinel did not retain the current camera yaw.");
        _events.Cancel(3);
        controlScene.SetActorPosition("0",Vector3.Zero); controlScene.PlayerTriangle=0;
        controlScene.SetControlEnabled(false);
        _events.Start(1); _events.Drain();
        if (_transition.Phase!=FieldTransitionPhase.Approaching || controlScene.Actors["0"].Position!=Vector3.Zero ||
            (exitState.Entities[0].Flags0&0x80)==0 || (exitState.Entities[0].Flags4&0x38)!=0x38)
            throw new Exception("The walking exit teleported the player or did not own its movement gates.");
        int approachTicks=0;
        while (_transition.Phase==FieldTransitionPhase.Approaching && approachTicks++<180) controlScene.AdvancePresentation();
        if (_transition.Phase!=FieldTransitionPhase.Ready || approachTicks<30 || approachTicks>=180 || controlScene.Actors["0"].Position.X<9.5f ||
            _transition.Destination!=new FieldDestination(13,2,2,0x20) || _events.Status(1)==FlowStatus.Complete)
            throw new Exception("A native walking exit did not reach its approach target before handing off: "+approachTicks+" "+controlScene.Actors["0"].Position);
        _events.Cancel(1);
        if ((exitState.Entities[0].Flags0&0x80)!=0 || (exitState.Entities[0].Flags4&0x38)!=0) throw new Exception("Cancelling an exit retained its collision or input lock.");
        controlScene.SetActorPosition("1",new(110,0,0));
        _events.Start(1); _events.Drain(); approachTicks=0;
        while (_transition.Phase==FieldTransitionPhase.Approaching && approachTicks++<1200) controlScene.AdvancePresentation();
        if (_transition.Phase!=FieldTransitionPhase.Ready || approachTicks>=1200 || controlScene.Actors["0"].Position.X>100.01f)
            throw new Exception("An obstructed exit hung forever or bypassed its walk surface: "+approachTicks+" "+controlScene.Actors["0"].Position);
        _events.Cancel(1);
        long exitBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                controlScene.SetActorPosition("0",Vector3.Zero); controlScene.PlayerTriangle=0;
                _events.Start(1); _events.Drain(); controlScene.AdvancePresentation();
                var active=_transition.Receipt; _events.Cancel(1);
                if (_transition.Phase!=FieldTransitionPhase.Idle || controlScene.ActorJobs.ContainsKey("0") || _transition.Arrive(active)) throw new Exception("A cancelled approach retained a job or accepted a stale arrival.");
            }
            exitBytes=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (exitBytes!=0) throw new Exception("Native field approaches allocate at dispatch, cancellation or source ticks: "+exitBytes);
        GD.Print("XENO_TYPED_FIELD_TRANSITION_PASS runtime_bytes=",exitBytes," repeat=1024 source_directions=1 entry=1 styling=1 collision_approach=1 blocked_exit=1 terminal_receipt=1 exact_cancel=1 no_state_transfer=1 released_json=1");
        GD.Print("XENO_TYPED_WORLDMAP_HANDOFF_PASS explicit_yaw=1 current_yaw=1 signed_sentinel=1 travel_mode=1 source_field_variables_preserved=1 owned_terminal_receipt=1 released_json=1");
        exitState.Events=null; _transition=null;
        ScriptedApproachContract(host,world);
        controlState.Events=null; controlScene.Free(); _field=field;
        XenoFieldState movieState;
        using (var source=JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true}},"world":{"vars":{"1024":0},"entities":{}},"catalog":[{"id":"field-movie","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"movie.play","args":{"asset":"movie.test","first_frame":10,"frames":20,"mode":1,"file_number":7,"sector_offset":4,"skippable":false},"await":true}],"to":"result"}]},
             "result":{"transitions":[{"automatic":true,"effects":[{"op":"copy","path":["vars","1024"],"value_path":["presentation","movie_frame"]}],"end":"complete"}]}}}]}
            """))
        {
            var bindings=new XenoSceneBindings(source.RootElement,field,_audio,static (_,_)=>null);
            var compiled=FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[0],bindings);
            bindings.Seal(); _events=new(world,new[] { compiled },this,bindings.ClockObservers); movieState=bindings.Field; movieState.Events=_events; _movie=movieState.Movie;
        }
        _events.Start(0); _events.Drain(); var movieReceipt=_movie.Receipt; var moviePlan=_movie.Active;
        if (moviePlan!=new FieldMoviePlan("movie.test",10,20,false,1,7,4) || _movie.Frame!=10 || _events.Status(0)!=FlowStatus.AwaitingPresentation) throw new Exception("A native movie lost its source clip, frame range or awaited owner.");
        if (_movie.SetFrame(movieReceipt,9) || _movie.SetFrame(movieReceipt,21) || !_movie.SetFrame(movieReceipt,15) || _movie.SetFrame(movieReceipt,14)) throw new Exception("An invalid decoder frame altered the movie clock.");
        if (!_movie.SetFrame(movieReceipt,20) || !_movie.Finish(_events,movieReceipt) || _movie.Finish(_events,movieReceipt)) throw new Exception("Native movie completion was not delivered exactly once.");
        _events.Drain();
        if (_events.Status(0)!=FlowStatus.Complete || movieState.Variables.Read(1024,true)!=20 || _movie.Active!=null) throw new Exception("The movie result did not use the actual decoder clock.");
        _events.Start(0); _events.Drain();
        if (_movie.Finish(_events,movieReceipt) || _movie.Cancel(movieReceipt) || _movie.Active!=moviePlan) throw new Exception("A stale movie callback stole the current playback.");
        _events.Cancel(0);
        if (_movie.Active!=null) throw new Exception("Field retirement retained a cancelled movie request.");
        long movieBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                _events.Start(0); _events.Drain();
                if (!ReferenceEquals(moviePlan,_movie.Active)) throw new Exception("Playback rebuilt its installed movie plan.");
                _movie.SetFrame(_movie.Receipt,20); _movie.Finish(_events,_movie.Receipt); _events.Drain();
            }
            movieBytes=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (movieBytes!=0) throw new Exception("Native movie requests or frame completion allocate: "+movieBytes);
        GD.Print("XENO_TYPED_FIELD_MOVIE_PASS runtime_bytes=",movieBytes," repeat=1024 installed_plan=1 source_frames=1 exact_complete=1 exact_cancel=1 stale_decoder_rejected=1 released_json=1");
        // fe a0 cue lists (80085678): each sound plays once, in list order, when first frame + cue frame is reached.
        using (var source=JsonDocument.Parse("""
            {"source":{},"world":{"entities":{}},"catalog":[{"id":"cued-movie","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"movie.play","args":{"asset":"movie.cued","first_frame":100,"frames":200,"file_number":8,"sector_offset":0,"skippable":false,"cues":[[0,"cue.a",7],[0,"cue.b",6],[60,"cue.c",0]],"cue_volume":0.7559055},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var tone=new AudioStreamWav { Data=new byte[64], Format=AudioStreamWav.FormatEnum.Format16Bits, MixRate=44100 };
            var bindings=new XenoSceneBindings(source.RootElement,field,_audio,(family,id)=>family=="sound" && id.StartsWith("cue.")?tone:null);
            var compiled=FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[0],bindings);
            bindings.Seal(); _events=new(world,new[] { compiled },this,bindings.ClockObservers); var cuedState=bindings.Field; cuedState.Events=_events; var cued=cuedState.Movie;
            _events.Start(0); _events.Drain(); var receipt=cued.Receipt;
            var taken=new System.Collections.Generic.List<(int Frame,int Channel)>();
            void Take() { while (cued.TakeCue(receipt,out var cue)) { if (!ReferenceEquals(cue.Sound,tone) || Math.Abs(cue.Volume-0x6000/(float)0x7f00)>1e-4f) throw new Exception("A movie cue lost its installed sound or driver volume."); taken.Add((cued.Frame,cue.Channel)); } }
            Take(); cued.SetFrame(receipt,159); Take();
            if (taken.Count!=2 || taken[0]!=(100,7) || taken[1]!=(100,6)) throw new Exception("Movie cues at frame 0 did not play at the first frame in list order.");
            cued.SetFrame(receipt,160); Take(); cued.SetFrame(receipt,200); Take();
            if (taken.Count!=3 || taken[2]!=(160,0)) throw new Exception("A movie cue did not play exactly once when its frame was reached.");
            cued.Finish(_events,receipt); _events.Drain();
        }
        GD.Print("XENO_TYPED_FIELD_MOVIE_CUES_PASS cues=3 order=1 once=1 volume=1");
        movieState.Events=null; _movie=null;
        XenoFieldState menuField;
        using (var source=JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{},"menu_mode":1,"menu_open":false},"catalog":[{"id":"native-field-menu","repeatable":true,"entry":"start","enter":[{"op":"set","path":["menu_open"],"value":true}],"on_end":[{"op":"set","path":["menu_open"],"value":false}],"nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"game.menu","args":{},"args_from":{"mode":["menu_mode"]},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var bindings=new XenoSceneBindings(source.RootElement,field,_audio,static (_,_)=>null);
            var program=FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[0],bindings);
            bindings.Seal(); _events=new(world,new[] {program},this,bindings.ClockObservers); menuField=bindings.Field; menuField.Events=_events; _menu=menuField.Menu;
        }
        _events.Start(0); _events.Drain(); var menuReceipt=_menu.Receipt!.Value;
        if (_menu.Mode!=1 || !menuField.MenuOpen || _events.Status(0)!=FlowStatus.AwaitingPresentation || _menu.Finish(_events,menuReceipt with {Sequence=menuReceipt.Sequence+1})) throw new Exception("A native field menu lost its source mode, wait or exact owner.");
        if (!_menu.Finish(_events,menuReceipt) || _menu.Finish(_events,menuReceipt)) throw new Exception("A native field menu accepted a duplicate or lost its completion.");
        _events.Drain(); if (menuField.MenuOpen || _events.Status(0)!=FlowStatus.Complete) throw new Exception("Closing a native field menu lost its source continuation.");
        long menuBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                _events.Start(0); _events.Drain(); var active=_menu.Receipt!.Value;
                if ((repeat&1)==0) { _menu.Finish(_events,active); _events.Drain(); } else _events.Cancel(0);
                if (_menu.Receipt.HasValue || menuField.MenuOpen || _menu.Finish(_events,active)) throw new Exception("A retired native field menu retained a gate or accepted its stale owner.");
            }
            menuBytes=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (menuBytes!=0) throw new Exception("Native field menu lifetimes allocate during dispatch, completion or cancellation: "+menuBytes);
        GD.Print("XENO_TYPED_FIELD_MENU_PASS runtime_bytes=0 repeat=1024 source_mode=1 exact_owner=1 native_wait=1 completion_once=1 cancellation=1 stale_rejected=1 released_json=1");
        menuField.Events=null; _menu=null;
        // fe da: the save-point menu behind the menu program's two questions (801c57a4).
        using (var source=JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{},"menu_open":false},"catalog":[{"id":"save-prompt","entry":"start","nodes":{
             "start":{"transitions":[{"automatic":true,"commands":[{"type":"game.menu","args":{"mode":1,"save_prompt":{"question":{"lines":["Save?"],"choices":["No","Yes"]},"confirmation":{"lines":["Are you sure you","don't need to save?"],"choices":["Yes","No"]}}},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var bindings=new XenoSceneBindings(source.RootElement,field,_audio,static (_,_)=>null);
            var program=FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[0],bindings);
            bindings.Seal(); _events=new(world,new[] {program},this,bindings.ClockObservers); var promptField=bindings.Field; promptField.Events=_events; _menu=promptField.Menu;
            _events.Start(0); _events.Drain(); var promptReceipt=_menu.Receipt!.Value;
            if (_menu.Mode!=1 || _menu.SavePrompt is not { Question:{ Left:"No",Right:"Yes",Lines:["Save?"] },Confirmation:{ Left:"Yes",Right:"No",Lines:["Are you sure you","don't need to save?"] } })
                throw new Exception("The fe da save prompt lost its retail rows or answers.");
            if (!_menu.Finish(_events,promptReceipt) || _menu.SavePrompt!=null) throw new Exception("A finished save prompt kept its plan.");
            _events.Drain(); if (_events.Status(0)!=FlowStatus.Complete) throw new Exception("A declined save prompt did not return to its script.");
            promptField.Events=null; _menu=null;
        }
        foreach (string malformed in new[] {
            """{"mode":0,"save_prompt":{"question":{"lines":["Save?"],"choices":["No","Yes"]},"confirmation":{"lines":["Sure?"],"choices":["Yes","No"]}}}""",
            """{"mode":1,"save_prompt":{"question":{"lines":["Save?"],"choices":["No"]},"confirmation":{"lines":["Sure?"],"choices":["Yes","No"]}}}""",
            """{"mode":1,"save_prompt":{"question":{"lines":["Save?"],"choices":["No","Yes"]}}}""" })
        {
            using var source=JsonDocument.Parse("{\"source\":{\"variable_signed\":{}},\"world\":{\"vars\":{},\"entities\":{}},\"catalog\":[{\"id\":\"bad\",\"entry\":\"start\",\"nodes\":{\"start\":{\"transitions\":[{\"automatic\":true,\"commands\":[{\"type\":\"game.menu\",\"args\":"+malformed+",\"await\":true}],\"end\":\"complete\"}]}}}]}");
            var bindings=new XenoSceneBindings(source.RootElement,field,_audio,static (_,_)=>null); bool refused=false;
            try { FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[0],bindings); } catch (Exception error) when (error is ArgumentException or KeyNotFoundException or InvalidOperationException) { refused=true; }
            if (!refused) throw new Exception("A malformed save prompt was bound: "+malformed);
        }
        GD.Print("XENO_TYPED_SAVE_PROMPT_PASS retail_rows=1 answers=2 malformed_rejected=3 completion_once=1");
        XenoFieldState battleField;
        using (var source=JsonDocument.Parse("""
            {"source":{"field":2,"variable_signed":{"1024":true,"1026":true}},"world":{"vars":{"1024":3,"1026":0},"entities":{}},"catalog":[
             {"id":"returning-battle","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"battle.play","args":{"resume":true},"args_from":{"asset":["vars","1024"]},"await":true}],"to":"returned"}]},
              "returned":{"transitions":[{"automatic":true,"effects":[{"op":"add","path":["vars","1026"],"value":1}],"end":"complete"}]}}},
             {"id":"story-battle","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"battle.play","args":{"asset":1,"return_field":14,"entry":0},"await":true}],"end":"complete"}]}}},
             {"id":"geometry-registers","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["presentation","shared_geometry"],"value":[1,2,3,4,5,6]},{"op":"set","path":["party_state","0","mounted"],"value":true}],"end":"complete"}]}}}]}
            """))
        {
            var bindings=new XenoSceneBindings(source.RootElement,field,_audio,static (_,_)=>null); var compiled=new FlowProgram<XenoWorld,XenoPresentation>[3];
            for (int slot=0;slot<3;slot++) compiled[slot]=FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[slot],bindings);
            bindings.Seal(); _events=new(world,compiled,this,bindings.ClockObservers); battleField=bindings.Field; battleField.Events=_events; _battleHandoff=battleField.BattleHandoff;
        }
        var canonicalParty=world.Roster.Active[0]; _events.Start(0); _events.Drain(); var battleReceipt=_battleHandoff.Receipt;
        if (_battleHandoff.Active!=new BattleHandoff(2,3,true,null) || world.Battle!=null || _events.Status(0)!=FlowStatus.AwaitingPresentation) throw new Exception("A battle request lost its actual field or created an independent encounter before the handoff.");
        var encounter=world.BeginBattle(); long hp=canonicalParty.Hp; encounter[0].Character.Hp--;
        if (!ReferenceEquals(canonicalParty,encounter[0].Character) || world.Roster.Active[0].Hp!=hp-1 || battleField.Variables.Read(1024,true)!=3) throw new Exception("The scene handoff copied party stats or field locals.");
        world.EndBattle();
        if (!_battleHandoff.Finish(_events,battleReceipt) || _battleHandoff.Finish(_events,battleReceipt)) throw new Exception("A returning battle lost its one owning field invocation.");
        _events.Drain();
        if (battleField.Variables.Read(1026,true)!=1 || _events.Status(0)!=FlowStatus.Complete || !ReferenceEquals(world.Roster.Active[0],canonicalParty)) throw new Exception("Battle return merged or replaced party records instead of resuming its actual field.");
        _events.Start(1); _events.Drain();
        if (_battleHandoff.Active!=new BattleHandoff(2,1,false,new(14,0)) || _battleHandoff.Finish(_events,_battleHandoff.Receipt) || _battleHandoff.Cancel(battleReceipt)) throw new Exception("A terminal story battle resumed its old field or accepted a stale owner.");
        _events.Cancel(1);
        if (_battleHandoff.Active.HasValue) throw new Exception("Field retirement retained a battle request.");
        _events.Start(2); _events.Drain();
        if (world.GeometryRegisters!=new FieldGeometryRegisters(1,3,2,4,6,5) || !canonicalParty.Mounted) throw new Exception("Source geometry registers or mounting wrote a duplicate state bank.");
        long handoffStateBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                _events.Start(0); _events.Drain(); _battleHandoff.Finish(_events,_battleHandoff.Receipt); _events.Drain();
                _events.Start(1); _events.Drain(); _events.Cancel(1); _events.Start(2); _events.Drain();
            }
            handoffStateBytes=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (handoffStateBytes!=0) throw new Exception("Battle request/return, source register writes or canonical mounting allocate: "+handoffStateBytes);
        GD.Print("XENO_TYPED_BATTLE_HANDOFF_PASS runtime_bytes=",handoffStateBytes," repeat=1024 same_roster_record=1 retained_field_locals=1 exact_return_receipt=1 terminal_destination=1 stale_owner_rejected=1 typed_geometry_registers=1 canonical_mount=1 no_stat_merge=1 released_json=1");
        battleField.Events=null; _battleHandoff=null;
        _audio.CommandCompleted -= AudioCompleted; field.Free(); state.Events = null;
        GD.Print("XENO_TYPED_SCENE_CONTRACT_OK runtime_bytes=", bytes, " native_actor=1 canonical_roster=1 native_audio=1 source_wait=1 typed_result=1 released_json=1 no_command_bags=1");
    }

    /// <summary>Retail 80092894 mode 1 (player.approach) sets the controlled body's flags4 0x38, so 8007c780 skips the
    /// triangle material mask on every walkmesh layer while it steers, and clears the bits when it arrives or has held
    /// still for 65 frames. Field 302's entry scene walks through the door strip whose material blocks the player class.</summary>
    private void ScriptedApproachContract(Node host,XenoWorld world)
    {
        var previousField=_field; var previousEvents=_events;
        var scene=_field=new FieldScene(); host.AddChild(scene); scene.SetPhysicsProcess(false);
        using (var geometry=Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"movement_classes":{"player":4,"actor":1},"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[{"vertices":[[-2,0,-1],[-2,0,1],[4,0,-1],[4,0,1],[6,0,-1],[6,0,1],[14,0,-1],[14,0,1]],"triangles":[{"vertices":[0,1,3],"neighbours":[-1,-1,1]},{"vertices":[0,3,2],"neighbours":[0,2,-1]},{"vertices":[2,3,5],"neighbours":[1,-1,3],"blocked_classes":4},{"vertices":[2,5,4],"neighbours":[2,4,-1],"blocked_classes":4},{"vertices":[4,5,7],"neighbours":[3,-1,5]},{"vertices":[4,7,6],"neighbours":[4,-1,-1]}]}]}""").AsGodotDictionary())
        using (var images=new Godot.Collections.Dictionary()) if (scene.LoadField(geometry,images)!=Error.Ok) throw new Exception("Scripted-approach geometry did not load.");
        XenoFieldState state;
        using (var source=JsonDocument.Parse("""
            {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{
             "0":{"initialized":true,"enabled":true,"update_tick":0,"flags0":16384,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},
             "catalog":[{"id":"approach-through","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"player.approach","args":{"x":640,"z":0},"await":true}],"end":"complete"}]}}},
              {"id":"approach-held","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"player.approach","args":{"x":1920,"z":0},"await":true}],"end":"complete"}]}}}]}
            """))
        {
            var bindings=new XenoSceneBindings(source.RootElement,scene,_audio,static (_,_)=>null);
            var compiled=new FlowProgram<XenoWorld,XenoPresentation>[2];
            for (int slot=0;slot<2;slot++) compiled[slot]=FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[slot],bindings);
            bindings.Seal(); _events=new(world,compiled,this,bindings.ClockObservers); state=bindings.Field; state.Events=_events;
        }
        if (scene.AttachPlayer("0",scene.WalkmeshLayers[0],0)!=Error.Ok) throw new Exception("The scripted approach could not attach its body.");
        // Pad walking stops at the door strip: its material blocks the player class.
        scene.SetActorPosition("0",Vector3.Zero); scene.PlayerTriangle=1;
        for (int tick=0;tick<60;tick++) scene.MoveActor(Vector3.Right,1d/30,"0");
        if (scene.Actors["0"].Position.X>4.01f) throw new Exception("The blocked material did not stop pad walking: "+scene.Actors["0"].Position);
        long bytes=0; int through=0,held=0;
        for (int pass=0;pass<2;pass++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<16;repeat++)
            {
                scene.SetActorPosition("0",Vector3.Zero); scene.PlayerTriangle=1;
                _events.Start(0); _events.Drain();
                if ((state.Entities[0].Flags4&0x38)!=0x38 || !scene.ActorCollisionLayers["0"].Unrestricted(0) || !scene.ActorCollisionLayers["0"].Unrestricted(2))
                    throw new Exception("The scripted approach did not set flags4 0x38 on the steered body.");
                through=0; while (_events.Status(0)!=FlowStatus.Complete && through++<300) { scene.AdvancePresentation(); _events.Drain(); }
                if (through>=300 || scene.Actors["0"].Position.X<9.74f || (state.Entities[0].Flags4&0x38)!=0 || scene.ActorCollisionLayers["0"].Unrestricted(0))
                    throw new Exception("The scripted approach did not cross the blocked strip or kept its layers: "+through+" "+scene.Actors["0"].Position);
                _events.Start(1); _events.Drain();
                held=0; while (_events.Status(1)!=FlowStatus.Complete && held++<600) { scene.AdvancePresentation(); _events.Drain(); }
                if (held>=600 || scene.Actors["0"].Position.X>14.01f || (state.Entities[0].Flags4&0x38)!=0 || scene.ActorCollisionLayers["0"].Unrestricted(0))
                    throw new Exception("A held scripted approach did not end after 65 still frames or kept its layers: "+held+" "+scene.Actors["0"].Position);
            }
            bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (bytes!=0) throw new Exception("The scripted approach allocates at dispatch, completion or source ticks: "+bytes);
        GD.Print("XENO_SCRIPTED_APPROACH_LAYERS_PASS runtime_bytes=",bytes," repeat=16 pad_blocked=1 material_unrestricted=1 cleared_on_arrival=1 cleared_after_65_still=1 through_ticks=",through," held_ticks=",held);
        state.Events=null; scene.Free(); _field=previousField; _events=previousEvents;
    }
}
