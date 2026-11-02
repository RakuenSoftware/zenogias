extends SceneTree
## New Game through the prologue, real opening battle and authored room/stair/
## door route. Every scene uses the game's native event/presentation adapter.
var output := ""
func _initialize()->void:call_deferred("run")
func run()->void:
 var loop:Node=root.get_node("TitleLoop")
 loop.paused=true
 loop.set_physics_process(false);loop.background_events=false
 var assets:Node=root.get_node("XenogearsAssets")
 assets.root_path="res://assets/local/xenogears/"
 for argument in OS.get_cmdline_user_args():
  if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
  if argument.begins_with("--output="):output=argument.trim_prefix("--output=")
 assets.reload_assets()
 assert(assets.failure.is_empty(),assets.failure)
 loop.return_to_title()
 var selected:=false
 for tick in 200:
  if paused:await process_frame;continue
  if not loop.active_movie.is_empty():loop.movie_finished()
  elif not loop.menu_command().is_empty() and current_scene!=null and current_scene.has_node("Frame/Aspect/Content/Menu/NewGame"):
   current_scene.get_node("Frame/Aspect/Content/Menu/NewGame").pressed.emit()
   selected=true
   break
  if tick%16<2:Input.action_press("ui_accept")
  else:Input.action_release("ui_accept")
  loop._physics_process(1.0/60.0)
  await process_frame
 assert(selected and loop.active_movie.is_empty(),"The actual New Game menu path did not enter the prologue")
 for f in 4:await process_frame
 Input.action_press("ui_accept")
 var routed:Dictionary={}
 var points:Array=[]
 var field_id:int=-1
 var visited:Dictionary={}
 var saw_battle:=false
 var battle_ticks:=0
 var last_view:=0
 var captured_dialogue:=false
 var captured_citan:=false
 var checked_citizen_placement:=false
 var visible_dialogue_ticks:=0
 var captured_citizens:Dictionary={}
 for tick in 12000:
  if paused:await process_frame;continue
  if not loop.failure.is_empty():push_error(loop.failure);quit(1);return
  if is_instance_valid(loop.field_view):
   var field:Node3D=loop.field_view.field
   if loop.field_view.get_instance_id()!=last_view:
    last_view=loop.field_view.get_instance_id()
    print("OPENING_ROUTE field=",loop.field_id," battle=",not loop.battle_request.is_empty()," tick=",tick)
   visited[loop.field_id]=true
   if not loop.battle_request.is_empty():
    saw_battle=true
    battle_ticks+=1
    assert(loop.state.world.party.size()==2 and int(loop.state.world.party[0])==0 and int(loop.state.world.party[1])==2,"The opening lost Citan's kernel party slot: "+str(loop.state.world.get("party",[])))
    assert(field.character_definitions.has("1") and field.actors["1"].has_node("Sprite"),"Citan's original battle sprite is missing")
    if battle_ticks in [330,600,900,1180,1450,1700,2000,2250] and not output.is_empty() and DisplayServer.get_name()!="headless":
     await RenderingServer.frame_post_draw
     DirAccess.make_dir_recursive_absolute(output)
     var image:=root.get_texture().get_image()
     image.convert(Image.FORMAT_RGBA8)
     if root.use_hdr_2d:image.linear_to_srgb()
     assert(image.save_png(output.path_join("battle-"+str(battle_ticks)+".png"))==OK)
   field.set_physics_process(false)
   if loop.field_id==2 and loop.battle_request.is_empty() and not checked_citizen_placement:
    checked_citizen_placement=true
    var point:Vector3=field.actors["17"].position
    var surface:Dictionary=field.surface_position(point,-1,field.walkmesh_layers[0])
    assert(surface.ok and is_equal_approx(point.y,surface.position.y),"The burning-village 2D placement left a citizen at the raw bundle height")
   if loop.field_id==2 and loop.battle_request.is_empty() and not output.is_empty() and DisplayServer.get_name()!="headless":
    for sample:int in [30,100,220,320,420]:
     if int(loop.state.world._event_clock)>=sample and not captured_citizens.has(sample):
      captured_citizens[sample]=true
      await RenderingServer.frame_post_draw
      DirAccess.make_dir_recursive_absolute(output)
      assert(root.get_texture().get_image().save_png(output.path_join("burning-citizens-"+str(sample)+".png"))==OK)
   if not loop.battle_request.is_empty() and not field.dialogues.is_empty():
    visible_dialogue_ticks+=1
    for dialogue:Dictionary in field.dialogues.values():
     assert(dialogue.panel.position.x>=0 and dialogue.panel.position.y>=0 and dialogue.panel.position.x+dialogue.panel.size.x<=320 and dialogue.panel.position.y+dialogue.panel.size.y<=224,"Battle dialog escaped its original coordinate frame")
    if not captured_citan and not output.is_empty() and DisplayServer.get_name()!="headless":
     for actor:String in field.dialogues:
      if int(field.dialogue_portraits.get(actor,{}).get("character",-1))==2 and field.dialogues[actor].label.visible_characters>10:
       captured_citan=true
       await RenderingServer.frame_post_draw
       assert(root.get_texture().get_image().save_png(output.path_join("battle-citan.png"))==OK)
   if visible_dialogue_ticks>=10 and not loop.battle_request.is_empty() and not field.dialogues.is_empty() and not captured_dialogue and not output.is_empty() and DisplayServer.get_name()!="headless":
    captured_dialogue=true
    await RenderingServer.frame_post_draw
    DirAccess.make_dir_recursive_absolute(output)
    assert(root.get_texture().get_image().save_png(output.path_join("battle-dialogue.png"))==OK)
   if loop.field_id==2 and loop.battle_request.is_empty() and not field.dialogues.is_empty():
    for dialogue:Dictionary in field.dialogues.values():
     assert(dialogue.panel.get_theme_stylebox("panel") is StyleBoxFlat,"Pre-battle portrait dialogue lost its border/background")
   if tick%15==0:field.advance_dialogue()
   if loop.field_id==1 and field.control_enabled:
    var before:Vector3=field.actors["1"].position
    for i in 10:field.move_actor(Vector3.LEFT,1.0/60.0)
    assert(field.actors["1"].position.distance_to(before)>0.05)
    assert(loop.state.world.vars["0"]==7)
    assert(loop.state.world.party.size()==1 and int(loop.state.world.party[0])==0,"The wake-up scene did not remove Citan from the dream party")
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
    assert(saw_battle and visited.has_all([4,2,14,13,1]),"The route bypassed an original opening scene")
    print("XENO_LAHAN_ROUTE_PASS: actual New Game, prologue, full native Gear battle, painting, native room movement, authored stairs, house door event, Lahan entry7 and player movement")
    loop.field_view=null
    await root.get_node("SceneManager").retire_rendered_node(current_scene)
    quit();return
   if loop.field_id in [14,13] and field.control_enabled and field.dialogues.is_empty() and not routed.has(loop.field_id):
    field_id=loop.field_id
    var target:Vector3=Vector3(5.24,0,-0.4) if field_id==14 else field.actors["17"].position
    if field_id==13:
     var nearest:float=INF
     var surface_target:Vector3=target
     for triangle:Dictionary in field.walk_triangles:
      if not triangle.get("walkable",true) or triangle.get("jump_uphill",false) or (int(triangle.get("blocked_classes",0))&int(field.movement_classes.get("player",0))):continue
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
      if n<0 or parents.has(n) or not field.walk_triangles[n].get("walkable",true) or field.walk_triangles[n].get("jump_uphill",false) or (int(field.walk_triangles[n].get("blocked_classes",0))&int(field.movement_classes.get("player",0))):continue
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
    else:field.move_actor(direction.normalized(),minf(1.0/60.0,direction.length()/field.movement_speed))
    if points.is_empty() and loop.field_id==13:field.request_interaction()
   field._physics_process(1.0/60.0)
  if loop.field_id==13 and routed.has(13) and points.is_empty() and tick%90==0:
   loop.field_view.field.request_interaction()
  loop._physics_process(1.0/60.0)
  if tick%15==0:await process_frame
 push_error("Room-to-Lahan route stalled: field="+str(loop.field_id)+" position="+str(loop.field_view.field.actors["1"].position)+" triangle="+str(loop.field_view.field.player_triangle)+" control="+str(loop.field_view.field.control_enabled));quit(1)
