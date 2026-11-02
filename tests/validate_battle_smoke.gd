extends SceneTree
## Freeze the camera and arena; cloud pixels must change without moving meshes.
const Field=preload("res://addons/wol_engine/runtime/world/field_scene.gd")
func _initialize()->void:call_deferred("run")
func run()->void:
 root.get_node("TitleLoop").paused=true
 root.get_node("TitleLoop").set_physics_process(false)
 var assets:Node=root.get_node("XenogearsAssets")
 var output:=""
 for argument in OS.get_cmdline_user_args():
  if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
  if argument.begins_with("--output="):output=argument.trim_prefix("--output=")
 assets.reload_assets()
 assert(assets.failure.is_empty(),assets.failure)
 var content:Dictionary=assets.field_content("battle.2.1")
 var field:=Field.new()
 root.add_child(field)
 current_scene=field
 field.set_physics_process(false)
 assert(field.load_field(content.document,content.textures)==OK)
 assert(field.material_animations.size()==3,"Smoke was imported as stationary material")
 field.present_command({"type":"camera.script","args":{"enabled":true}})
 field.camera.set_frustum(224.0*0.05/512.0,Vector2(0,68.0*0.05/512.0),0.05,2000)
 for component in ["eye","target"]:
  var point:Array=content.document.camera[component]
  assert(field.present_command({"type":"camera.snap","args":{"component":component,"destination":{"x":point[0],"y":point[1],"z":point[2]}}})==OK)
 var eye:Vector3=field.camera_eye
 field.advance_presentation()
 var first:PackedByteArray
 var changed:=false
 for sample in 5:
  if sample>0:
   for tick in 8:field.advance_presentation()
  assert(field.camera_eye==eye,"Smoke check must not rely on camera movement")
  for animation:Dictionary in field.material_animations:
   assert(animation.material.transparency==BaseMaterial3D.TRANSPARENCY_ALPHA and animation.material.blend_mode==BaseMaterial3D.BLEND_MODE_ADD)
  if DisplayServer.get_name()!="headless":
   await process_frame
   await RenderingServer.frame_post_draw
   var picture:=root.get_texture().get_image()
   var pixels:PackedByteArray=picture.get_data()
   if sample==0:first=pixels
   elif sample<4:changed=changed or pixels!=first
   else:assert(pixels==first,"Cloud loop failed to return to its original frame")
   if not output.is_empty():
    DirAccess.make_dir_recursive_absolute(output)
    assert(picture.save_png(output.path_join("smoke-"+str(sample)+".png"))==OK)
 if DisplayServer.get_name()!="headless":assert(changed,"Cloud texture changed metadata but remained visibly static")
 print("XENO_BATTLE_SMOKE_PASS: three additive cloud materials animate and loop; fixed-camera rendered pixels change")
 await root.get_node("SceneManager").retire_rendered_node(field)
 quit()
