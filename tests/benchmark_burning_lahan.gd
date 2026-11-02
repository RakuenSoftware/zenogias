extends SceneTree
## Diagnostic benchmark of the real Field2 pump before the battle boundary.
## Reports observed timing; never substitutes synthetic presentation acks.
func _initialize()->void:call_deferred("run")
func run()->void:
    var target_ticks:=180
    var battle:=false
    var village:=false
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--ticks="):target_ticks=int(argument.trim_prefix("--ticks="))
        if argument=="--battle":battle=true
        if argument=="--village":village=true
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
    Input.action_press("ui_right" if village else "ui_accept")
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
    while int(loop.state.get("world",{}).get("_event_clock",0))<target_ticks and Time.get_ticks_usec()<deadline:
        assert(loop.failure.is_empty(),loop.failure)
        if not loop.field_view.field.dialogues.is_empty():loop.field_view.field.advance_dialogue()
        await process_frame
        var now:int=Time.get_ticks_usec()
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
    Input.action_release("ui_right" if village else "ui_accept")
    print("EVENT_CPU_COUNTERS: ",final_metrics)
    assert(completed_battle or final_clock>=target_ticks,"Burning Lahan failed to advance the requested native ticks")
    assert(not samples.is_empty())
    samples.sort()
    var elapsed:float=(last-measured_start)/1000000.0
    print("LAHAN_VILLAGE_BENCH: " if village else "OPENING_BATTLE_BENCH: " if battle else "BURNING_LAHAN_BENCH: ",{"renderer":RenderingServer.get_current_rendering_method(),"display":DisplayServer.get_name(),"vsync":DisplayServer.window_get_vsync_mode(),"frame_cap":Engine.max_fps,"fps":samples.size()/elapsed,"median_ms":samples[samples.size()/2],"p95_ms":samples[mini(samples.size()-1,int(samples.size()*0.95))],"draw_calls":draw_calls/samples.size(),"ticks":final_clock,"completed_battle":completed_battle,"physics_ms":cpu_physics/samples.size()*1000,"process_ms":cpu_process/samples.size()*1000,"size":root.size,"msaa":root.msaa_3d,"scale":root.scaling_3d_scale,"render_gpu_ms":gpu_render/samples.size(),"render_cpu_ms":cpu_render/samples.size()})
    loop.paused=true
    await root.get_node("SceneManager").retire_rendered_node(current_scene)
    quit()
