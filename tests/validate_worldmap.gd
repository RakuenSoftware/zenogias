extends SceneTree
## Installed source terrain, walking restrictions and the native town return.
func _initialize()->void:call_deferred("run")
func run()->void:
 var loop:Node=root.get_node("TitleLoop")
 loop.paused=true
 loop.set_physics_process(false)
 loop.background_events=false
 var assets:Node=root.get_node("XenogearsAssets")
 for argument in OS.get_cmdline_user_args():
  if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
 assets.reload_assets()
 assert(assets.failure.is_empty(),assets.failure)
 loop.state={"world":{"vars":{"0":7},"party":[0],"inventory":{"61":1},"gold":123}}
 loop.change_field(1,8)
 for tick in 100:
  if is_instance_valid(loop.field_view):loop.field_view.field.set_physics_process(false)
  loop._physics_process(1.0/30.0)
  assert(loop.failure.is_empty(),loop.failure)
  if tick%10==0:await process_frame
 assert(is_instance_valid(loop.field_view) and loop.field_id==1)
 # Stage beyond the source eastern boundary and outside the camera. The
 # original actor-50 flow, including its in-view query, owns the handoff.
 var village:Node=loop.field_view.field
 village.actors["1"].position=Vector3(31,-0.375,0)
 village.present_command({"type":"camera.script","args":{"enabled":true}})
 village.present_command({"type":"camera.snap","args":{"component":"eye","destination":{"x":0,"y":15,"z":14}}})
 village.present_command({"type":"camera.snap","args":{"component":"target","destination":{"x":0,"y":0,"z":0}}})
 village.advance_presentation()
 for tick in 500:
  if is_instance_valid(loop.field_view):
   loop.field_view.field.set_physics_process(false)
  loop._physics_process(1.0/30.0)
  assert(loop.failure.is_empty(),loop.failure)
  if loop.field_id==1024 and is_instance_valid(loop.field_view) and not loop.paused:break
  if tick%10==0:await process_frame
 assert(is_instance_valid(loop.field_view) and loop.field_id==1024,"The authored Lahan exit did not enter the world map")
 var field:Node=loop.field_view.field
 assert(field.control_enabled and field.player_id=="1")
 assert(int(loop.state.world.inventory["61"])==1 and int(loop.state.world.gold)==123,"World map discarded campaign state")
 var start:Vector3=field.actors["1"].position
 for tick in 10:field.move_actor(Vector3.RIGHT,1.0/30.0)
 assert(field.actors["1"].position.x>start.x+0.5,"Source world-map spawn cannot move")
 for tick in 10:field.move_actor(Vector3.LEFT,1.0/30.0)
 # The original town region lies immediately north of the authored spawn.
 for tick in 55:
  field.move_actor(Vector3.BACK,1.0/30.0)
  loop._physics_process(1.0/30.0)
  assert(loop.failure.is_empty(),loop.failure)
  if tick%10==0:await process_frame
 assert(field.input_prompt!=null and field.input_prompt.visible,"Walking into Lahan did not show its entry prompt")
 assert(field.input_prompt.text=="Lahan")
 Input.action_press("ui_accept")
 for tick in 200:
  loop._physics_process(1.0/30.0)
  assert(loop.failure.is_empty(),loop.failure)
  if loop.field_id==1 and is_instance_valid(loop.field_view):
   loop.field_view.field.set_physics_process(false)
   if not loop.paused:break
  if tick%10==0:await process_frame
 Input.action_release("ui_accept")
 assert(loop.field_id==1 and loop.field_entry==9 and is_instance_valid(loop.field_view),"World-map confirmation did not enter the original Lahan doorway")
 assert(int(loop.state.world.inventory["61"])==1 and int(loop.state.world.gold)==123)
 print("XENO_WORLDMAP_PASS: authored Lahan exit, source spawn walks, Lahan prompt confirms entry 9, inventory and gold survive")
 loop.paused=true
 await root.get_node("SceneManager").retire_rendered_node(current_scene)
 quit()
