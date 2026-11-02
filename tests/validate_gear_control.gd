extends SceneTree
const Events=preload("res://addons/wol_engine/runtime/events/world_event_runtime.gd")
func _initialize()->void:
    root.get_node("TitleLoop").paused=true
    var path:=""
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--program="):path=argument.trim_prefix("--program=")
    assert(not path.is_empty())
    var program:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(path))
    var runtime=Events.new(program.catalog,program.actions,{},6,program.configuration)
    assert(runtime.errors.is_empty(),str(runtime.errors))
    var result:Dictionary=runtime.dispatch(runtime.initial_state(program.world),"gear.play")
    assert(result.ok)
    var state:Dictionary=result.state
    var flow:String=program.catalog[0].id
    assert(state.world.rig_resources["4"].target_snapshot=="5" and not state.world.rig_resources["4"].busy)
    for tick in 3:
        state=runtime.advance_ticks(state).state
        assert(state.flows[flow].node=="pc.0006.waiting")
    state=runtime.advance_ticks(state).state
    assert(state.flows[flow].node=="pc.000a" and state.outbox.is_empty())
    state=JSON.parse_string(JSON.stringify(state))
    for tick in 40:
        state=runtime.advance_ticks(state).state
        state=runtime.dispatch(state,"gear.play").state
        assert(state.flows[flow].status=="active" and not state.world.rig_resources["4"].busy)
    result=runtime.dispatch(state,"target.release")
    assert(result.ok and result.state.flows[flow].status=="ended" and result.state.world.rig_resources["4"].busy)
    var world:Dictionary=program.world.duplicate(true)
    world.rig_resources["4"].target_snapshot="5"
    world.rig_resources["5"].busy=false
    result=runtime.dispatch(runtime.initial_state(world),"gear.play")
    assert(result.ok and result.state.flows[flow].node=="pc.0000.branch.0.waiting" and result.state.world._event_clock==0)
    result=runtime.advance_ticks(result.state)
    assert(result.ok and result.state.flows[flow].node=="pc.0000.branch.0.waiting")
    result=runtime.advance_ticks(result.state)
    assert(result.ok and result.state.flows[flow].status=="ended" and result.state.world._event_clock==2 and result.state.outbox.is_empty())
    print("XENO_GEAR_CONTROL_PASS: compiled target branches, exact 30 Hz waits, target-dependent blocking, save restoration and native release")
    quit()
