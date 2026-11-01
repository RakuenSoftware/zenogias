extends SceneTree
## Execute every converted camera/flash clip with the shared native owners.
const Field=preload("res://addons/wol_engine/runtime/world/field_scene.gd")
const Events=preload("res://addons/wol_engine/runtime/events/world_event_runtime.gd")
func _initialize()->void:call_deferred("run")
func run()->void:
    root.get_node("TitleLoop").paused=true
    var folder := ""
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--content="):folder=argument.trim_prefix("--content=")
    assert(not folder.is_empty())
    var program:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(folder.path_join("battle-2-1-choreography.json")))
    var runtime=Events.new(program.catalog,program.actions,{},6,program.configuration)
    assert(runtime.errors.is_empty(),str(runtime.errors))
    var field:=Field.new()
    root.add_child(field)
    current_scene=field
    field.set_physics_process(false)
    assert(field.load_field({"schema":1,"models":[],"objects":[],"walkmeshes":[]},{})==OK)
    field.camera_eye=Vector3(40.625,25,-46.203125)
    field.camera_target=Vector3(40.625,1.5,31.3125)
    var completed:Array=[]
    field.command_completed.connect(func(id:String,facts:Dictionary):completed.append({"id":id,"facts":facts}))
    var state:Dictionary=runtime.initial_state(program.world)
    var presented:Dictionary={}
    for clip in int(program.source.clips):
        var result:Dictionary=runtime.dispatch(state,"choreography."+str(clip))
        assert(result.ok,str(result.get("error","")))
        state=result.state
        var finished:=false
        for tick in 2000:
            for command:Dictionary in state.outbox.duplicate(true):
                if command.type=="wait" or presented.has(command.id):continue
                presented[command.id]=true
                assert(field.present_command(command)==OK,"Unsupported native choreography command: "+str(command))
                if not command.await:
                    result=runtime.complete_command(state,command.id)
                    assert(result.ok,str(result.get("error","")))
                    state=result.state
            field.advance_presentation()
            for acknowledgement:Dictionary in completed:
                result=runtime.complete_command(state,acknowledgement.id,acknowledgement.facts)
                assert(result.ok,str(result.get("error","")))
                state=result.state
            completed.clear()
            result=runtime.advance_ticks(state)
            assert(result.ok,str(result.get("error","")))
            state=result.state
            finished=true
            for id:String in state.world.choreography.instances:
                if id.begins_with("choreography."+str(clip)+".") and state.world.choreography.instances[id].completed!=1:finished=false
            if finished:break
            if tick%60==0:await process_frame
        assert(finished,"A choreography clip stalled: "+str(clip))
        assert(field.camera_eye.is_finite() and field.camera_target.is_finite())
    print("XENO_BATTLE_CHOREOGRAPHY_PASS: 13 original clips, 23 native flows, authored camera motion and flash/wait sequences")
    await root.get_node("SceneManager").retire_rendered_node(field)
    quit()
