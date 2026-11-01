extends Control
## Original movie playback; transitions use the engine's one SceneManager.

@export_enum("wol", "boot", "opening", "stars") var movie := "boot"
@onready var player: VideoStreamPlayer = $Frame/Aspect/Player
@onready var message: Label = $Message
var leaving := false


func _ready() -> void:
    if not XenogearsAssets.failure.is_empty():
        message.text = XenogearsAssets.failure
        message.show()
        return
    if movie == "wol":
        player.hide()
        $Brand.show()
        await get_tree().create_timer(3.1).timeout
        _on_finished()
        return
    player.stream = XenogearsAssets.get(movie + "_movie")
    player.finished.connect(_on_finished)
    player.play()


func _unhandled_input(event: InputEvent) -> void:
    if leaving or event.is_echo() or not XenogearsAssets.failure.is_empty():
        return
    if event.is_action_pressed("ui_accept") or (event is InputEventJoypadButton and event.pressed and event.button_index == JOY_BUTTON_START):
        get_viewport().set_input_as_handled()
        _on_finished()


func _on_finished() -> void:
    if leaving:
        return
    leaving = true
    player.stop()
    var destination := "res://scenes/title/title.tscn"
    if movie == "wol":
        destination = "res://scenes/movie/boot.tscn"
    elif movie == "boot":
        destination = "res://scenes/movie/opening.tscn"
    SceneManager.change_scene(destination)
