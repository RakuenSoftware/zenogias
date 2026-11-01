extends Control
## Retail title choices and a 601-tick attract timeout; no movie on New Game.

@onready var picture: TextureRect = $Frame/Aspect/Content/Picture
@onready var menu: Control = $Frame/Aspect/Content/Menu
@onready var dialog: AcceptDialog = $Notice
@onready var sound: ConfirmationDialog = $Sound
@onready var settings: AcceptDialog = $Settings
var idle_ticks := 0
var leaving := false


func _ready() -> void:
    picture.texture = XenogearsAssets.title_texture
    menu.get_node("NewGame").pressed.connect(_on_new_game_pressed)
    menu.get_node("Continue").pressed.connect(_on_continue_pressed)
    menu.get_node("Sound").pressed.connect(_on_sound_pressed)
    menu.get_node("Settings").pressed.connect(_on_settings_pressed)
    settings.confirmed.connect(_on_settings_closed)
    settings.canceled.connect(_on_settings_closed)
    $Settings/Options/Fullscreen.toggled.connect(_on_fullscreen_toggled)
    $Settings/Options/Volume.value_changed.connect(_on_volume_changed)
    $Settings/Options/Filter.toggled.connect(_on_filter_toggled)
    menu.texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR if TitleLoop.smooth_menu else CanvasItem.TEXTURE_FILTER_NEAREST
    for button: Button in menu.get_children():
        button.focus_entered.connect(_on_menu_focus_changed)
    menu.get_node("Continue").grab_focus()
    dialog.confirmed.connect(_on_notice_closed)
    dialog.canceled.connect(_on_notice_closed)
    sound.confirmed.connect(_on_sound_confirmed)
    sound.canceled.connect(_on_sound_closed)
    $Sound/Choice.select(TitleLoop.sound_mode)


func _physics_process(_delta: float) -> void:
    if menu.reveal_ticks < 8 or leaving or dialog.visible or sound.visible or settings.visible:
        return
    idle_ticks += 1
    if idle_ticks > TitleLoop.MENU_IDLE_LIMIT:
        leaving = true
        var next_movie: String = TitleLoop.next_attract_movie
        TitleLoop.next_attract_movie = "opening" if next_movie == "stars" else "stars"
        SceneManager.change_scene("res://scenes/movie/" + next_movie + ".tscn")


func _input(event: InputEvent) -> void:
    # Retail resets on menu movement/confirm, rather than mouse motion.
    if event.is_action_pressed("ui_up") or event.is_action_pressed("ui_down") or event.is_action_pressed("ui_accept"):
        idle_ticks = 0


func _on_menu_focus_changed() -> void:
    idle_ticks = 0


func _on_new_game_pressed() -> void:
    idle_ticks = 0
    TitleLoop.new_game_requested.emit()
    # Keep this milestone's gameplay boundary explicit instead of substituting
    # the attract movie for a game-start implementation.
    dialog.title = "New Game"
    dialog.dialog_text = "Gameplay is not yet available in this demo."
    dialog.popup_centered()


func _on_continue_pressed() -> void:
    idle_ticks = 0
    dialog.title = "Continue"
    dialog.dialog_text = "No saved games."
    dialog.popup_centered()


func _on_notice_closed() -> void:
    idle_ticks = 0
    menu.get_node("NewGame" if dialog.title == "New Game" else "Continue").grab_focus()


func _on_sound_pressed() -> void:
    idle_ticks = 0
    $Sound/Choice.select(TitleLoop.sound_mode)
    sound.popup_centered()


func _on_sound_confirmed() -> void:
    TitleLoop.sound_mode = $Sound/Choice.selected
    TitleLoop.apply_audio()
    TitleLoop.save_preferences()
    _on_sound_closed()


func _on_sound_closed() -> void:
    idle_ticks = 0
    menu.get_node("Sound").grab_focus()


func _on_settings_pressed() -> void:
    idle_ticks = 0
    $Settings/Options/Fullscreen.set_pressed_no_signal(DisplayServer.window_get_mode() == DisplayServer.WINDOW_MODE_FULLSCREEN)
    $Settings/Options/Volume.set_value_no_signal(TitleLoop.volume * 100.0)
    $Settings/Options/Filter.set_pressed_no_signal(TitleLoop.smooth_menu)
    settings.popup_centered()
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
    TitleLoop.save_preferences()
    idle_ticks = 0
    menu.get_node("Settings").grab_focus()
