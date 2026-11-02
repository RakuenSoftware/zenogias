extends SceneTree
## Run the real painting wake-up controller. Its captured camera coordinates
## must remain in event state; rotating around zero caused visible camera snaps.
func _initialize()->void:call_deferred("run")
func run()->void:
 var loop:Node=root.get_node("TitleLoop")
 loop.paused=true
 loop.set_physics_process(false);loop.background_events=false
 var assets:Node=root.get_node("XenogearsAssets")
 var output:=""
 for argument in OS.get_cmdline_user_args():
  if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
  if argument.begins_with("--output="):output=argument.trim_prefix("--output=")
 assets.reload_assets()
 assert(assets.failure.is_empty(),assets.failure)
 loop.state={"world":{"vars":{"0":3}}}
 loop.change_field(14)
 for frame in 10:await process_frame
 var field:Node3D=loop.field_view.field
 field.set_physics_process(false)
 Input.action_press("ui_accept")
 var previous:Vector3=-field.camera.basis.z
 var stable:Vector3
 var maximum_turn:=0.0
 for tick in 1000:
  if paused or loop.paused:await process_frame;continue
  loop._physics_process(1.0/loop.scene_tick_hz)
  field._physics_process(1.0/loop.scene_tick_hz)
  assert(loop.failure.is_empty(),loop.failure)
  var forward:Vector3=-field.camera.basis.z
  if tick>10:
   var turn:float=rad_to_deg(previous.angle_to(forward))
   maximum_turn=maxf(maximum_turn,turn)
   assert(turn<10,"Painting camera snapped between captures: "+str(turn)+" degrees at tick "+str(tick))
  if tick==50:assert(not field.actors["1"].get_node("Sprite").visible,"Fei must stay out of the painting close-up until the camera pulls back")
  if tick==300:assert(field.actors["1"].get_node("Sprite").visible,"The pullback failed to reveal Fei")
  previous=forward
  if tick==900:stable=field.camera_eye
  if tick>900:assert(field.camera_eye.is_equal_approx(stable),"Idle painting-room camera kept drifting")
  if not field.dialogues.is_empty() and tick%10==0:field.advance_dialogue()
  if tick in [50,300,500,800] and not output.is_empty() and DisplayServer.get_name()!="headless":
   await RenderingServer.frame_post_draw
   DirAccess.make_dir_recursive_absolute(output)
   assert(root.get_texture().get_image().save_png(output.path_join("painting-"+str(tick)+".png"))==OK)
  if tick%5==0:await process_frame
 Input.action_release("ui_accept")
 assert(field.control_enabled and loop.state.world.party.size()==1)
 assert(not Vector3(loop.state.world.presentation.camera.target.start.x,loop.state.world.presentation.camera.target.start.y,loop.state.world.presentation.camera.target.start.z).is_zero_approx(),"Camera capture never reached the native event state")
 print("XENO_PAINTING_CAMERA_PASS: live capture facts, smooth painting pullback, bounded orbit turns, stable player follow; max degrees per tick=",maximum_turn)
 loop.paused=true
 await root.get_node("SceneManager").retire_rendered_node(current_scene)
 quit()
