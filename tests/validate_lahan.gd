extends SceneTree
## Developer check of installed original assets; does not bypass New Game's events.
const Field=preload("res://addons/wol_engine/runtime/world/field_scene.gd")
var output := ""
var installation := "res://.cache/installer-ui/"
var failures: Array[String] = []
func _initialize() -> void:
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--output="):output = argument.trim_prefix("--output=")
        if argument.begins_with("--installation="):installation = argument.trim_prefix("--installation=")
    call_deferred("run")
func check(condition: bool, detail: String) -> void:
    if not condition:failures.append(detail);push_error(detail)
func run() -> void:
    var assets := root.get_node("XenogearsAssets")
    var loop := root.get_node("TitleLoop")
    var display := root.get_node("DisplaySettings")
    loop.paused = true
    assets.root_path = installation
    assets.reload_assets()
    check(assets.failure.is_empty(), assets.failure)
    if not failures.is_empty():quit(1);return
    for id in [4,2,14,13,1]:
        var content: Dictionary = assets.field_content(id)
        check(not content.is_empty(), "Missing installed field " + str(id))
        if content.is_empty():quit(1);return
        check(not content.document.models.is_empty() and not content.document.walkmeshes.is_empty(), "Missing native geometry/navigation")
        for texture: Texture2D in content.textures.values():check(texture.get_image().has_mipmaps(), "Anisotropic field texture has no mipmaps")
    var content: Dictionary = assets.field_content(1)
    var character: Dictionary = assets.character_content("fei")
    check(not character.is_empty() and character.definition.frames.size() >= 45, "Missing original Fei locomotion")
    if not failures.is_empty():quit(1);return
    var world := Node3D.new()
    root.add_child(world)
    current_scene = world
    var field := Field.new()
    world.add_child(field)
    check(field.load_field(content.document,content.textures)==OK, "Native shared field load failed")
    check(field.set_character("1",character.definition,character.images)==OK, "Original Fei sprite could not be attached")
    # Use an authored village entrance, rather than an invented coordinate.
    var entry: Dictionary = content.document.entries[6]
    field.actors["1"].position = Vector3(entry.position[0],entry.position[1],entry.position[2])
    check(field.attach_player("1",content.document.walkmeshes[int(entry.layer)])==OK, "Authored village entry is off the original walkmesh")
    if not failures.is_empty():quit(1);return
    var light := DirectionalLight3D.new()
    light.rotation_degrees = Vector3(-50,-30,0)
    light.light_energy = 1.3
    light.shadow_enabled = true
    world.add_child(light)
    var environment := WorldEnvironment.new()
    environment.environment = Environment.new()
    environment.environment.background_mode = Environment.BG_COLOR
    environment.environment.background_color = Color("7297b1")
    environment.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
    environment.environment.ambient_light_color = Color.WHITE
    environment.environment.ambient_light_energy = 0.7
    world.add_child(environment)
    display.smooth_field = false
    display.anisotropy = 4
    display.apply_graphics()
    check(field.texture_filter == BaseMaterial3D.TEXTURE_FILTER_NEAREST_WITH_MIPMAPS_ANISOTROPIC, "App graphics settings did not reach the shared field owner")
    display.smooth_field = true
    display.apply_graphics()
    check(field.materials[0].texture_filter == BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS_ANISOTROPIC, "Live filtering did not change actual field materials")
    display.smooth_field = false
    display.apply_graphics()
    field.camera.fov = 45
    field.control_enabled = true
    field.set_physics_process(false)
    field._physics_process(0.0)
    var before: Vector3 = field.actors["1"].position
    Input.action_press("ui_left")
    for tick in 30:field._physics_process(1.0/60.0)
    Input.action_release("ui_left")
    check(field.actors["1"].position.distance_to(before)>0.1, "Controller input did not move Fei")
    check(field.player_triangle>=0, "Movement lost the authored walkmesh")
    field._physics_process(0.0)
    field.reset_physics_interpolation()
    if DisplayServer.get_name() != "headless":
        for tick in 10:await process_frame
        await RenderingServer.frame_post_draw
        if not output.is_empty():
            DirAccess.make_dir_recursive_absolute(output)
            var capture := root.get_texture().get_image()
            if root.use_hdr_2d:
                capture.convert(Image.FORMAT_RGBA8)
                capture.linear_to_srgb()
            check(capture.save_png(output.path_join("lahan.png"))==OK, "Cannot save native Lahan capture")
    await root.get_node("SceneManager").retire_rendered_node(world)
    if failures.is_empty():print("XENO_LAHAN_ASSETS_PASS: five original environments, mipmaps, native shared meshes, Fei, authored entrance, controller movement and live graphics settings")
    quit(0 if failures.is_empty() else 1)
