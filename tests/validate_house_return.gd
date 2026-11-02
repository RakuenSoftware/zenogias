extends SceneTree
## Walk the real stairs in both directions at the post-opening story state.
var loop:Node
func _initialize()->void:call_deferred("run")
func pump(ticks:int)->void:
 for tick in ticks:
  if paused:await process_frame;continue
  assert(loop.failure.is_empty(),loop.failure)
  if is_instance_valid(loop.field_view):
   loop.field_view.field.set_physics_process(false)
   loop.field_view.field._physics_process(1.0/60.0)
   if tick%15==0:loop.field_view.field.advance_dialogue()
  loop._physics_process(1.0/60.0)
  if tick%15==0:await process_frame
func walk(target:Vector3,expected:int)->void:
 var field:Node=loop.field_view.field
 var before:int=loop.field_id
 var surface:Dictionary=field.surface_position(target)
 if not surface.ok or (int(field.walk_triangles[int(surface.triangle)].get("blocked_classes",0))&int(field.movement_classes.get("player",0))):
  var distance:=INF
  for triangle:Dictionary in field.walk_triangles:
   if not triangle.get("walkable",true) or triangle.get("jump_uphill",false) or (int(triangle.get("blocked_classes",0))&int(field.movement_classes.get("player",0))):continue
   var center:Vector3=(field.walk_vertices[int(triangle.vertices[0])]+field.walk_vertices[int(triangle.vertices[1])]+field.walk_vertices[int(triangle.vertices[2])])/3.0
   if center.distance_squared_to(target)<distance:distance=center.distance_squared_to(target);surface=field.surface_position(center)
 assert(surface.ok,"Target must be on the authored walkmesh: "+str(target))
 var start:Dictionary=field.surface_position(field.actors["1"].position)
 var pending:Array=[int(start.triangle)]
 var parents:Dictionary={int(start.triangle):-1}
 while not pending.is_empty() and not parents.has(int(surface.triangle)):
  var at:int=pending.pop_front()
  for value in field.walk_triangles[at].neighbours:
   var next:int=int(value)
   if next<0 or parents.has(next) or not field.walk_triangles[next].get("walkable",true) or field.walk_triangles[next].get("jump_uphill",false) or (int(field.walk_triangles[next].get("blocked_classes",0))&int(field.movement_classes.get("player",0))):continue
   parents[next]=at;pending.append(next)
 assert(parents.has(int(surface.triangle)),"Stairs disconnected from player")
 var route:Array=[]
 var at:int=int(surface.triangle)
 while at!=int(start.triangle):route.push_front(at);at=parents[at]
 var points:Array=[]
 var previous:int=int(start.triangle)
 for next:int in route:
  var shared:Array=[]
  for v in field.walk_triangles[next].vertices:
   if v in field.walk_triangles[previous].vertices:shared.append(int(v))
  assert(shared.size()==2)
  points.append((field.walk_vertices[shared[0]]+field.walk_vertices[shared[1]])/2.0)
  previous=next
 points.append(surface.position)
 for tick in 2400:
  if loop.field_id!=before:break
  if field.control_enabled and field.dialogues.is_empty() and not points.is_empty():
   var displacement:Vector3=points[0]-field.actors["1"].position
   displacement.y=0
   if displacement.length()<0.05:points.pop_front()
   else:field.move_actor(displacement.normalized(),minf(1.0/60.0,displacement.length()/field.movement_speed))
  if tick%30==0:field.request_interaction()
  await pump(1)
 await pump(30)
 assert(loop.field_id==expected,"Physical route stopped in field "+str(loop.field_id)+" at "+str(field.actors["1"].position if is_instance_valid(field) else Vector3.ZERO))
func run()->void:
 loop=root.get_node("TitleLoop")
 loop.paused=true;loop.set_physics_process(false);loop.background_events=false
 var assets:Node=root.get_node("XenogearsAssets")
 for argument in OS.get_cmdline_user_args():
  if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
 assets.reload_assets();assert(assets.failure.is_empty(),assets.failure)
 loop.state={"world":{"vars":{"0":7}}}
 loop.change_field(13,1)
 await pump(120)
 await walk(Vector3(-2.2,-0.4375,0),14)
 assert(loop.state.world.vars["0"]==7 and loop.field_view.field.control_enabled)
 await walk(Vector3(5.24,0,-0.4),13)
 assert(loop.state.world.vars["0"]==7 and loop.field_view.field.control_enabled)
 await walk(loop.field_view.field.actors["17"].position,1)
 assert(loop.field_entry==7)
 await walk(loop.field_view.field.actors["54"].position,13)
 assert(loop.field_entry==0 and loop.state.world.vars["0"]==7)
 print("XENO_HOUSE_RETURN_PASS: physical stairs down/up, house exit and village door re-entry at progress7 without catalog failure or opening replay")
 loop.paused=true
 await root.get_node("SceneManager").retire_rendered_node(current_scene)
 quit()
