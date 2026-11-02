extends SceneTree
## Actual presentation and input pump: narration stays visible until source
## timing opens its input gate; one confirm advances each section.
func _initialize()->void:call_deferred("run")
func run()->void:
    var loop:Node=root.get_node("TitleLoop")
    loop.paused=true
    loop.set_physics_process(false)
    var assets:Node=root.get_node("XenogearsAssets")
    assets.root_path="res://.cache/native-intro/"
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
    assets.reload_assets()
    assert(assets.failure.is_empty(),assets.failure)
    loop.state={"world":{"vars":{"0":0}}}
    loop.change_field(4)
    for frame in 4:await process_frame
    assert(is_instance_valid(loop.field_view))
    var field:Node3D=loop.field_view.field
    field.set_physics_process(false)
    var seen:Dictionary={}
    var gates:=0
    var previous_prompt:=false
    for tick in 6000:
        assert(loop.failure.is_empty(),loop.failure)
        if loop.field_id==2:
            assert(gates==5 and seen.size()==5,"Prologue did not traverse five narration sections")
            assert(int(loop.field_world.vars["0"])==3)
            print("XENO_PROLOGUE_PASS: native narration, no premature blank panels, five authored input gates, single-press transitions and Field2 handoff")
            await root.get_node("SceneManager").retire_rendered_node(current_scene)
            quit();return
        if field.dialogues.has("12"):
            var dialogue:Dictionary=field.dialogues["12"]
            var key:String=dialogue.label.text.sha256_text()
            if not seen.has(key):
                seen[key]=true
                field.advance_dialogue()
                field.advance_dialogue()
                assert(field.dialogues.has("12"),"An early confirm removed timed narration")
        var prompt:bool=field.input_prompt!=null and field.input_prompt.visible
        if prompt and not previous_prompt:
            assert(field.dialogues.has("12"),"Continuation prompt appeared over a prematurely blank scene")
            gates+=1
            Input.action_press("ui_accept")
            field.advance_dialogue()
        else:Input.action_release("ui_accept")
        previous_prompt=prompt
        loop._physics_process(1.0/60.0)
        if tick%20==0:await process_frame
    push_error("Prologue did not reach Field2; gates="+str(gates))
    quit(1)
