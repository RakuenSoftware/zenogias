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
    $Settings/Options/Packs.multi_selected.connect(_on_pack_selection)
    $Settings/Options/PackOrder/Up.pressed.connect(_move_pack.bind(-1))
    $Settings/Options/PackOrder/Down.pressed.connect(_move_pack.bind(1))
    $Settings/Options/PackOrder/Install.pressed.connect(func() -> void: $PackPicker.popup_centered_ratio(0.75))
    $PackPicker.file_selected.connect(_install_pack)
    settings.confirmed.connect(_on_settings_closed)
    settings.canceled.connect(_on_settings_closed)
    $Settings/Options/Fullscreen.toggled.connect(_on_fullscreen_toggled)
    $Settings/Options/Volume.value_changed.connect(_on_volume_changed)
    $Settings/Options/Filter.toggled.connect(_on_filter_toggled)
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
    if TitleLoop.pending_handoff:
        TitleLoop.pending_handoff = false
        show_gameplay_boundary()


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

func show_gameplay_boundary() -> void:
    dialog.title = "New Game"
    dialog.dialog_text = "Gameplay is not yet available in this demo."
    dialog.popup_centered()
    TitleLoop.paused = true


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


func _on_settings_pressed() -> void:
    TitleLoop.menu_activity()
    $Settings/Options/Fullscreen.set_pressed_no_signal(DisplayServer.window_get_mode() == DisplayServer.WINDOW_MODE_FULLSCREEN)
    $Settings/Options/Volume.set_value_no_signal(TitleLoop.volume * 100.0)
    $Settings/Options/Filter.set_pressed_no_signal(TitleLoop.smooth_menu)
    _refresh_packs()
    settings.popup_centered()
    TitleLoop.paused = true
    $Settings/Options/Fullscreen.grab_focus()


func _on_fullscreen_toggled(enabled: bool) -> void:
    TitleLoop.fullscreen = enabled
    DisplayServer.window_set_mode(DisplayServer.WINDOW_MODE_FULLSCREEN if enabled else DisplayServer.WINDOW_MODE_WINDOWED)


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
    var list: ItemList = $Settings/Options/Packs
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
    $Settings/Options/PackStatus.text = "No content packs installed." if ordered.is_empty() else "Select packs to enable them."
    if not XenogearsAssets.pack_errors.is_empty():$Settings/Options/PackStatus.text = "\n".join(XenogearsAssets.pack_errors)

func _on_pack_selection(_index: int, _selected: bool) -> void:
    var list: ItemList = $Settings/Options/Packs
    var ids: Array[String] = []
    for index in list.get_selected_items():ids.append(str(list.get_item_metadata(index)))
    XenogearsAssets.set_enabled_packs(ids)
    picture.texture = XenogearsAssets.title_texture
    menu.queue_redraw()
    TitleLoop.save_preferences()

func _move_pack(direction: int) -> void:
    var list: ItemList = $Settings/Options/Packs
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
    $Settings/Options/PackOrder/Install.disabled = true
    $Settings/Options/PackStatus.text = "Installing content pack…"
    pack_worker = Thread.new()
    pack_worker.start(func() -> Dictionary:
        var output: Array = []
        var code := OS.execute(python, [script, path, "--output", destination], output, true)
        return {"code": code, "output": "\n".join(output)})

func _process(_delta: float) -> void:
    if pack_worker == null or pack_worker.is_alive():return
    var result: Dictionary = pack_worker.wait_to_finish()
    pack_worker = null
    $Settings/Options/PackOrder/Install.disabled = false
    _refresh_packs()
    if result.code != 0:$Settings/Options/PackStatus.text = str(result.output).right(1000)

func _exit_tree() -> void:
    if pack_worker != null and pack_worker.is_started():pack_worker.wait_to_finish()
