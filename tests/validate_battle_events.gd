extends SceneTree
## Script control-flow test only: presentation completions are simulated.
## This is not a rendered fight or a substitute for New Game integration.
const Events=preload("res://addons/wol_engine/runtime/events/world_event_runtime.gd")
func _initialize()->void:call_deferred("run")
func run()->void:
    root.get_node("TitleLoop").paused=true
    root.get_node("TitleLoop").set_physics_process(false)
    var path:=""
    for arg in OS.get_cmdline_user_args():
        if arg.begins_with("--program="):path=arg.trim_prefix("--program=")
    assert(not path.is_empty(),"Provide a locally converted original battle program")
    var program:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(path))
    var runtime=Events.new(program.catalog,program.actions,{},6,program.configuration)
    assert(runtime.errors.is_empty(),str(runtime.errors))
    var result:Dictionary=runtime.dispatch(runtime.initial_state(program.world),"battle.enter")
    assert(result.ok,str(result.get("error","")))
    var state:Dictionary=result.state
    var dialogues:=0
    var actions:Array=[]
    var won:=false
    var silent_result:=false
    for tick in 10000:
        result=runtime.advance_ticks(state)
        assert(result.ok,str(result.get("error","")))
        state=result.state
        result=runtime.dispatch(state,"battle.tick")
        assert(result.ok,str(result.get("error","")))
        state=result.state
        for actor:String in state.world.cadence.steps:
            assert(state.world.cadence.steps[actor]>=0 and state.world.cadence.steps[actor]<=4)
        var returned:=false
        for command:Dictionary in state.outbox.duplicate(true):
            if command.type=="wait":continue
            if command.type=="dialogue.open":dialogues+=1
            if command.type in ["battle.rig_action","battle.rig_animation"]:actions.append(command.args)
            if command.type=="battle.combat_result":won=command.args.result=="success"
            if command.type=="battle.result_presentation":silent_result=command.args.silent
            if command.type=="battle.script_return":returned=true
            result=runtime.complete_command(state,command.id)
            assert(result.ok,str(result.get("error","")))
            state=result.state
        if returned:
            assert(won and silent_result and dialogues==6)
            assert(actions.size()==21,"Missing original Gear requests: "+str(actions.size()))
            print("XENO_BATTLE_EVENTS_PASS: native invocation stack, six dialogues, original Gear requests and final handoff; presentation completions simulated")
            quit();return
        if tick%60==0:await process_frame
    push_error("The converted original battle script stalled")
    quit(1)
