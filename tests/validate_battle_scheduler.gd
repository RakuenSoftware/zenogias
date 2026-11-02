extends SceneTree
const Events=preload("res://addons/wol_engine/runtime/events/world_event_runtime.gd")
func _initialize()->void:call_deferred("run")
func run()->void:
    root.get_node("TitleLoop").paused=true
    root.get_node("TitleLoop").set_physics_process(false)
    var folder:=""
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--fixtures="):folder=argument.trim_prefix("--fixtures=")
    assert(not folder.is_empty())
    for name:String in ["budget","holes","duplicate","self"]:
        var program:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(folder.path_join(name+".json")))
        var runtime=Events.new(program.catalog,program.actions,{},6,program.configuration)
        assert(runtime.errors.is_empty(),str(runtime.errors))
        var result:Dictionary=runtime.dispatch(runtime.initial_state(program.world),"battle.enter")
        assert(result.ok,str(result.get("error","")))
        var state:Dictionary=result.state
        var commands:Array=[]
        for tick in 4:
            result=runtime.advance_ticks(state)
            assert(result.ok,str(result.get("error","")))
            state=result.state
            result=runtime.dispatch(state,"battle.tick")
            assert(result.ok,str(result.get("error","")))
            state=result.state
            for command:Dictionary in state.outbox.duplicate(true):
                if command.type=="wait":continue
                commands.append({"tick":tick+1,"event":command.event})
                result=runtime.complete_command(state,command.id)
                assert(result.ok,str(result.get("error","")))
                state=result.state
            if name=="budget" and tick==0:assert(commands.size()==4,"A source slice must execute exactly four instructions")
            if name=="holes" and tick==1:
                assert(state.world.actors["1"].selected_slot==2 and state.world.actors["1"].slots["1"].routine==2)
                assert(commands.size()==1 and ".routine.3.call.2" in commands[0].event,"New lower-slot requests cannot preempt an occupied higher slot")
        if name=="budget":assert(commands.size()==5 and commands[4].tick==2)
        if name=="duplicate":assert(commands.size()==2 and commands[0].tick==2 and commands[1].tick==4 and ".call.2" in commands[0].event and ".call.1" in commands[1].event)
        if name=="self":
            assert(commands.size()==3,"Ending a secondary invocation replaces the original primary with idle entry1")
            for command:Dictionary in commands:assert(command.tick==1 and ".routine.2.call.1" in command.event,"A self-request preempts within the current four-opcode slice")
    print("XENO_BATTLE_SCHEDULER_PASS: four-instruction slices, actor cadence, first-free allocation, highest-slot priority and duplicate routine invocations")
    quit()
