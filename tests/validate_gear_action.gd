extends SceneTree
## Run a converted original Gear action through WorldEventRuntime and native
## glTF animation. This isolated check does not bypass the unfinished battle.
const Field=preload("res://addons/wol_engine/runtime/world/field_scene.gd")
const Events=preload("res://addons/wol_engine/runtime/events/world_event_runtime.gd")
func _initialize()->void:call_deferred("run")
func run()->void:
    root.get_node("TitleLoop").paused=true
    var folder := ""
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--content="):folder=argument.trim_prefix("--content=")
    assert(not folder.is_empty(),"Provide privately converted battle resources")
    var program:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(folder.path_join("gear4-action85.json")))
    var field:=Field.new()
    root.add_child(field)
    current_scene=field
    field.set_physics_process(false)
    assert(field.load_field({"schema":1,"models":[],"objects":[{"id":4,"position":[0,0,0],"sprite":true},{"id":5,"position":[0,0,0],"sprite":true}],"walkmeshes":[]},{})==OK)
    var document:=GLTFDocument.new()
    var gltf:=GLTFState.new()
    assert(document.append_from_buffer(FileAccess.get_file_as_bytes(folder.path_join("rig-battle-enemy2.glb")),"",gltf)==OK)
    var scene:Node3D=document.generate_scene(gltf)
    assert(field.set_rig("4",scene)==OK)
    var parts:Array=scene.find_children("Part*","MeshInstance3D",true,false)
    assert(not parts.is_empty(),"Converted Gear geometry must retain its source bone binding")
    var part:MeshInstance3D=parts[0]
    assert(field.present_command({"type":"rig.part_visible","args":{"actor":"4","part":str(part.name),"visible":false}})==OK and not part.visible)
    assert(field.present_command({"type":"rig.part_visible","args":{"actor":"4","part":str(part.name),"visible":true}})==OK and part.visible)
    assert(field.present_command({"type":"rig.animation","args":{"actor":"4","clips":["pose_1_loop"],"loop":true}})==OK)
    field.advance_presentation()
    var bones:Array=scene.find_children("Bone*","Node3D",true,false)
    assert(field.present_command({"type":"actor.attach","args":{"actor":"5","target":"4","node":str(bones[0].name),"offset":[1,0,0]}})==OK)
    var initial:Array=[]
    for bone:Node3D in bones:initial.append(bone.quaternion)
    var changed:=false
    var runtime=Events.new(program.catalog,program.actions,{},6,program.configuration)
    assert(runtime.errors.is_empty(),str(runtime.errors))
    var result:Dictionary=runtime.dispatch(runtime.initial_state(program.world),"gear.play")
    assert(result.ok,str(result.get("error","")))
    var state:Dictionary=result.state
    var presented:Dictionary={}
    var completed:Array=[]
    field.command_completed.connect(func(id:String,facts:Dictionary):completed.append({"id":id,"facts":facts}))
    for tick in 2000:
        for command:Dictionary in state.outbox.duplicate(true):
            if command.type=="wait" or presented.has(command.id):continue
            presented[command.id]=true
            assert(field.present_command(command)==OK,"A converted Gear presentation was unsupported: "+str(command))
            if not command.await:
                result=runtime.complete_command(state,command.id)
                assert(result.ok,str(result.get("error","")))
                state=result.state
        field.advance_presentation()
        assert(field.actors["5"].position.is_equal_approx(field.geometry.to_local(bones[0].to_global(Vector3(1,0,0)))),"Attachment lost its original native bone transform")
        for index in bones.size():
            if not bones[index].quaternion.is_equal_approx(initial[index]):changed=true
        for acknowledgement:Dictionary in completed:
            result=runtime.complete_command(state,acknowledgement.id,acknowledgement.facts)
            assert(result.ok,str(result.get("error","")))
            state=result.state
        completed.clear()
        result=runtime.advance_ticks(state)
        assert(result.ok,str(result.get("error","")))
        state=result.state
        if state.flows[program.catalog[0].id].status=="ended" and state.outbox.is_empty():
            assert(changed,"The Gear event ran without animating its original bones")
            assert(field.rig_players["4"].current_animation=="pose_1_loop")
            print("XENO_GEAR_ACTION_PASS: original action85, native pose blends and completion barriers, animated bones, idle restoration")
            await root.get_node("SceneManager").retire_rendered_node(field)
            quit();return
        if tick%30==0:await process_frame
    push_error("The converted Gear action did not complete")
    quit(1)
