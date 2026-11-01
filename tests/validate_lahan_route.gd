extends SceneTree
## Integration check beginning AFTER the unfinished opening battle. Walks the
## authored room/stair/door route through shared field movement and events.
var output := ""
func _initialize()->void:call_deferred("run")
func run()->void:
 var loop:Node=root.get_node("TitleLoop")
 loop.paused=true
 loop.set_physics_process(false)
 var assets:Node=root.get_node("XenogearsAssets")
 assets.root_path="res://assets/local/xenogears/"
 for argument in OS.get_cmdline_user_args():
  if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
  if argument.begins_with("--output="):output=argument.trim_prefix("--output=")
 assets.reload_assets()
 assert(assets.failure.is_empty(),assets.failure)
 loop.state={"world":{"vars":{"0":3}}}
 loop.change_field(14)
 for f in 4:await process_frame
 Input.action_press("ui_accept")
 var routed:Dictionary={}
 var points:Array=[]
 var field_id:int=-1
 for tick in 2600:
  if not loop.failure.is_empty():push_error(loop.failure);quit(1);return
  if is_instance_valid(loop.field_view):
   var field:Node3D=loop.field_view.field
   field.set_physics_process(false)
   if tick%15==0:field.advance_dialogue()
   if loop.field_id==1 and field.control_enabled:
    var before:Vector3=field.actors["1"].position
    for i in 10:field.move_player(Vector3.LEFT,1.0/60.0)
    assert(field.actors["1"].position.distance_to(before)>0.05)
    assert(loop.state.world.vars["0"]==7)
    for frame in 120:
     field._physics_process(1.0/60.0)
     loop._physics_process(1.0/60.0)
     if not loop.failure.is_empty():push_error(loop.failure);quit(1);return
     if frame%15==0:await process_frame
    assert(not field.camera_eye.is_zero_approx() and field.camera_eye.distance_to(field.actors["1"].position)>1.0)
    if DisplayServer.get_name()!="headless" and not output.is_empty():
     await RenderingServer.frame_post_draw
     DirAccess.make_dir_recursive_absolute(output)
     assert(root.get_texture().get_image().save_png(output.path_join("lahan-route.png"))==OK)
    print("XENO_LAHAN_ROUTE_PASS: painting, native room movement, authored stairs, house door event, Lahan entry7 and player movement; opening battle excluded")
    loop.field_view=null
    await root.get_node("SceneManager").retire_rendered_node(current_scene)
    quit();return
   if field.control_enabled and field.dialogues.is_empty() and not routed.has(loop.field_id):
    field_id=loop.field_id
    var target:Vector3=Vector3(5.24,0,-0.4) if field_id==14 else field.actors["17"].position
    if field_id==13:
     var nearest:float=INF
     var surface_target:Vector3=target
     for triangle:Dictionary in field.walk_triangles:
      if not triangle.get("walkable",true):continue
      var center:Vector3=(field.walk_vertices[int(triangle.vertices[0])]+field.walk_vertices[int(triangle.vertices[1])]+field.walk_vertices[int(triangle.vertices[2])])/3.0
      var distance:float=Vector2(center.x-target.x,center.z-target.z).length_squared()
      if distance<nearest:nearest=distance;surface_target=center
     target=surface_target
    var surface:Dictionary=field.surface_position(target)
    assert(surface.ok,"No exit approach surface: "+str(target))
    var start:Dictionary=field.surface_position(field.actors["1"].position)
    assert(start.ok)
    var queue:Array=[int(start.triangle)]
    var parents:Dictionary={int(start.triangle):-1}
    while not queue.is_empty() and not parents.has(int(surface.triangle)):
     var at:int=queue.pop_front()
     for n in field.walk_triangles[at].neighbours:
      n=int(n)
      if n<0 or parents.has(n) or not field.walk_triangles[n].get("walkable",true):continue
      parents[n]=at
      queue.append(n)
    assert(parents.has(int(surface.triangle)),"Exit is disconnected")
    var route:Array=[]
    var at:int=int(surface.triangle)
    while at!=int(start.triangle):
     route.push_front(at)
     at=parents[at]
    points.clear()
    var previous:int=int(start.triangle)
    for n:int in route:
     var shared:Array=[]
     for v in field.walk_triangles[n].vertices:
      if v in field.walk_triangles[previous].vertices:shared.append(int(v))
     assert(shared.size()==2)
     points.append((field.walk_vertices[shared[0]]+field.walk_vertices[shared[1]])/2.0)
     previous=n
    points.append(surface.position)
    routed[field_id]=true
   if field.control_enabled and field.dialogues.is_empty() and field_id==loop.field_id and not points.is_empty():
    var point:Vector3=points[0]
    var direction:Vector3=point-field.actors["1"].position
    direction.y=0
    if direction.length()<0.05:points.pop_front()
    else:field.move_player(direction.normalized(),minf(1.0/60.0,direction.length()/field.movement_speed))
    if points.is_empty() and loop.field_id==13:field.request_interaction()
   field._physics_process(1.0/60.0)
  if loop.field_id==13 and routed.has(13) and points.is_empty() and tick%90==0:
   loop.field_view.field.request_interaction()
  loop._physics_process(1.0/60.0)
  if tick%15==0:await process_frame
 push_error("Room-to-Lahan route stalled");quit(1)
