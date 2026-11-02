extends SceneTree
## Isolated original walking clip/root stream. This does not complete the fight.
const Field=preload("res://addons/wol_engine/runtime/world/field_scene.gd")
func _initialize()->void:call_deferred("run")
func run()->void:
    root.get_node("TitleLoop").paused=true
    var folder:=""
    var output:=""
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--content="):folder=argument.trim_prefix("--content=")
        if argument.begins_with("--output="):output=argument.trim_prefix("--output=")
    assert(not folder.is_empty())
    var assets:Node=root.get_node("XenogearsAssets")
    var records:Dictionary=JSON.parse_string(FileAccess.get_file_as_string(folder.path_join("assets.json")))
    assets.resolved_assets.clear()
    for key:String in records:assets.resolved_assets[key]=folder.path_join(records[key].file)
    var content:Dictionary=assets.field_content("battle.2.1")
    var field:=Field.new()
    root.add_child(field)
    current_scene=field
    field.set_physics_process(false)
    assert(field.load_field(content.document,content.textures)==OK)
    assert(field.present_command({"type":"camera.script","args":{"enabled":true}})==OK)
    assert(field.present_command({"type":"environment.ambient","args":{"color":[1,1,1]}})==OK)
    field.camera.set_frustum(224.0*0.05/512.0,Vector2(0,68.0*0.05/512.0),0.05,2000)
    for component in ["eye","target"]:
        var point:Array=content.document.camera[component]
        assert(field.present_command({"type":"camera.snap","args":{"component":component,"destination":{"x":point[0],"y":point[1],"z":point[2]}}})==OK)
    var rig:Dictionary=assets.rig_content("battle-weltall")
    assert(field.set_rig("0",rig.scene)==OK)
    var plan:Dictionary=rig.plans.pose_2_loop
    assert(plan.root_motion.deltas.size()==22 and plan.root_motion.ticks_per_sample==4)
    assert(field.present_command({"type":"actor.face","args":{"actor":"0","radians":0.0}})==OK)
    assert(field.present_command({"type":"rig.animation","args":{"actor":"0","clips":plan.clips,"loop":true,"root_motion":plan.root_motion}})==OK)
    var initial:Vector3=field.actors["0"].position
    var bones:Array=rig.scene.find_children("Bone*","Node3D",true,false)
    var poses:Array=[]
    for bone:Node3D in bones:poses.append(bone.quaternion)
    var changed:=false
    for tick in 176:
        field.advance_presentation()
        for index in bones.size():
            if not poses[index].is_equal_approx(bones[index].quaternion):changed=true
        if tick==0:assert(is_equal_approx(field.actors["0"].position.z-initial.z,0.17578125))
        if tick==87:assert(is_equal_approx(field.actors["0"].position.z-initial.z,13.7890625))
        if tick%2==0:await process_frame
    assert(changed,"Root movement must retain the original bone animation")
    assert(field.actors["0"].position.is_equal_approx(initial+Vector3(0,0,27.578125)),"Walking drifted across loop boundaries or applied scale twice")
    assert(field.present_command({"type":"rig.stop","args":{"actor":"0"}})==OK)
    var stopped:Vector3=field.actors["0"].position
    for tick in 4:field.advance_presentation()
    assert(field.actors["0"].position==stopped)
    if not output.is_empty() and DisplayServer.get_name()!="headless":
        await RenderingServer.frame_post_draw
        var picture:=root.get_texture().get_image()
        picture.convert(Image.FORMAT_RGBA8)
        if root.use_hdr_2d:picture.linear_to_srgb()
        var visible_pixels:=0
        for y in range(0,picture.get_height(),8):
            for x in range(0,picture.get_width(),8):
                if picture.get_pixel(x,y).get_luminance()>0.02:visible_pixels+=1
        assert(visible_pixels>100,"The arena and Gear must actually reach the rendered viewport")
        assert(picture.save_png(output)==OK)
    print("XENO_BATTLE_MOTION_PASS: original Weltall walk, cinematic clip cadence, two exact loops, 60 Hz root progression and interruption")
    await root.get_node("SceneManager").retire_rendered_node(field)
    quit()
