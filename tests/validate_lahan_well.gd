extends SceneTree
## Enter the well by ordinary movement/jumping and execute its retail routines.
func _initialize()->void:call_deferred("run")
func run()->void:
 var loop:Node=root.get_node("TitleLoop")
 loop.paused=true;loop.set_physics_process(false);loop.background_events=false
 var assets:Node=root.get_node("XenogearsAssets")
 for argument in OS.get_cmdline_user_args():
  if argument=="--background":loop.background_events=true
  if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
 assets.reload_assets();assert(assets.failure.is_empty(),assets.failure)
 loop.state={"world":{"vars":{"0":7}}};loop.change_field(1,7)
 for tick in 160:
  loop._physics_process(1.0/30.0)
  while loop.runtime!=null and loop.runtime.clock_job_id>=0 and loop.failure.is_empty():
   await process_frame
   loop._physics_process(0)
  if is_instance_valid(loop.field_view):loop.field_view.field.set_physics_process(false)
  if tick%10==0:await process_frame
 var field:Node=loop.field_view.field
 assert(field.actor_bounds['14'].shape=='box')
 assert(is_equal_approx(field.actors['14'].position.y,field.surface_position(field.actors['14'].position).position.y),'Well trigger must initialize at the authored floor')
 var approach:Dictionary=field.surface_position(Vector3(-1.1,0,-0.5))
 # The same approach cannot cross the rim without jumping.
 field.actors['1'].position=approach.position;field.player_triangle=approach.triangle
 for tick in 50:field.move_actor(Vector3.FORWARD,1.0/30.0)
 assert(field.actors['1'].position.z>-1.0 and field.control_enabled,'Walking must not climb the jump-only rim')
 # NPCs use their own material class on the very same movement path.
 var npc:="24"
 var original:Vector3=field.actors[npc].position
 field.actors[npc].position=approach.position
 field.actor_steering.erase(npc)
 for tick in 50:field.move_actor(Vector3.FORWARD,1.0/30.0,npc)
 assert(field.actors[npc].position.z>-1.0,'Wandering villagers must not enter the well')
 field.actors[npc].position=original;field.actor_steering.erase(npc)
 # The bucket beside the well has a buffered native walkmesh edge.
 # Approaching at all supported update rates must stop before its solid body.
 var rock_start:Dictionary=field.surface_position(Vector3(0.2,-0.375,-1.47))
 for rate:int in [30,60,120,240]:
  field.actors['1'].position=rock_start.position;field.player_triangle=rock_start.triangle
  for tick in rate:field.move_actor(Vector3.LEFT,1.0/rate)
  assert(field.actors['1'].position.x> -0.12,'Fei crossed the bucket margin beside the well at '+str(rate)+' Hz')
 # The large boulder south of the well has a jump-only sloped shell.
 # Check approaches around its whole perimeter, not only the well-facing side.
 var rock_centre:=Vector3(0,-1.359375,6.75)
 for rate:int in [30,60,120,240]:
  for side in 8:
   var ray:=Vector3(sin(side*PI/4),0,cos(side*PI/4))
   var start:Dictionary=field.surface_position(rock_centre+ray*3.0)
   assert(start.ok)
   field.actors['1'].position=start.position;field.player_triangle=start.triangle
   for tick in rate:field.move_actor(-ray,1.0/rate)
   var point:Vector3=field.actors['1'].position
   assert(Vector2(point.x,point.z-6.75).length()>1.8,'Fei walked into the boulder beside the well')
   assert(not field.walk_layer.triangles[field.player_triangle].jump_uphill,'Walking entered the boulder shell at '+str(rate)+' Hz / side '+str(side))
 for actor:String in field.actor_physics:
  assert(field.actor_physics[actor].get('walkmesh',true),'Source no-push flags must not let villagers bypass fences')
 var reward_ids:Array=['61','2','602']
 var all_rewards:=false
 var repeat_after_rewards:=false
 for visit in 12:
  field.actors['1'].position=approach.position;field.player_triangle=approach.triangle
  var entered:=false
  var saw_dialogue:=false
  var completed:=false
  for tick in 700:
   assert(loop.failure.is_empty(),loop.failure)
   if field.control_enabled and not entered:field.move_actor(Vector3.FORWARD,1.0/30.0,'',tick==12)
   field._physics_process(0)
   loop._physics_process(1.0/30.0)
   while loop.runtime!=null and loop.runtime.clock_job_id>=0 and loop.failure.is_empty():
    await process_frame
    loop._physics_process(0)
   entered=entered or not field.control_enabled
   if not field.dialogues.is_empty():saw_dialogue=true;field.advance_dialogue()
   var request:Dictionary=loop.state.world.requests['14.3']
   if entered and field.control_enabled and int(request.completed)==int(request.requested):completed=true;break
   if tick%10==0:await process_frame
  assert(entered and completed and saw_dialogue,'The well must play and finish its recovery/dialogue/reward script on visit '+str(visit))
  assert(field.actors['1'].visible and field.player_jump.is_empty())
  assert(field.actors['1'].position.z<-4.0,'Recovery must return Fei outside the well')
  var flags:int=int(loop.state.world.vars['712'])&448
  for index in 3:
   assert(int(loop.state.world.inventory.get(reward_ids[index],0))==(1 if flags&(64<<index) else 0),'Well reward must match its one-time flag: '+reward_ids[index])
  print('WELL_VISIT ',visit+1,' flags=',flags)
  if all_rewards:repeat_after_rewards=true;break
  all_rewards=flags==448
 assert(all_rewards and repeat_after_rewards,'All three rewards and the exhausted-well dialogue must be reachable')
 print('XENO_LAHAN_WELL_PASS: jump-only rim, blocked NPC approach, repeated physical entries, three one-time rewards, repeat dialogue and recovery')
 loop.paused=true
 await root.get_node('SceneManager').retire_rendered_node(current_scene)
 quit()
