extends SceneTree
## Real installed cloud emitters must rise, expand and fade with a fixed camera.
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
 var viewport:=SubViewport.new()
 viewport.size=Vector2i(1280,720)
 viewport.own_world_3d=true
 viewport.render_target_update_mode=SubViewport.UPDATE_ALWAYS
 root.add_child(viewport)
 var field:=Field.new()
 viewport.add_child(field)
 field.set_physics_process(false)
 assert(field.load_field(content.document,content.textures)==OK)
 for name:String in content.document.particle_shapes:
  var shape:Dictionary=content.document.particle_shapes[name].duplicate(true)
  shape.texture=content.textures[shape.texture]
  field.particle_shapes[name]=shape
 var emitters:Array=content.document.ambient_particles
 assert(not emitters.is_empty(),"The installed arena has no smoke emitters")
 for emitter:Dictionary in emitters:
  assert(field.present_command({"type":"particles.reset","args":{"actor":emitter.actor,"attachment":emitter.actor}})==OK)
  assert(field.present_command({"type":"particles.bank","args":{"bank":0,"count":emitter.count,"values":[emitter.delay,emitter.emission_ticks]}})==OK)
  assert(field.present_command({"type":"particles.parameters","args":emitter})==OK)
  assert(field.present_command({"type":"particles.start","args":{"actor":emitter.actor}})==OK)
 field.present_command({"type":"environment.ambient","args":{"color":[1,1,1]}})
 field.present_command({"type":"camera.script","args":{"enabled":true}})
 field.camera.set_frustum(224.0*0.05/512.0,Vector2(0,68.0*0.05/512.0),0.05,2000)
 for component:String in ["eye","target"]:
  var point:Array=content.document.camera[component]
  assert(field.present_command({"type":"camera.snap","args":{"component":component,"destination":{"x":point[0],"y":point[1],"z":point[2]}}})==OK)
 field.advance_presentation()
 assert(field.particle_effects.size()==emitters.size())
 var effect:Dictionary=field.particle_effects[0]
 assert(int(effect.particles[-1].age)>100,"Cloud prewarming left every puff at its origin")
 var puff:Dictionary=effect.particles[0]
 var start:Vector3=puff.sprite.position
 var scale:Vector3=puff.sprite.scale
 var opacity:float=puff.sprite.modulate.a
 var camera:Vector3=field.camera_eye
 var previous:PackedByteArray
 for sample in 33:
  if sample>0:field.advance_presentation()
  assert(field.camera_eye==camera)
  if DisplayServer.get_name()!="headless":
   await process_frame
   await RenderingServer.frame_post_draw
   var picture:=viewport.get_texture().get_image()
   var pixels:PackedByteArray=picture.get_data()
   if sample>0:assert(pixels!=previous,"Smoke stayed visually static with a fixed camera")
   previous=pixels
   if not output.is_empty() and sample%8==0:
    DirAccess.make_dir_recursive_absolute(output)
    assert(picture.save_png(output.path_join("smoke-"+str(sample)+".png"))==OK)
 assert(puff.sprite.position.y>start.y,"Smoke did not rise")
 assert(puff.sprite.scale.x>scale.x and puff.sprite.scale.y>scale.y,"Smoke did not expand")
 assert(puff.sprite.modulate.a>opacity,"Smoke did not fade in")
 for tick in 100:field.advance_presentation()
 assert(puff.sprite.modulate.a<0.7,"Smoke did not fade out before recycling")
 for tick in 100:field.advance_presentation()
 assert(puff.live and puff.sprite.visible,"Continuous smoke stopped after its first lifetime")
 print("XENO_BATTLE_SMOKE_PASS: native puffs prewarm, rise, expand, fade and recycle; fixed-camera pixels change every presentation tick")
 await root.get_node("SceneManager").retire_rendered_node(field)
 quit()
