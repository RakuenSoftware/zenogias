extends Control
## Retail menu presentation; translated shared-engine events own its lifecycle.

@onready var picture: TextureRect = $Frame/Aspect/Content/Picture
@onready var menu: Control = $Frame/Aspect/Content/Menu
@onready var dialog: AcceptDialog = $Notice
@onready var sound: ConfirmationDialog = $Sound
@onready var settings: AcceptDialog = $Settings
var menu_was_visible := false
var fade_tween: Tween
var pack_worker: Thread


func _ready() -> void:
    picture.texture = XenogearsAssets.title_texture
    menu.get_node("NewGame").pressed.connect(_on_new_game_pressed)
    menu.get_node("Continue").pressed.connect(_on_continue_pressed)
    menu.get_node("Sound").pressed.connect(_on_sound_pressed)
    menu.get_node("Settings").pressed.connect(_on_settings_pressed)
    $Settings/Scroll/Options/Packs.multi_selected.connect(_on_pack_selection)
    $Settings/Scroll/Options/PackOrder/Up.pressed.connect(_move_pack.bind(-1))
    $Settings/Scroll/Options/PackOrder/Down.pressed.connect(_move_pack.bind(1))
    $Settings/Scroll/Options/PackOrder/Install.pressed.connect(func() -> void: $PackPicker.popup_centered_ratio(0.75))
    $PackPicker.file_selected.connect(_install_pack)
    settings.confirmed.connect(_on_settings_closed)
    settings.canceled.connect(_on_settings_closed)
    $Settings/Scroll/Options/Fullscreen.toggled.connect(_on_fullscreen_toggled)
    $Settings/Scroll/Options/Volume.value_changed.connect(_on_volume_changed)
    $Settings/Scroll/Options/Filter.toggled.connect(_on_filter_toggled)
    var graphics := $Settings/Scroll/Options/Graphics
    graphics.get_node("FXAA").disabled = not TitleLoop.supports_fxaa
    graphics.get_node("FXAALabel").visible = TitleLoop.supports_fxaa
    graphics.get_node("FXAA").visible = TitleLoop.supports_fxaa
    graphics.get_node("MSAA").item_selected.connect(func(value: int) -> void: TitleLoop.msaa = value; TitleLoop.apply_graphics())
    graphics.get_node("Anisotropy").item_selected.connect(func(value: int) -> void: TitleLoop.anisotropy = value; TitleLoop.apply_graphics())
    graphics.get_node("FXAA").toggled.connect(func(value: bool) -> void: TitleLoop.fxaa = value; TitleLoop.apply_graphics())
    graphics.get_node("TextureFilter").item_selected.connect(func(value: int) -> void: TitleLoop.smooth_field = value == 1; TitleLoop.apply_graphics())
    graphics.get_node("RenderScale").value_changed.connect(func(value: float) -> void: TitleLoop.render_scale = value / 100.0; TitleLoop.apply_graphics())
    graphics.get_node("FrameLimit").item_selected.connect(func(index: int) -> void:
        TitleLoop.frame_limit = graphics.get_node("FrameLimit").get_item_id(index)
        TitleLoop.update_display_rate())
    TitleLoop.display_rates_changed.connect(_refresh_frame_rates)
    _refresh_frame_rates()
    graphics.get_node("Preset").item_selected.connect(_on_resolution_preset)
    graphics.get_node("Resolution/Apply").pressed.connect(_on_resolution_applied)
    graphics.get_node("Screen").item_selected.connect(func(value: int) -> void: TitleLoop.display_screen = value; TitleLoop.apply_display())
    menu.texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR if TitleLoop.smooth_menu else CanvasItem.TEXTURE_FILTER_NEAREST
    for button: Button in menu.get_children():
        button.focus_entered.connect(_on_menu_focus_changed)
    menu.visible = false
    picture.material = null
    dialog.confirmed.connect(_on_notice_closed)
    dialog.canceled.connect(_on_notice_closed)
    sound.confirmed.connect(_on_sound_confirmed)
    sound.canceled.connect(_on_sound_closed)
    $Sound/Choice.select(TitleLoop.sound_mode)


func set_menu_visible(enabled: bool) -> void:
    if menu_was_visible == enabled:return
    menu_was_visible = enabled
    menu.visible = enabled
    picture.material = $BackdropMaterialHolder.material if enabled else null
    if enabled:
        menu.reveal_ticks = 0
        menu.set_physics_process(true)
        menu.get_node("Continue").grab_focus()

func fade_screen(direction: String, ticks: int) -> void:
    if fade_tween != null:fade_tween.kill()
    fade_tween = create_tween()
    fade_tween.tween_property($Fade, "color:a", 0.0 if direction == "in" else 1.0, ticks / 60.0)

func _on_menu_focus_changed() -> void:
    TitleLoop.menu_activity()


func _on_new_game_pressed() -> void:
    TitleLoop.menu_activity()
    TitleLoop.menu_selected(0)


func _on_continue_pressed() -> void:
    TitleLoop.menu_activity()
    dialog.title = "Continue"
    dialog.dialog_text = "No saved games."
    dialog.popup_centered()
    TitleLoop.paused = true


func _on_notice_closed() -> void:
    TitleLoop.paused = false
    TitleLoop.menu_activity()
    menu.get_node("NewGame" if dialog.title == "New Game" else "Continue").grab_focus()


func _on_sound_pressed() -> void:
    TitleLoop.menu_activity()
    $Sound/Choice.select(TitleLoop.sound_mode)
    sound.popup_centered()
    TitleLoop.paused = true


func _on_sound_confirmed() -> void:
    TitleLoop.sound_mode = $Sound/Choice.selected
    TitleLoop.apply_audio()
    TitleLoop.save_preferences()
    _on_sound_closed()


func _on_sound_closed() -> void:
    TitleLoop.paused = false
    TitleLoop.menu_activity()
    menu.get_node("Sound").grab_focus()


func _refresh_frame_rates() -> void:
    var choices: OptionButton = $Settings/Scroll/Options/Graphics/FrameLimit
    choices.clear()
    var refresh: float = TitleLoop.display_refresh
    choices.add_item("Match display (%.2f Hz)" % refresh if refresh > 0.0 else "Match display", 0)
    for rate in TitleLoop.available_frame_rates(refresh):
        if rate == 0:continue
        choices.add_item("30 FPS (Original)" if rate == 30 else "%d FPS" % rate, rate)
    choices.select(maxi(0, choices.get_item_index(TitleLoop.frame_limit)))


func _on_settings_pressed() -> void:
    TitleLoop.menu_activity()
    $Settings/Scroll/Options/Fullscreen.set_pressed_no_signal(DisplayServer.window_get_mode() == DisplayServer.WINDOW_MODE_FULLSCREEN)
    $Settings/Scroll/Options/Volume.set_value_no_signal(TitleLoop.volume * 100.0)
    $Settings/Scroll/Options/Filter.set_pressed_no_signal(TitleLoop.smooth_menu)
    var graphics := $Settings/Scroll/Options/Graphics
    graphics.get_node("MSAA").select(TitleLoop.msaa)
    graphics.get_node("Anisotropy").select(TitleLoop.anisotropy)
    graphics.get_node("FXAA").set_pressed_no_signal(TitleLoop.fxaa)
    graphics.get_node("TextureFilter").select(1 if TitleLoop.smooth_field else 0)
    graphics.get_node("RenderScale").set_value_no_signal(TitleLoop.render_scale * 100.0)
    _refresh_frame_rates()
    graphics.get_node("Resolution/Width").set_value_no_signal(TitleLoop.window_resolution.x)
    graphics.get_node("Resolution/Height").set_value_no_signal(TitleLoop.window_resolution.y)
    graphics.get_node("Preset").select(0)
    var screens: OptionButton = graphics.get_node("Screen")
    screens.clear()
    for index in DisplayServer.get_screen_count():
        var dimensions := DisplayServer.screen_get_size(index)
        screens.add_item("Display %d — %d × %d" % [index + 1, dimensions.x, dimensions.y])
    if screens.item_count > 0:screens.select(DisplayServer.window_get_current_screen())
    graphics.get_node("Preset").disabled = TitleLoop.fullscreen
    graphics.get_node("Resolution/Apply").disabled = TitleLoop.fullscreen
    graphics.get_node("Resolution/Width").editable = not TitleLoop.fullscreen
    graphics.get_node("Resolution/Height").editable = not TitleLoop.fullscreen
    _refresh_packs()
    settings.popup_centered_clamped(Vector2i(620, 600), 0.9)
    TitleLoop.paused = true
    $Settings/Scroll/Options/Fullscreen.grab_focus()


func _on_fullscreen_toggled(enabled: bool) -> void:
    TitleLoop.fullscreen = enabled
    TitleLoop.apply_display()
    var graphics := $Settings/Scroll/Options/Graphics
    graphics.get_node("Preset").disabled = enabled
    graphics.get_node("Resolution/Apply").disabled = enabled
    graphics.get_node("Resolution/Width").editable = not enabled
    graphics.get_node("Resolution/Height").editable = not enabled

func _on_resolution_preset(index: int) -> void:
    if index == 0:return
    var sizes := [Vector2i.ZERO, Vector2i(1280,720), Vector2i(1920,1080), Vector2i(1920,1200), Vector2i(2560,1440), Vector2i(2560,1600), Vector2i(3840,2160), Vector2i(3840,2400)]
    var dimensions: Vector2i = DisplayServer.screen_get_size(DisplayServer.window_get_current_screen()) if index == 8 else sizes[index]
    $Settings/Scroll/Options/Graphics/Resolution/Width.value = dimensions.x
    $Settings/Scroll/Options/Graphics/Resolution/Height.value = dimensions.y

func _on_resolution_applied() -> void:
    TitleLoop.window_resolution = Vector2i(int($Settings/Scroll/Options/Graphics/Resolution/Width.value), int($Settings/Scroll/Options/Graphics/Resolution/Height.value))
    TitleLoop.apply_display()
    TitleLoop.save_preferences()


func _on_volume_changed(value: float) -> void:
    TitleLoop.volume = value / 100.0
    TitleLoop.apply_audio()


func _on_filter_toggled(enabled: bool) -> void:
    TitleLoop.smooth_menu = enabled
    menu.texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR if enabled else CanvasItem.TEXTURE_FILTER_NEAREST


func _on_settings_closed() -> void:
    TitleLoop.paused = false
    TitleLoop.save_preferences()
    TitleLoop.menu_activity()
    menu.get_node("Settings").grab_focus()

func _refresh_packs() -> void:
    XenogearsAssets.scan_packs()
    var list: ItemList = $Settings/Scroll/Options/Packs
    list.clear()
    var ordered: Array[Dictionary] = []
    for id in XenogearsAssets.enabled_packs:
        for pack in XenogearsAssets.packs:
            if pack.id == id:ordered.append(pack)
    for pack in XenogearsAssets.packs:
        if not pack in ordered:ordered.append(pack)
    for pack in ordered:
        var index := list.item_count
        list.add_item(pack.name)
        list.set_item_metadata(index, pack.id)
        if pack.id in XenogearsAssets.enabled_packs:list.select(index, false)
    $Settings/Scroll/Options/PackStatus.text = "No content packs installed." if ordered.is_empty() else "Select packs to enable them."
    if not XenogearsAssets.pack_errors.is_empty():$Settings/Scroll/Options/PackStatus.text = "\n".join(XenogearsAssets.pack_errors)

func _on_pack_selection(_index: int, _selected: bool) -> void:
    var list: ItemList = $Settings/Scroll/Options/Packs
    var ids: Array[String] = []
    for index in list.get_selected_items():ids.append(str(list.get_item_metadata(index)))
    XenogearsAssets.set_enabled_packs(ids)
    picture.texture = XenogearsAssets.title_texture
    menu.queue_redraw()
    TitleLoop.save_preferences()

func _move_pack(direction: int) -> void:
    var list: ItemList = $Settings/Scroll/Options/Packs
    var selected := list.get_selected_items()
    if selected.is_empty():return
    var index := selected[0]
    var destination := clampi(index + direction, 0, list.item_count - 1)
    list.move_item(index, destination)
    _on_pack_selection(0, false)

func _install_pack(path: String) -> void:
    if pack_worker != null:return
    var script := ProjectSettings.globalize_path("res://import_pack.py")
    if not FileAccess.file_exists(script):script = OS.get_executable_path().get_base_dir().path_join("import_pack.py")
    var python := "python" if OS.get_name() == "Windows" else "python3"
    var destination := ProjectSettings.globalize_path(XenogearsAssets.pack_root)
    $Settings/Scroll/Options/PackOrder/Install.disabled = true
    $Settings/Scroll/Options/PackStatus.text = "Installing content pack…"
    pack_worker = Thread.new()
    pack_worker.start(func() -> Dictionary:
        var output: Array = []
        var code := OS.execute(python, [script, path, "--output", destination], output, true)
        return {"code": code, "output": "\n".join(output)})

func _process(_delta: float) -> void:
    if pack_worker == null or pack_worker.is_alive():return
    var result: Dictionary = pack_worker.wait_to_finish()
    pack_worker = null
    $Settings/Scroll/Options/PackOrder/Install.disabled = false
    _refresh_packs()
    if result.code != 0:$Settings/Scroll/Options/PackStatus.text = str(result.output).right(1000)

func _exit_tree() -> void:
    if pack_worker != null and pack_worker.is_started():pack_worker.wait_to_finish()
