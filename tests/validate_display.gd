extends SceneTree
## Checks real Settings controls, native quality settings and rendered 4:3 movies.
var failures: Array[String] = []
var output := ""
var saved_preferences: PackedByteArray
var had_preferences := false

func _initialize() -> void:
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--output="):output = argument.trim_prefix("--output=")
    call_deferred("run")

func check(condition: bool, detail: String) -> void:
    if not condition:failures.append(detail);push_error(detail)

func run() -> void:
    var loop := root.get_node("TitleLoop")
    var display := root.get_node("DisplaySettings")
    var assets := root.get_node("XenogearsAssets")
    loop.paused = true
    had_preferences = FileAccess.file_exists(loop.PREFERENCES)
    if had_preferences:saved_preferences = FileAccess.get_file_as_bytes(loop.PREFERENCES)
    if not output.is_empty():DirAccess.make_dir_recursive_absolute(output)
    check(assets.failure.is_empty(), assets.failure)
    var title: Control = load("res://scenes/title/title.tscn").instantiate()
    root.add_child(title)
    title._on_settings_pressed()
    await process_frame
    var graphics: GridContainer = title.get_node("Settings/Scroll/Options/Graphics")
    graphics.get_node("MSAA").item_selected.emit(3)
    graphics.get_node("Anisotropy").item_selected.emit(4)
    if display.supports_fxaa:graphics.get_node("FXAA").button_pressed = true
    graphics.get_node("TextureFilter").item_selected.emit(1)
    graphics.get_node("RenderScale").value = 150
    check(display.available_frame_rates(60.0) == [0,30,60], "60 Hz display offers unsupported high frame rates")
    check(display.available_frame_rates(120.0) == [0,30,60,120], "120 Hz display choices incorrect")
    check(display.available_frame_rates(240.0) == [0,30,60,120,240], "240 Hz display choices incorrect")
    check(display.available_frame_rates(59.94) == [0,30,60], "Fractional desktop refresh lost its nominal rate")
    check(display.available_frame_rates(-1.0) == [0], "Unknown display offers unverified capabilities")
    var rates: OptionButton = graphics.get_node("FrameLimit")
    # Exercise the actual dropdown when the active display changes, including
    # a native 144 Hz desktop represented by Match display rather than 240.
    for refresh in [60.0,120.0,240.0,144.0,-1.0]:
        display.display_refresh = refresh
        display.frame_limit = 0
        display.display_rates_changed.emit()
        var offered: Array[int] = []
        for index in rates.item_count:offered.append(rates.get_item_id(index))
        check(offered == display.available_frame_rates(refresh), "Settings did not rebuild choices for " + str(refresh))
    display.update_display_rate()
    graphics._refresh_frame_rates()
    check(ProjectSettings.get_setting("physics/common/physics_interpolation",false) and Engine.physics_ticks_per_second == 60, "Display rates must not replace the fixed interpolated simulation clock")
    for index in rates.item_count:
        check(rates.get_item_id(index) == 0 or rates.get_item_id(index) <= ceil(display.display_refresh), "Settings offers a rate above the active display")
    for index in rates.item_count:
        var expected: int = rates.get_item_id(index)
        rates.select(index)
        rates.item_selected.emit(index)
        check(display.frame_limit == expected and Engine.max_fps == (expected if expected>0 else (int(ceil(display.display_refresh)) if display.display_refresh>0 else 0)), "Frame-rate dropdown did not apply " + str(expected))
    if DisplayServer.get_name() != "headless":
        check(DisplayServer.window_get_vsync_mode() in [DisplayServer.VSYNC_ENABLED,DisplayServer.VSYNC_MAILBOX], "Display synchronization was disabled")
    rates.item_selected.emit(0)
    display.frame_limit = 240
    display.update_display_rate()
    check(display.available_frame_rates(display.display_refresh).has(display.frame_limit), "Unsupported saved rate survived display change")
    rates.item_selected.emit(0)
    check(root.msaa_3d == Viewport.MSAA_8X, "MSAA control did not update the root viewport")
    check(root.get("anisotropic_filtering_level") == 4, "Anisotropy control did not update the root viewport")
    if display.supports_fxaa:check(root.screen_space_aa == Viewport.SCREEN_SPACE_AA_FXAA, "FXAA control did not apply")
    else:check(graphics.get_node("FXAA").disabled and not graphics.get_node("FXAA").visible, "Unavailable post-process AA was offered as working")
    check(is_equal_approx(root.scaling_3d_scale, 1.5), "3D render scale did not apply")
    check(display.smooth_field and Engine.max_fps == (int(ceil(display.display_refresh)) if display.display_refresh>0 else 0), "Texture/frame controls did not apply")
    var resolution: OptionButton = graphics.get_node("Resolution")
    if DisplayServer.get_name()!="headless":
        check(resolution.item_count==display.available_resolutions.size(),"Resolution dropdown differs from active monitor modes")
        check(display.available_resolutions.has(DisplayServer.screen_get_size(DisplayServer.window_get_current_screen())),"Desktop mode missing")
        resolution.item_selected.emit(0)
        check(display.window_resolution in display.available_resolutions,"Unsupported resolution selected")
    else:check(resolution.disabled,"Unverified resolutions offered headlessly")
    title._on_settings_closed()
    var config := ConfigFile.new()
    check(config.load(loop.PREFERENCES) == OK, "Preferences were not saved")
    check(config.get_value("display", "resolution") == display.window_resolution, "Monitor resolution did not persist")
    check(config.get_value("graphics", "msaa") == 3 and config.get_value("graphics", "anisotropy") == 4 and config.get_value("graphics", "fxaa") == display.fxaa, "Graphics preferences did not persist")
    check(is_equal_approx(config.get_value("graphics", "render_scale"),1.5) and config.get_value("display", "frame_limit") == 0 and config.get_value("display", "vsync") == true, "Scale/frame preferences did not persist")
    if not output.is_empty() and DisplayServer.get_name() != "headless":
        title._on_settings_pressed()
        await RenderingServer.frame_post_draw
        var capture := root.get_texture().get_image()
        if root.use_hdr_2d:
            capture.convert(Image.FORMAT_RGBA8)
            capture.linear_to_srgb()
        capture.save_png(output.path_join("settings.png"))
        title.settings.hide()
    await root.get_node("SceneManager").retire_rendered_node(title)
    loop.paused = true
    # AA is applied to 3D only. It cannot change the movie's authored geometry.
    loop.active_movie = {"args":{"asset":"opening_movie","frames":0}}
    if DisplayServer.get_name() != "headless":
        var fixture := VideoStreamTheora.new()
        fixture.file = "res://.cache/pack-fixtures/movie.ogv"
        check(FileAccess.file_exists(fixture.file), "Generate the synthetic blue movie fixture described in BOOT_RUNTIME.md")
        assets.opening_movie = fixture
    for dimensions in [Vector2i(3840,2160),Vector2i(1920,1200),Vector2i(3440,1440),Vector2i(900,1200),Vector2i(1237,811)]:
        var viewport := SubViewport.new()
        viewport.size = dimensions
        viewport.render_target_update_mode = SubViewport.UPDATE_ALWAYS
        root.add_child(viewport)
        var movie: Control = load("res://scenes/movie/boot.tscn").instantiate()
        viewport.add_child(movie)
        await process_frame
        await process_frame
        if DisplayServer.get_name() != "headless":await create_timer(0.2).timeout
        var rectangle: Rect2 = movie.player.get_global_rect()
        var expected_width := minf(dimensions.x, dimensions.y * 4.0 / 3.0)
        var expected_height := expected_width * 3.0 / 4.0
        check(absf(rectangle.size.x - expected_width) <= 2 and absf(rectangle.size.y - expected_height) <= 2, "Movie was cropped or stretched at " + str(dimensions) + ": " + str(rectangle))
        check(absf(rectangle.get_center().x - dimensions.x / 2.0) <= 2 and absf(rectangle.get_center().y - dimensions.y / 2.0) <= 2, "Movie is not centered at " + str(dimensions))
        if DisplayServer.get_name() != "headless":
            await RenderingServer.frame_post_draw
            var image := viewport.get_texture().get_image()
            check(image.get_pixel(dimensions.x / 2,dimensions.y / 2).b > 0.5, "Movie content is missing from the center")
            if dimensions.x * 3 != dimensions.y * 4:check(image.get_pixel(0,0).get_luminance() < 0.01, "Movie bars are not black")
            if not output.is_empty():image.save_png(output.path_join("movie-%dx%d.png" % [dimensions.x,dimensions.y]))
        await root.get_node("SceneManager").retire_rendered_node(viewport)
    loop.active_movie = {}
    # Restore the user's preferences even when a check failed.
    if had_preferences:
        var file := FileAccess.open(loop.PREFERENCES, FileAccess.WRITE)
        file.store_buffer(saved_preferences)
        file.close()
    else:DirAccess.remove_absolute(ProjectSettings.globalize_path(loop.PREFERENCES))
    if failures.is_empty():print("XENO_DISPLAY_PASS: Settings, native AA/aniso, monitor resolutions, persistence and 4:3 movies at 4K/16:10/ultrawide/portrait")
    quit(0 if failures.is_empty() else 1)
