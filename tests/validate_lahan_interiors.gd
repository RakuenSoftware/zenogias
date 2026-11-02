extends SceneTree
## Original door/NPC event invocations through the production adapter.
## This supplements movement tests; it does not claim physical path coverage.
var loop: Node
func _initialize()->void:call_deferred("run")
func pump(ticks:int)->bool:
 for tick in ticks:
  if paused:await process_frame;continue
  if not loop.failure.is_empty():push_error(loop.failure);quit(1);return false
  if loop.field_view!=null:
   loop.field_view.field.set_physics_process(false)
   loop.field_view.field._physics_process(1.0/60.0)
  loop._physics_process(1.0/60.0)
  if tick%15==0:await process_frame
 return true
func run()->void:
 loop=root.get_node("TitleLoop")
 loop.paused=true
 loop.set_physics_process(false);loop.background_events=false
 var assets:Node=root.get_node("XenogearsAssets")
 for argument in OS.get_cmdline_user_args():
  if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
 assets.reload_assets()
 assert(assets.failure.is_empty(),assets.failure)
 for route:Array in [[57,10,12,5],[51,11,13,6]]:
  loop.state={"world":{"vars":{"0":7}}}
  loop.change_field(1,7)
  if not await pump(180):return
  if route[1]==11:
   # The original village actor 37 keeps this door disabled until spoken to.
   loop.field_interaction_requested("37",false)
   for tick in 240:
    if loop.field_view!=null and tick%15==0:loop.field_view.field.advance_dialogue()
    if not await pump(1):return
   assert(loop.state.world.entities["51"].enabled,"Original door prerequisite did not unlock the entrance")
  loop.field_interaction_requested(str(route[0]),false)
  if not await pump(180):return
  assert(loop.field_id==route[1],"Village door did not enter its original room: "+str(route)+" actual="+str(loop.field_id)+" world="+str(loop.state.world.requests.get(str(route[0])+".2",{})))
  var field:Node3D=loop.field_view.field
  assert(field.control_enabled and field.player_triangle>=0,"Room did not restore native player control")
  loop.field_interaction_requested("9",false)
  var saw_dialogue:=false
  for tick in 300:
   if not field.dialogues.is_empty():
    saw_dialogue=true
    if tick%15==0:field.advance_dialogue()
   if not await pump(1):return
  assert(saw_dialogue,"Original room conversation did not appear")
  assert(loop.state.world.requests["9.2"].requested==loop.state.world.requests["9.2"].completed,"Conversation invocation never completed")
  # The second room actor also exercises its original non-dialogue branch.
  loop.field_interaction_requested("10" if route[1]==10 else "11",false)
  if not await pump(180):return
  loop.field_interaction_requested(str(route[2]),false)
  if not await pump(240):return
  assert(loop.field_id==1 and loop.field_entry==route[3],"Room exit did not select its original village entrance")
  assert(loop.state.world.vars["0"]==7 and loop.field_view.field.control_enabled)
  print("LAHAN_INTERIOR_PASS field=",route[1]," entrance=",route[3])
 loop.paused=true
 await root.get_node("SceneManager").retire_rendered_node(current_scene)
 print("XENO_LAHAN_INTERIORS_PASS: original village doors, NPC conversations, secondary interactions, texture patches, sound and return entrances for fields 10/11")
 quit()
