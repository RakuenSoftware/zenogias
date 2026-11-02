extends SceneTree
## Exercise the real adapter with equal elapsed time at several callback rates.
func _initialize()->void:call_deferred("run")
func run()->void:
 var loop:Node=root.get_node("TitleLoop")
 loop.paused=true
 loop.set_physics_process(false);loop.background_events=false
 var assets:Node=root.get_node("XenogearsAssets")
 for argument in OS.get_cmdline_user_args():
  if argument.begins_with("--installation="):assets.root_path=argument.trim_prefix("--installation=")
 assets.reload_assets()
 assert(assets.failure.is_empty(),assets.failure)
 loop.state={"world":{"vars":{"0":3}}}
 loop.change_field(2)
 for frame in 10:await process_frame
 assert(loop.scene_tick_hz==30,"Imported field did not select its source clock")
 assert(is_equal_approx(loop.field_view.field.presentation_hz,30.0))
 assert(is_equal_approx(loop.audio.presentation_hz,30.0))
 var field:Node=loop.field_view.field
 field.set_physics_process(false)
 loop._physics_process(1.0/30.0) # Consume the scene-prepared presentation sample.
 for frequency in [30,60,120,240]:
  var before:int=loop.state.world._event_clock
  var presentation_before:int=field.presentation_tick
  for callback in frequency:loop._physics_process(1.0/frequency)
  assert(int(loop.state.world._event_clock)-before==30,"Cinematic clock followed render/callback frequency "+str(frequency))
  assert(field.presentation_tick-presentation_before==30,"Presentation and event clock diverged")
  assert(loop.failure.is_empty(),loop.failure)
 print("XENO_BURNING_CLOCK_PASS: 30 authored scene steps per second at 30/60/120/240 callbacks; presentation and events remain synchronized")
 loop.paused=true
 await root.get_node("SceneManager").retire_rendered_node(current_scene)
 quit()
