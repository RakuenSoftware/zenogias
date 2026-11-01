extends SceneTree
## Exercises the actual first-run UI and worker against the locally supplied discs.
func _initialize() -> void:
    call_deferred("_run")
func _run() -> void:
    var assets := root.get_node("XenogearsAssets")
    var loop := root.get_node("TitleLoop")
    assets.failure = "First-run installation test"
    assert(change_scene_to_file("res://scenes/startup.tscn") == OK)
    await process_frame
    await process_frame
    var installer := current_scene
    assert(installer.get_node("Installer").visible)
    installer.install_root = ProjectSettings.globalize_path("res://.cache/installer-ui/")
    installer.get_node("Installer/Disc1/Path").text = ProjectSettings.globalize_path("res://disc1.bin")
    installer.get_node("Installer/Disc2/Path").text = ProjectSettings.globalize_path("res://disc2.bin")
    installer.get_node("Installer/Install").pressed.emit()
    assert(installer.worker != null and installer.get_node("Installer/Install").disabled)
    var deadline := Time.get_ticks_msec() + 180000
    while current_scene == installer and Time.get_ticks_msec() < deadline:
        await process_frame
    if current_scene == installer:
        push_error(installer.get_node("Message").text)
        quit(1)
        return
    await create_timer(0.3).timeout
    assert(assets.failure.is_empty() and not loop.state.is_empty())
    assert(current_scene.scene_file_path == "res://scenes/movie/boot.tscn")
    assert(current_scene.player.is_playing())
    print("XENO_FIRST_RUN_INSTALL_PASS: disc selection, worker extraction, committed generation, raw installed assets and engine boot")
    loop.paused = true
    await root.get_node("SceneManager").retire_rendered_node(current_scene)
    quit()
