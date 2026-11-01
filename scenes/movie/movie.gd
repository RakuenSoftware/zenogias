extends Control
## Movie view only: translated engine events own playback sequencing.
@onready var player: VideoStreamPlayer = $Frame/Aspect/Player
@onready var message: Label = $Message
var leaving := false
var frame_limit := 0

func _ready() -> void:
    if not XenogearsAssets.failure.is_empty():
        message.text = XenogearsAssets.failure
        message.show()
        return
    var command: Dictionary = TitleLoop.active_movie
    if command.is_empty():return
    var asset: String = command.args.get("asset", "opening_movie")
    player.stream = XenogearsAssets.get(asset)
    frame_limit = int(command.args.get("frames", 0))
    player.finished.connect(_on_finished)
    player.play()

func _physics_process(_delta: float) -> void:
    if frame_limit > 0 and player.stream_position * 15.0 >= frame_limit:_on_finished()

func _unhandled_input(event: InputEvent) -> void:
    if leaving or event.is_echo() or not XenogearsAssets.failure.is_empty():return
    if event.is_action_pressed("ui_accept") or (event is InputEventJoypadButton and event.pressed and event.button_index == JOY_BUTTON_START):
        get_viewport().set_input_as_handled()
        _on_finished()

func _on_finished() -> void:
    if leaving:return
    leaving = true
    player.stop()
    TitleLoop.movie_finished()
