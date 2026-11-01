extends Control
## Retail title choices and a 601-tick attract timeout; no movie on New Game.

@onready var picture: TextureRect = $Frame/Aspect/Content/Picture
@onready var menu: VBoxContainer = $Frame/Aspect/Content/Menu
@onready var dialog: AcceptDialog = $Notice
@onready var sound: ConfirmationDialog = $Sound
var idle_ticks := 0
var leaving := false


func _ready() -> void:
    picture.texture = XenogearsAssets.title_texture
    menu.get_node("NewGame").pressed.connect(_on_new_game_pressed)
    menu.get_node("Continue").pressed.connect(_on_continue_pressed)
    menu.get_node("Sound").pressed.connect(_on_sound_pressed)
    for button: Button in menu.get_children():
        button.focus_entered.connect(_on_menu_focus_changed)
    menu.get_node("NewGame").grab_focus()
    dialog.confirmed.connect(_on_notice_closed)
    dialog.canceled.connect(_on_notice_closed)
    sound.confirmed.connect(_on_sound_confirmed)
    sound.canceled.connect(_on_sound_closed)
    $Sound/Choice.select(0 if TitleLoop.stereo else 1)


func _physics_process(_delta: float) -> void:
    if leaving or dialog.visible or sound.visible:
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
    $Sound/Choice.select(0 if TitleLoop.stereo else 1)
    sound.popup_centered()


func _on_sound_confirmed() -> void:
    TitleLoop.stereo = $Sound/Choice.selected == 0
    TitleLoop.sound_width.pan_pullout = 1.0 if TitleLoop.stereo else 0.0
    _on_sound_closed()


func _on_sound_closed() -> void:
    idle_ticks = 0
    menu.get_node("Sound").grab_focus()
