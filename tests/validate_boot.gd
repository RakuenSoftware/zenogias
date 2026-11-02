extends SceneTree
## Actual discs -> installed flow graph -> shared engine -> title/movie views.
var output := ""
var failures: Array[String] = []
var saved_preferences: PackedByteArray
var had_preferences := false
var installation := ""

func _initialize() -> void:
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--output="):output = argument.trim_prefix("--output=")
        if argument.begins_with("--installation="):installation = argument.trim_prefix("--installation=")
    call_deferred("_run")

func _check(condition: bool, detail: String) -> void:
    if not condition:
        failures.append(detail)
        push_error(detail)

func _capture(filename: String) -> void:
    if output.is_empty() or DisplayServer.get_name() == "headless":return
    await RenderingServer.frame_post_draw
    var picture := root.get_texture().get_image()
    if root.use_hdr_2d:
        picture.convert(Image.FORMAT_RGBA8)
        picture.linear_to_srgb()
    _check(picture.save_png(output.path_join(filename)) == OK, "Cannot save rendered capture")

func _scene(path: String) -> bool:
    var deadline := Time.get_ticks_msec() + 5000
    while (current_scene == null or current_scene.scene_file_path != path) and Time.get_ticks_msec() < deadline:
        await process_frame
    _check(current_scene != null and current_scene.scene_file_path == path, "Missing scene: " + path)
    await create_timer(0.5).timeout
    return current_scene != null and current_scene.scene_file_path == path

func _confirm() -> void:
    var event := InputEventKey.new()
    event.keycode = KEY_ENTER
    event.pressed = true
    Input.parse_input_event(event)
    await create_timer(0.05).timeout
    event = InputEventKey.new()
    event.keycode = KEY_ENTER
    Input.parse_input_event(event)
    await create_timer(0.2).timeout

func _run() -> void:
    if not output.is_empty():DirAccess.make_dir_recursive_absolute(output)
    var assets := root.get_node("XenogearsAssets")
    var loop := root.get_node("TitleLoop")
    if not installation.is_empty():assets.root_path = installation;assets.reload_assets()
    had_preferences = FileAccess.file_exists(loop.PREFERENCES)
    if had_preferences:saved_preferences = FileAccess.get_file_as_bytes(loop.PREFERENCES)
    _check(assets.failure.is_empty(), "Installation failed: " + assets.failure)
    _check(ClassDB.class_exists("NativeSurfaceQueries"), "Shared native renderer dependency missing")
    _check(loop.Events.resource_path == "res://addons/wol_engine/runtime/events/world_event_runtime.gd", "Event execution has a divergent owner")
    if not failures.is_empty():quit(1);return
    change_scene_to_file("res://scenes/startup.tscn")
    if not await _scene("res://scenes/movie/boot.tscn"):quit(1);return
    _check(current_scene.player.stream == assets.boot_movie, "Retail logos were not first")
    await _capture("logos.png")
    await _confirm()
    if not await _scene("res://scenes/title/title.tscn"):quit(1);return
    var title: Control = current_scene
    _check(not title.menu.visible and loop.active_movie.is_empty(), "Bare retail title stage was skipped")
    await _capture("bare-title.png")
    await create_timer(0.7).timeout
    await _confirm()
    _check(title.menu.visible and not loop.menu_command().is_empty(), "Disc confirm branch did not open menu")
    _check(title.menu.get_child_count() == 4 and title.menu.get_child(3).text == "Settings", "Menu differs beyond requested Settings")
    var menu_scale: Vector2 = title.menu.size / Vector2(320,224)
    for index in 4:
        var button: Button = title.menu.get_child(index)
        _check(absf(button.position.x / menu_scale.x - 64.0) <= 6.0, "A title choice left the common menu path")
        if index > 0:
            var previous: Button = title.menu.get_child(index-1)
            _check(is_equal_approx((button.position.y-previous.position.y)/menu_scale.y,20.0), "Title choices do not share vertical spacing")
        var next: Button = title.menu.get_child((index+1)%4)
        _check(button.get_node(button.focus_neighbor_bottom)==next, "Title focus order differs from visual order")
    await _capture("menu.png")
    title.menu.get_node("Settings").pressed.emit()
    var clock: int = int(loop.state.world._event_clock)
    await create_timer(0.2).timeout
    _check(title.settings.visible and loop.paused and int(loop.state.world._event_clock) == clock, "Settings did not suspend event deadlines")
    title.get_node("Settings/Scroll/Options/Volume").value = 35
    _check(is_equal_approx(loop.volume, 0.35), "Settings volume did not apply")
    await _capture("settings.png")
    title.settings.get_ok_button().grab_focus()
    await _confirm()
    _check(not loop.paused and title.menu.get_node("Settings").has_focus(), "Settings focus did not return")
    title.menu.get_node("Continue").pressed.emit()
    _check(title.dialog.visible and loop.paused, "Continue unavailable-save state missing")
    title.dialog.get_ok_button().grab_focus()
    await _confirm()
    for mode in [1, 2, 0]:
        title.menu.get_node("Sound").pressed.emit()
        title.get_node("Sound/Choice").select(mode)
        title.sound.get_ok_button().grab_focus()
        await _confirm()
        _check(loop.sound_mode == mode, "Sound mode failed")
    loop.set_physics_process(false);loop.background_events=false
    loop.menu_activity()
    for tick in 600:loop._physics_process(1.0 / 30.0)
    _check(not loop.menu_command().is_empty(), "Menu timeout fired before tick601")
    loop._physics_process(1.0 / 30.0)
    _check(loop.menu_command().is_empty(), "Engine did not expire menu on tick601")
    for tick in 22:loop._physics_process(1.0 / 30.0)
    if not await _scene("res://scenes/movie/boot.tscn"):quit(1);return
    _check(current_scene.player.stream == assets.opening_movie, "First AMV was not Eldridge")
    _check(int(loop.active_movie.args.frames) == 4462, "Original script movie frame limit lost")
    await _capture("eldridge.png")
    await _confirm()
    if not await _scene("res://scenes/title/title.tscn"):quit(1);return
    for tick in 20:loop._physics_process(1.0 / 30.0)
    loop.set_physics_process(true)
    await _confirm()
    title = current_scene
    _check(title.menu.visible, "Disc route did not return to title/menu")
    # Only attract requests rotate movies. A second idle visit plays Stars.
    loop.set_physics_process(false);loop.background_events=false
    loop.menu_activity()
    for tick in 623:loop._physics_process(1.0/30.0)
    loop.set_physics_process(true)
    if not await _scene("res://scenes/movie/boot.tscn"):quit(1);return
    _check(current_scene.player.stream == assets.stars_movie, "Second attract request did not rotate to Stars")
    await _capture("stars.png")
    await _confirm()
    if not await _scene("res://scenes/title/title.tscn"):quit(1);return
    await _confirm()
    title = current_scene
    _check(title.menu.visible, "Attract loop did not return to menu")
    title.menu.get_node("NewGame").pressed.emit()
    await create_timer(0.15).timeout
    _check(loop.active_movie.is_empty(), "New Game incorrectly played a title-loop movie")
    if not await _scene("res://scenes/field/field.tscn"):quit(1);return
    _check(loop.failure.is_empty(), "Engine event failure: " + loop.failure)
    _check(loop.field_id==4 and not loop.state.is_empty(), "New Game did not enter the original prologue")
    _check(current_scene.field.dialogue_font!=null, "Prologue did not bind the original dialogue font")
    loop.paused = true
    if had_preferences:
        var prefs := FileAccess.open(loop.PREFERENCES, FileAccess.WRITE)
        prefs.store_buffer(saved_preferences)
        prefs.close()
    else:DirAccess.remove_absolute(loop.PREFERENCES)
    print("XENO_DISC_EVENTS_", "PASS" if failures.is_empty() else failures)
    await root.get_node("SceneManager").retire_rendered_node(current_scene)
    quit(0 if failures.is_empty() else 1)
