extends SceneTree
## Diagnostic benchmark of the real Field2 pump before the battle boundary.
## Reports observed timing; never substitutes synthetic presentation acks.
func _initialize()->void:call_deferred("run")
func run()->void:
    var target_ticks:=180
    var battle:=false
    var village:=false
    var well:=false
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--ticks="):target_ticks=int(argument.trim_prefix("--ticks="))
        if argument=="--battle":battle=true
        if argument=="--village":village=true
        if argument=="--well":village=true;well=true
    var loop:Node=root.get_node("TitleLoop")
    loop.paused=true
    var assets:Node=root.get_node("XenogearsAssets")
    assets.root_path="res://assets/local/xenogears/"
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
    assets.reload_assets()
    assert(assets.failure.is_empty(),assets.failure)
    assert(not (village and battle),"Choose village or the opening battle")
    loop.state={"world":{"vars":{"0":7 if village else 3}}}
    loop.change_field(1 if village else 2,7 if village else 0)
    for frame in 4:await process_frame
    assert(is_instance_valid(loop.field_view))
    RenderingServer.viewport_set_measure_render_time(root.get_viewport_rid(),true)
    if well:
        var field:Node=loop.field_view.field
        var start:Dictionary=field.surface_position(Vector3(-1.1,0,-0.5))
        assert(start.ok)
        field.actors["1"].position=start.position
        field.player_triangle=start.triangle
        field.actors["1"].reset_physics_interpolation()
    else:Input.action_press("ui_right" if village else "ui_accept")
    if battle:
        var battle_deadline:=Time.get_ticks_usec()+20000000
        while (loop.battle_request.is_empty() or not is_instance_valid(loop.field_view) or loop.paused) and Time.get_ticks_usec()<battle_deadline:
            assert(loop.failure.is_empty(),loop.failure)
            if is_instance_valid(loop.field_view) and not loop.field_view.field.dialogues.is_empty():loop.field_view.field.advance_dialogue()
            await process_frame
        assert(not loop.battle_request.is_empty() and is_instance_valid(loop.field_view) and not loop.paused,"The real nightmare did not hand off to the battle")
    loop.runtime.diagnostics={"enabled":true}
    var samples:Array[float]=[]
    var last:int=Time.get_ticks_usec()
    var deadline:int=last+90000000
    var measured_start:int=0
    var final_clock:=0
    var final_metrics:Dictionary={}
    var completed_battle:=false
    var draw_calls:=0.0
    var cpu_physics:=0.0
    var cpu_process:=0.0
    var gpu_render:=0.0
    var cpu_render:=0.0
    var well_entered:=false
    var well_jumped:=false
    var slow_frames:Array=[]
    var stage:= "approach"
    while int(loop.state.get("world",{}).get("_event_clock",0))<target_ticks and Time.get_ticks_usec()<deadline:
        assert(loop.failure.is_empty(),loop.failure)
        if well:
            var field:Node=loop.field_view.field
            well_entered=well_entered or not field.control_enabled
            stage="hidden" if not field.actors["1"].visible else "dialogue" if not field.dialogues.is_empty() else "recover" if well_entered and not field.control_enabled else "returned" if well_entered else "approach"
            var axis:Vector2=Vector2(Vector3.FORWARD.dot(Vector3(field.camera.global_basis.x.x,0,field.camera.global_basis.x.z).normalized()),Vector3.FORWARD.dot(Vector3(field.camera.global_basis.z.x,0,field.camera.global_basis.z.z).normalized()))
            var directions:Dictionary={"ui_left":maxf(-axis.x,0),"ui_right":maxf(axis.x,0),"ui_up":maxf(-axis.y,0),"ui_down":maxf(axis.y,0)}
            for action:String in directions:
                if well_entered or directions[action]<0.01:Input.action_release(action)
                else:Input.action_press(action,float(directions[action]))
            if not well_jumped and field.actors["1"].position.z< -0.68:
                Input.action_press("field_jump");well_jumped=true
            elif well_jumped:Input.action_release("field_jump")
        if not loop.field_view.field.dialogues.is_empty():loop.field_view.field.advance_dialogue()
        await process_frame
        var now:int=Time.get_ticks_usec()
        if well and now-last>30000:slow_frames.append({"ms":(now-last)/1000.0,"stage":stage,"tick":loop.state.world.get("_event_clock",0)})
        if battle and (loop.battle_request.is_empty() or loop.state.is_empty()):
            completed_battle=true
            break
        final_clock=int(loop.state.world._event_clock)
        if loop.runtime.clock_job_id<0:final_metrics=loop.runtime.diagnostics.duplicate(true)
        if final_clock>=30:
            if measured_start==0:measured_start=now
            else:
                samples.append((now-last)/1000.0)
                draw_calls+=Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME)
                cpu_physics+=Performance.get_monitor(Performance.TIME_PHYSICS_PROCESS)
                cpu_process+=Performance.get_monitor(Performance.TIME_PROCESS)
                gpu_render+=RenderingServer.viewport_get_measured_render_time_gpu(root.get_viewport_rid())
                cpu_render+=RenderingServer.viewport_get_measured_render_time_cpu(root.get_viewport_rid())
        last=now
    for action:String in ["ui_left","ui_right","ui_up","ui_down","ui_accept","field_jump"]:Input.action_release(action)
    if well:
        print("WELL_STAGES: ",{"entered":well_entered,"reward":loop.state.world.inventory.get("61"),"slow_frames":slow_frames})
        assert(well_entered and int(loop.state.world.inventory.get("61",0))==1,"Real-time well route did not enter, recover and award its item")
    print("EVENT_CPU_COUNTERS: ",final_metrics)
    assert(completed_battle or final_clock>=target_ticks,"Burning Lahan failed to advance the requested native ticks")
    assert(not samples.is_empty())
    samples.sort()
    var elapsed:float=(last-measured_start)/1000000.0
    print("LAHAN_WELL_BENCH: " if well else "LAHAN_VILLAGE_BENCH: " if village else "OPENING_BATTLE_BENCH: " if battle else "BURNING_LAHAN_BENCH: ",{"renderer":RenderingServer.get_current_rendering_method(),"display":DisplayServer.get_name(),"vsync":DisplayServer.window_get_vsync_mode(),"frame_cap":Engine.max_fps,"fps":samples.size()/elapsed,"median_ms":samples[samples.size()/2],"p95_ms":samples[mini(samples.size()-1,int(samples.size()*0.95))],"max_ms":samples[-1],"draw_calls":draw_calls/samples.size(),"ticks":final_clock,"completed_battle":completed_battle,"physics_ms":cpu_physics/samples.size()*1000,"process_ms":cpu_process/samples.size()*1000,"size":root.size,"msaa":root.msaa_3d,"scale":root.scaling_3d_scale,"render_gpu_ms":gpu_render/samples.size(),"render_cpu_ms":cpu_render/samples.size()})
    loop.paused=true
    await root.get_node("SceneManager").retire_rendered_node(current_scene)
    quit()
