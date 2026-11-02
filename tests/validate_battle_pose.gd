extends SceneTree
## Uses real installed sounds and the game's presentation binding. No simulated
## animation or audio receipts stand in for the native owners.
const Field=preload("res://addons/wol_engine/runtime/world/field_scene.gd")
const Events=preload("res://addons/wol_engine/runtime/events/world_event_runtime.gd")
func _initialize()->void:call_deferred("run")
func run()->void:
    var loop:Node=root.get_node("TitleLoop")
    loop.paused=true
    var folder:=""
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--content="):folder=argument.trim_prefix("--content=")
    assert(not folder.is_empty())
    var assets:Node=root.get_node("XenogearsAssets")
    var records:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(folder.path_join("assets.json")))
    assets.resolved_assets.clear()
    assets.asset_metadata=records
    for key:String in records:assets.resolved_assets[key]=folder.path_join(records[key].file)
    var content:Dictionary=assets.field_content("battle.2.1")
    var field:=Field.new()
    root.add_child(field)
    current_scene=field
    field.set_physics_process(false)
    assert(field.load_field(content.document,content.textures)==OK)
    var rig:Dictionary=assets.rig_content("battle-weltall")
    assert(field.set_rig("0",rig.scene)==OK)
    loop.field_view=field
    var program:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(folder.path_join("pose.json")))
    loop.runtime=Events.new(program.catalog,program.actions,{},6,program.configuration)
    assert(loop.runtime.errors.is_empty(),str(loop.runtime.errors))
    loop.state=loop.runtime.dispatch(loop.runtime.initial_state(program.world),"pose.start").state
    var sounds:Array=[]
    var initial:Vector3=field.actors["0"].position
    for tick in 177:
        for command:Dictionary in loop.state.outbox:
            if command.type=="sound.play":sounds.append({"clock":int(loop.state.world._event_clock),"asset":command.args.asset})
        loop._present_commands()
        assert(loop.failure.is_empty(),loop.failure)
        if tick==0:
            assert(not rig.scene.find_child("Part23",true,false).visible and not rig.scene.find_child("Part29",true,false).visible)
        if tick==176:break
        field.advance_presentation()
        loop.audio.advance_presentation()
        var result:Dictionary=loop.runtime.advance_ticks(loop.state)
        assert(result.ok,str(result.get("error","")))
        loop.state=result.state
        if tick==87:loop.state=JSON.parse_string(JSON.stringify(loop.state))
        if tick%10==0:await process_frame
    assert(sounds.size()==8,str(sounds))
    for index in sounds.size():
        assert(sounds[index].clock==[28,68,116,156][index/2])
        assert(sounds[index].asset=="gear.base.battle-weltall."+str(1+index%2))
    assert(field.actors["0"].position.is_equal_approx(initial+Vector3(0,0,27.578125)))
    assert(loop.audio.channels["3"].stream is AudioStreamOggVorbis and loop.audio.channels["4"].stream is AudioStreamOggVorbis)
    loop.state=loop.runtime.dispatch(loop.state,"pose.stop").state
    loop._present_commands()
    assert(loop.failure.is_empty() and field.rig_root_motion.is_empty())
    assert(loop.state.outbox.is_empty(),"Stopping a pose must retire its pending timer immediately")
    var restart_clock:int=loop.state.world._event_clock
    loop.state=loop.runtime.dispatch(loop.state,"pose.start").state
    loop._present_commands()
    assert(field.rig_root_motion.has("0"),"A cancelled timer must not delay a restarted pose")
    var restarted_sounds:=0
    for tick in 28:
        field.advance_presentation()
        loop.audio.advance_presentation()
        loop.state=loop.runtime.advance_ticks(loop.state).state
        for command:Dictionary in loop.state.outbox:
            if command.type=="sound.play":
                restarted_sounds+=1
                assert(int(loop.state.world._event_clock)==restart_clock+28)
        loop._present_commands()
    assert(restarted_sounds==2 and loop.failure.is_empty())
    loop.state=loop.runtime.dispatch(loop.state,"pose.stop").state
    loop._present_commands()
    assert(loop.state.outbox.is_empty() and field.rig_root_motion.is_empty())
    print("XENO_BATTLE_POSE_PASS: native pose timeline, exact footstep boundaries, real installed audio, timed visibility, two walking loops, restored save, interruption and immediate restart")
    for channel in 8:loop.audio.present_command({"type":"sound.stop","args":{"channel":channel}})
    loop.field_view=null
    await root.get_node("SceneManager").retire_rendered_node(field)
    quit()
