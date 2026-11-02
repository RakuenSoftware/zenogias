extends SceneTree
## Actual input/presentation pump: reveal first, then advance without a fixed
## reading hold. Original paragraph order and the Field2 handoff remain intact.
func _initialize()->void:call_deferred("run")
func run()->void:
    var loop:Node=root.get_node("TitleLoop")
    loop.paused=true
    loop.set_physics_process(false);loop.background_events=false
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
    var last_closed:=-1
    for tick in 6000:
        assert(loop.failure.is_empty(),loop.failure)
        if loop.field_id==2:
            assert(seen.size()==5,"Prologue did not traverse five narration sections")
            assert(int(loop.field_world.vars["0"])==3)
            print("XENO_PROLOGUE_PASS: confirm reveals text, second confirm advances within two ticks, five narration sections and original Field2 handoff")
            await root.get_node("SceneManager").retire_rendered_node(current_scene)
            quit();return
        if field.dialogues.has("12"):
            var dialogue:Dictionary=field.dialogues["12"]
            assert(dialogue.panel.get_theme_stylebox("panel") is StyleBoxEmpty,"Prologue narration must retain its explicit frameless flag")
            var key:int=dialogue.panel.get_instance_id()
            if not seen.has(key):
                if last_closed>=0:assert(tick-last_closed<=2,"Narration retained its fixed reading timer after confirmation")
                seen[key]=true
            field.advance_dialogue()
            assert(field.dialogues.has("12") and dialogue.label.visible_characters==dialogue.label.text.length(),"First confirm must reveal the current page")
            var last_page:bool=int(dialogue.page)+1==dialogue.pages.size()
            field.advance_dialogue()
            if last_page:
                assert(not field.dialogues.has("12"),"Second confirm did not retire fully visible narration")
                last_closed=tick
        elif not field.dialogues.is_empty():field.advance_dialogue()
        loop._physics_process(1.0/60.0)
        if tick%20==0:await process_frame
    push_error("Prologue did not reach Field2; sections="+str(seen.size()))
    quit(1)
