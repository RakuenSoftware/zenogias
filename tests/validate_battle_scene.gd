extends SceneTree
## Load the arena through the game's real asset resolver and shared renderer.
## This verifies native geometry/rig/terrain binding, not completed battle play.
const Field=preload("res://addons/wol_engine/runtime/world/field_scene.gd")
func _initialize()->void:call_deferred("run")
func run()->void:
    root.get_node("TitleLoop").paused=true
    root.get_node("TitleLoop").set_physics_process(false)
    var folder:=""
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--content="):folder=argument.trim_prefix("--content=")
    assert(not folder.is_empty())
    var assets:Node=root.get_node("XenogearsAssets")
    var records:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(folder.path_join("assets.json")))
    assets.resolved_assets.clear()
    for key:String in records:assets.resolved_assets[key]=folder.path_join(records[key].file)
    var content:Dictionary=assets.field_content("battle.2.1")
    assert(not content.is_empty())
    var field:=Field.new()
    root.add_child(field)
    current_scene=field
    field.set_physics_process(false)
    assert(field.load_field(content.document,content.textures)==OK)
    assert(field.walkmesh_layers.size()==1 and field.walkmesh_layers[0].triangles.size()==37)
    for combatant:Dictionary in content.document.combatants:
        var id:String=str(int(combatant.id))
        var rig:Dictionary=assets.rig_content(combatant.rig)
        assert(not rig.is_empty() and field.set_rig(id,rig.scene)==OK)
        assert(field.present_command({"type":"rig.animation","args":{"actor":id,"clips":rig.plans["0"].clips,"loop":true}})==OK)
        var original:Vector3=field.actors[id].position
        field.actors[id].position.y=5
        assert(field.present_command({"type":"actor.ground","args":{"actor":id}})==OK)
        assert(field.actors[id].position.is_equal_approx(original),"Gear placement missed the original battle terrain")
    for tick in 120:field.advance_presentation()
    assert(field.rigs.size()==6)
    print("XENO_BATTLE_SCENE_PASS: real asset resolver, native arena and six Gear rigs, authored terrain and ground placement")
    await root.get_node("SceneManager").retire_rendered_node(field)
    quit()
