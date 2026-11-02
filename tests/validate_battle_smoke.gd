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
 var viewport:=SubViewport.new()
 viewport.size=Vector2i(1280,720)
 viewport.own_world_3d=true
 viewport.render_target_update_mode=SubViewport.UPDATE_ALWAYS
 root.add_child(viewport)
 viewport.add_child(field)
 field.physics_interpolation_mode=Node.PHYSICS_INTERPOLATION_MODE_OFF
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
 var previous:PackedByteArray
 for sample in 33:
  if sample>0:
   field.advance_presentation()
  assert(field.camera_eye==eye,"Smoke check must not rely on camera movement")
  for animation:Dictionary in field.material_animations:
   assert(animation.material.transparency==BaseMaterial3D.TRANSPARENCY_ALPHA and animation.material.blend_mode==BaseMaterial3D.BLEND_MODE_ADD)
  if DisplayServer.get_name()!="headless":
   await process_frame
   await RenderingServer.frame_post_draw
   var picture:=viewport.get_texture().get_image()
   var pixels:PackedByteArray=picture.get_data()
   if sample==0:first=pixels
   elif sample<32:
    assert(pixels!=previous,"Cloud presentation remained static inside its eight-tick keyframe period")
    changed=true
   else:assert(pixels==first,"Cloud loop failed to return to its original frame")
   previous=pixels
   if not output.is_empty() and sample%8==0:
    DirAccess.make_dir_recursive_absolute(output)
    assert(picture.save_png(output.path_join("smoke-"+str(sample)+".png"))==OK)
 if DisplayServer.get_name()!="headless":assert(changed,"Cloud texture changed metadata but remained visibly static")
 # Keep the real panorama while isolating one column. Its transparent pass
 # previously painted black across smoke at different camera angles.
 for id:String in field.actors:field.actors[id].visible=false
 var column:Node3D=field.actors["101"]
 column.position=Vector3.ZERO
 field.camera.set_perspective(40,0.05,2000)
 if DisplayServer.get_name()!="headless":
  for angle in 12:
   var heading:float=angle*TAU/12.0
   var angle_eye:=Vector3(sin(heading)*28,18,cos(heading)*28)
   field.present_command({"type":"camera.snap","args":{"component":"eye","destination":{"x":angle_eye.x,"y":angle_eye.y,"z":angle_eye.z}}})
   field.present_command({"type":"camera.snap","args":{"component":"target","destination":{"x":0,"y":7,"z":0}}})
   column.visible=false
   field.advance_presentation()
   await process_frame
   await RenderingServer.frame_post_draw
   var baseline_image:=viewport.get_texture().get_image()
   baseline_image.convert(Image.FORMAT_RGBA8)
   var baseline:PackedByteArray=baseline_image.get_data()
   column.visible=true
   await process_frame
   await RenderingServer.frame_post_draw
   var image:=viewport.get_texture().get_image()
   image.convert(Image.FORMAT_RGBA8)
   var pixels:PackedByteArray=image.get_data()
   var upper:=0
   var lower:=0
   for pixel in image.get_width()*image.get_height():
    var changed_pixel:=false
    for channel in 3:
     if absi(int(pixels[pixel*4+channel])-int(baseline[pixel*4+channel]))>2:changed_pixel=true;break
    if changed_pixel:
     if pixel<image.get_width()*image.get_height()/2:upper+=1
     else:lower+=1
   assert(upper>20 and lower>20,"Panorama clipped the smoke column at camera sector "+str(angle))
   if not output.is_empty():assert(image.save_png(output.path_join("smoke-angle-"+str(angle)+".png"))==OK)
 print("XENO_BATTLE_SMOKE_PASS: three additive cloud materials animate and loop; both halves survive twelve camera angles behind the panorama")
 await root.get_node("SceneManager").retire_rendered_node(field)
 quit()
