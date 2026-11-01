extends SceneTree
## Verify the requested boot/attract sequence with the actual imported assets.

var output := ""
var full_opening := false
var full_stars := false
var failures: Array[String] = []
var saved_preferences: PackedByteArray
var had_preferences := false


func _initialize() -> void:
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--output="):
            output = argument.trim_prefix("--output=")
        if argument == "--full-opening":
            full_opening = true
        if argument == "--full-stars":
            full_stars = true
    call_deferred("_run")


func _check(condition: bool, detail: String) -> void:
    if not condition:
        failures.append(detail)
        push_error(detail)


func _capture(filename: String) -> void:
    if output.is_empty() or DisplayServer.get_name() == "headless":
        return
    await RenderingServer.frame_post_draw
    var image := root.get_texture().get_image()
    _check(not image.is_empty(), "Rendered frame is empty")
    _check(image.save_png(output.path_join(filename)) == OK, "Cannot save capture")


func _wait_for_scene(path: String, seconds: float) -> bool:
    var deadline := Time.get_ticks_msec() + int(seconds * 1000)
    while (current_scene == null or current_scene.scene_file_path != path) and Time.get_ticks_msec() < deadline:
        await process_frame
    if current_scene == null or current_scene.scene_file_path != path:
        _check(false, "Did not reach " + path)
        return false
    await create_timer(1.0).timeout
    return true


func _confirm() -> void:
    var key := InputEventKey.new()
    key.keycode = KEY_ENTER
    key.pressed = true
    Input.parse_input_event(key)
    await process_frame
    key = InputEventKey.new()
    key.keycode = KEY_ENTER
    Input.parse_input_event(key)
    await create_timer(0.1).timeout


func _run() -> void:
    if not output.is_empty():
        DirAccess.make_dir_recursive_absolute(output)
    _check(ClassDB.class_exists("NativeSurfaceQueries"), "Shared native extension did not load")
    _check(root.get_node("SceneManager").get_script().resource_path == "res://addons/wol_engine/runtime/scene_manager.gd", "Scene lifecycle has a divergent owner")
    var assets := root.get_node("XenogearsAssets")
    var loop := root.get_node("TitleLoop")
    had_preferences = FileAccess.file_exists(loop.PREFERENCES)
    if had_preferences:
        saved_preferences = FileAccess.get_file_as_bytes(loop.PREFERENCES)
    _check(assets.failure.is_empty(), "Disc import failed: " + assets.failure)
    if not failures.is_empty():
        quit(1)
        return
    _check(assets.title_texture.get_size() == Vector2(320, 224), "Title source dimensions changed")
    _check(assets.stars_movie != null, "Disc2 Stars of Tears is absent")
    _check(change_scene_to_file("res://scenes/movie/wol.tscn") == OK, "WoL boot cannot load")
    await create_timer(0.2).timeout
    _check(current_scene.get_node("Brand").visible, "WoL branding is missing")
    await _capture("wol.png")
    if not await _wait_for_scene("res://scenes/movie/boot.tscn", 5.0):
        quit(1)
        return
    await create_timer(2.0).timeout
    var movie: VideoStreamPlayer = current_scene.get_node("Frame/Aspect/Player")
    _check(movie.is_playing() and movie.stream_position > 1.0, "Original logos did not advance")
    _check(movie.stream == assets.boot_movie, "Wrong boot asset")
    await _capture("boot.png")
    if not await _wait_for_scene("res://scenes/movie/opening.tscn", 20.0):
        quit(1)
        return
    await create_timer(2.0).timeout
    movie = current_scene.get_node("Frame/Aspect/Player")
    _check(movie.stream == assets.opening_movie and movie.is_playing(), "Opening did not follow logos")
    await _capture("opening.png")
    if full_opening:
        print("Checking natural completion of the full Eldridge opening...")
    else:
        await _confirm()
    if not await _wait_for_scene("res://scenes/title/title.tscn", 310.0 if full_opening else 3.0):
        quit(1)
        return
    var title: Control = current_scene
    _check(title.get_node("Frame/Aspect/Content/Picture").texture == assets.title_texture, "Title is not original artwork")
    _check(title.menu.get_child_count() == 4, "Expected the three retail choices plus Settings")
    _check(title.menu.get_child(0).text == "New Game" and title.menu.get_child(1).text == "Continue" and title.menu.get_child(2).text == "Sound" and title.menu.get_child(3).text == "Settings", "Title choices/order changed")
    _check(title.menu.get_node("Continue").has_focus(), "Retail initial Continue selection changed")
    await _capture("title.png")
    title.menu.get_node("NewGame").grab_focus()
    await _confirm()
    _check(current_scene == title and title.dialog.visible, "New Game incorrectly triggered an intro movie")
    title.dialog.get_ok_button().grab_focus()
    await _confirm()
    _check(not title.dialog.visible, "New Game boundary did not close")
    title.menu.get_node("Continue").pressed.emit()
    _check(title.dialog.visible and title.dialog.title == "Continue", "Continue state missing")
    title.dialog.get_ok_button().grab_focus()
    await _confirm()
    title.menu.get_node("Sound").pressed.emit()
    _check(title.get_node("Sound/Choice").item_count == 3, "Retail sound choices missing")
    title.get_node("Sound/Choice").select(1)
    title.sound.get_ok_button().grab_focus()
    await _confirm()
    _check(loop.sound_mode == 1 and loop.sound_width.pan_pullout > 1.0, "Wide-Stereo did not widen audio")
    title.menu.get_node("Sound").pressed.emit()
    title.get_node("Sound/Choice").select(2)
    title.sound.get_ok_button().grab_focus()
    await _confirm()
    _check(not loop.stereo and loop.sound_width.pan_pullout == 0.0, "Mono did not downmix audio")
    title.menu.get_node("Settings").pressed.emit()
    _check(title.settings.visible, "Settings did not open")
    title.set_physics_process(false)
    title.idle_ticks = 600
    title._physics_process(1.0 / 60.0)
    _check(not title.leaving, "Attract interrupted Settings")
    title.get_node("Settings/Options/Volume").value = 35
    _check(is_equal_approx(loop.volume, 0.35), "Master volume did not apply")
    title.get_node("Settings/Options/Filter").button_pressed = true
    _check(title.menu.texture_filter == CanvasItem.TEXTURE_FILTER_LINEAR, "Menu filtering did not apply")
    await _capture("settings.png")
    title.settings.get_ok_button().grab_focus()
    await _confirm()
    _check(not title.settings.visible and title.menu.get_node("Settings").has_focus(), "Settings did not restore focus")
    var saved := ConfigFile.new()
    _check(saved.load(loop.PREFERENCES) == OK and is_equal_approx(float(saved.get_value("audio", "volume")), 0.35), "Settings were not persisted")
    title._on_volume_changed(100)
    title._on_filter_toggled(false)
    loop.sound_mode = 0
    loop.apply_audio()
    loop.save_preferences()
    title.menu.get_node("NewGame").grab_focus()
    var up := InputEventKey.new()
    up.keycode = KEY_UP
    up.pressed = true
    Input.parse_input_event(up)
    await process_frame
    up.pressed = false
    Input.parse_input_event(up)
    await process_frame
    _check(title.menu.get_node("Settings").has_focus(), "Menu wrap did not reach Settings")
    # Independently specified retail threshold: 600 stays, 601 attracts.
    title.set_physics_process(false)
    title.idle_ticks = 599
    title._physics_process(1.0 / 60.0)
    _check(not title.leaving and title.idle_ticks == 600, "Attract fired before tick601")
    title._physics_process(1.0 / 60.0)
    _check(title.leaving, "Attract did not fire on tick601")
    if not await _wait_for_scene("res://scenes/movie/stars.tscn", 3.0):
        quit(1)
        return
    movie = current_scene.get_node("Frame/Aspect/Player")
    _check(movie.stream == assets.stars_movie and movie.is_playing(), "First idle did not play Disc2 Stars of Tears")
    await create_timer(5.0).timeout
    await _capture("stars.png")
    if full_stars:
        print("Checking natural completion of the full Disc2 Stars of Tears FMV...")
    else:
        var button := InputEventJoypadButton.new()
        button.button_index = JOY_BUTTON_START
        button.pressed = true
        Input.parse_input_event(button)
        await process_frame
        button = InputEventJoypadButton.new()
        button.button_index = JOY_BUTTON_START
        Input.parse_input_event(button)
    if not await _wait_for_scene("res://scenes/title/title.tscn", 185.0 if full_stars else 3.0):
        quit(1)
        return
    _check(loop.next_attract_movie == "opening", "Playlist did not alternate after Stars of Tears")
    title = current_scene
    title.set_physics_process(false)
    title.idle_ticks = 600
    title._physics_process(1.0 / 60.0)
    if not await _wait_for_scene("res://scenes/movie/opening.tscn", 3.0):
        quit(1)
        return
    _check(loop.next_attract_movie == "stars", "Playlist did not alternate back after opening")
    current_scene._on_finished()
    current_scene._on_finished()
    if not await _wait_for_scene("res://scenes/title/title.tscn", 3.0):
        quit(1)
        return
    assets.failure = "Missing assets test"
    var missing: Control = load("res://scenes/movie/boot.tscn").instantiate()
    root.add_child(missing)
    _check(missing.get_node("Message").visible, "Missing asset message is hidden")
    _check(not missing.get_node("Frame/Aspect/Player").is_playing(), "Missing assets started playback")
    assets.failure = ""
    await root.get_node("SceneManager").retire_rendered_node(missing)
    print("Xeno title-loop validation: ", "PASS" if failures.is_empty() else failures)
    var code := 0 if failures.is_empty() else 1
    await root.get_node("SceneManager").retire_rendered_node(current_scene)
    if had_preferences:
        var preferences := FileAccess.open(loop.PREFERENCES, FileAccess.WRITE)
        preferences.store_buffer(saved_preferences)
        preferences.close()
    else:
        DirAccess.remove_absolute(loop.PREFERENCES)
    quit(code)
