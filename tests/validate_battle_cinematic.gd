extends SceneTree
## Replay the actual compiled opening with real native presentation receipts.
## Only player dialogue input is automated. Missing effects fail this check.
const Field=preload("res://addons/wol_engine/runtime/world/field_scene.gd")
const Events=preload("res://addons/wol_engine/runtime/events/world_event_runtime.gd")
func _initialize()->void:call_deferred("run")
func run()->void:
    var loop:Node=root.get_node("TitleLoop")
    loop.paused=true
    loop.set_physics_process(false);loop.background_events=false
    var folder:=""
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--content="):folder=argument.trim_prefix("--content=")
    assert(not folder.is_empty())
    var assets:Node=root.get_node("XenogearsAssets")
    var records:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(folder.path_join("assets.json")))
    assets.resolved_assets.clear()
    assets.asset_metadata=records
    for key:String in records:assets.resolved_assets[key]=folder.path_join(records[key].file)
    var program:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(folder.path_join("cinematic.json")))
    var content:Dictionary=assets.field_content("battle.2.1")
    if not content.document.has("effect_actors"):content.document.objects.append_array(program.get("effect_actors",[]))
    var field:=Field.new()
    root.add_child(field)
    current_scene=field
    field.set_physics_process(false)
    assert(field.load_field(content.document,content.textures)==OK)
    field.dialogue_font=assets.font_asset("dialogue")
    assert(field.present_command({"type":"camera.script","args":{"enabled":true}})==OK)
    for combatant:Dictionary in content.document.combatants:
        var actor:=str(int(combatant.id))
        var rig:Dictionary=assets.rig_content(combatant.rig)
        assert(field.set_rig(actor,rig.scene)==OK)
        assert(field.present_command({"type":"rig.animation","args":{"actor":actor,"clips":rig.plans["0"].clips,"loop":true}})==OK)
        assert(field.present_command({"type":"actor.face","args":{"actor":actor,"radians":0.0 if actor=="0" else PI}})==OK)
    for particle:Dictionary in program.get("effect_actors",[]):
        var actor:=str(int(particle.id))
        var sprite:Dictionary=assets.character_content(particle.effect_asset)
        assert(not sprite.is_empty() and field.set_character(actor,sprite.definition,sprite.images)==OK)
        assert(field.present_command({"type":"actor.visible","args":{"actor":actor,"visible":false}})==OK)
    var completed:Array=[]
    field.command_completed.connect(func(id:String,facts:Dictionary):completed.append({"id":id,"facts":facts}))
    var runtime=Events.new(program.catalog,program.actions,{},6,program.configuration)
    assert(runtime.errors.is_empty(),str(runtime.errors))
    var result:Dictionary=runtime.dispatch(runtime.initial_state(program.world),"battle.enter")
    assert(result.ok,str(result.get("error","")))
    var state:Dictionary=result.state
    var presented:Dictionary={}
    var dialogues:=0
    for tick in 12000:
        for command:Dictionary in state.outbox.duplicate(true):
            if command.type=="wait" or presented.has(command.id):continue
            presented[command.id]=true
            if command.type=="battle.script_return":
                assert(dialogues==6 and state.world.battle_result.result=="success")
                print("XENO_BATTLE_CINEMATIC_PASS: all original dialogue, native Gear actions, timed effects, camera choreography and script return")
                await root.get_node("SceneManager").retire_rendered_node(field)
                quit();return
            elif command.type.begins_with("sound.") or command.type.begins_with("music."):
                var native:Dictionary=command.duplicate(true)
                if command.type in ["sound.play","music.play"]:
                    var family:="sound" if command.type=="sound.play" else "music"
                    var stream=assets.audio_asset(family,command.args.asset)
                    assert(stream!=null,"Missing real battle audio: "+str(command.args.asset))
                    native.args.stream=stream
                    native.args.loop=stream.loop
                    native.args.key=family+"/"+str(command.args.asset)
                assert(loop.audio.present_command(native)==OK)
            else:
                if command.type=="dialogue.open":dialogues+=1
                var error:Error=field.present_command(command)
                if error!=OK:
                    push_error("At tick "+str(tick)+" native presentation rejected "+str(command)+": "+error_string(error))
                    quit(1);return
            if not command.await:
                result=runtime.complete_command(state,command.id)
                assert(result.ok,str(result.get("error","")))
                state=result.state
        field.advance_presentation()
        loop.audio.advance_presentation()
        if tick%3==0 and not field.dialogues.is_empty():field.advance_dialogue()
        var operations:Array=[]
        for receipt:Dictionary in completed:operations.append({"complete":receipt.id,"facts":receipt.facts})
        completed.clear()
        var positions:Dictionary={}
        for actor:String in program.world.gear_positions:
            var point:Vector3=field.actors[actor].position
            positions[actor]={"x":point.x,"y":point.y,"z":point.z}
        operations.append({"action":"battle.tick","facts":{"positions":positions}})
        result=runtime.advance_ticks(state,1,operations)
        if not result.ok:
            push_error("Battle tick "+str(tick)+": "+str(result.get("error","")))
            quit(1);return
        state=result.state
        if tick==1800:
            var diagnostic:=FileAccess.open(folder.path_join("cinematic-diagnostic.json"),FileAccess.WRITE)
            diagnostic.store_string(JSON.stringify({"state":state,"rig_sequences":field.rig_sequences,"rig_barriers":field.rig_barriers,"distance_barriers":field.distance_barriers}))
            diagnostic.close()
        if tick%120==0:
            print("BATTLE_CLOCK ",tick," dialogues=",dialogues," gear=",state.world.rig_resources["0"].owner)
            await process_frame
    push_error("The opening cinematic stalled before its real script return")
    quit(1)
