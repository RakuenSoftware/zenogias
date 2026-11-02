extends SceneTree
## Exercise the actual scene adapter, audio and native event pump, through the
## opening nightmare. The battle remains an explicit development boundary.
func _initialize() -> void:call_deferred("run")

func run() -> void:
    var loop: Node = root.get_node("TitleLoop")
    loop.paused = true
    loop.set_physics_process(false)
    var assets: Node = root.get_node("XenogearsAssets")
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--installation="):assets.root_path = argument.trim_prefix("--installation=")
    assets.reload_assets()
    assert(assets.failure.is_empty(),assets.failure)
    assert(assets.resolved_assets.has("field.2.events.3"),"Reinstall local discs to compile the opening nightmare")
    loop.state = {"world":{"vars":{"0":3}}}
    loop.change_field(2)
    for frame in 4:await process_frame
    assert(is_instance_valid(loop.field_view),"The opening field did not load")
    var field: Node3D = loop.field_view.field
    field.set_physics_process(false)
    assert(loop.field_view.visible and loop.presentation_prepared,"The initialized camera must be prepared beneath the loading overlay")
    assert(not field.camera.global_position.is_zero_approx(),"The prepared camera must not expose the world origin")
    var first_eye := Vector3.ZERO
    var camera_moved := false
    for tick in 1200:
        if tick%30==0:field.advance_dialogue()
        loop._physics_process(1.0/60.0)
        if tick==0:
            assert(loop.field_view.visible)
            first_eye = field.camera.global_position
            assert(not first_eye.is_zero_approx(),"The source camera was left at the world origin")
        elif field.camera.global_position.distance_squared_to(first_eye)>0.01:camera_moved = true
        if not loop.failure.is_empty():
            assert("battle.play" in loop.failure,"The opening stopped before its battle handoff: "+loop.failure)
            assert(camera_moved,"The camera never advanced through the village shots")
            assert(loop.paused,"An unsupported scene must stop explicitly, not leave an apparently frozen event pump")
            print("XENO_NIGHTMARE_PASS: actual audio/event adapter, initialized camera, advancing village shots, explicit unfinished battle boundary")
            loop.field_view = null
            await root.get_node("SceneManager").retire_rendered_node(current_scene)
            quit();return
        if tick%15==0:await process_frame
    push_error("The opening nightmare stalled before its scripted battle handoff")
    quit(1)
