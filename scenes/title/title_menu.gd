extends Control
## Original US menu glyphs in the title's 320x224 coordinate space.

const POSITIONS := [Vector2(69, 160), Vector2(74, 179), Vector2(75, 199), Vector2(213, 199)]
const ORBS := [Vector2(60, 157), Vector2(65, 176), Vector2(66, 196), Vector2(204, 196)]
const CURSORS := [Vector2(67, 130), Vector2(72, 149), Vector2(73, 169), Vector2(211, 169)]
const LABELS := ["new_game", "continue", "sound", "settings"]
var selected := 0
var reveal_ticks := 0


func _ready() -> void:
    resized.connect(_layout_buttons)
    for index in get_child_count():
        var button: Button = get_child(index)
        button.focus_entered.connect(func() -> void:
            selected = index
            queue_redraw())
        button.mouse_entered.connect(button.grab_focus)
    _layout_buttons()


func _physics_process(_delta: float) -> void:
    if reveal_ticks < 8:
        reveal_ticks += 1
        queue_redraw()
    else:
        set_physics_process(false)


func _layout_buttons() -> void:
    var factor := size / Vector2(320, 224)
    for index in get_child_count():
        var button: Button = get_child(index)
        button.position = (POSITIONS[index] - Vector2(10, 4)) * factor
        button.size = Vector2(80, 17) * factor
    queue_redraw()


func _draw() -> void:
    var factor := size / Vector2(320, 224)
    # Retail ordering-table insertion draws the pointer/orbs behind the letters.
    var cursor: Texture2D = XenogearsAssets.menu_textures.get("cursor")
    if cursor != null and reveal_ticks >= 8:
        draw_texture_rect(cursor, Rect2(CURSORS[selected] * factor, XenogearsAssets.menu_sizes.cursor * factor), false)
    for index in LABELS.size():
        if reveal_ticks < 8 and (index == 3 or 2 - index >= 1 + reveal_ticks / 2):
            continue
        var orb: Texture2D = XenogearsAssets.menu_textures.get("orb_selected" if selected == index else "orb")
        if orb != null:
            draw_texture_rect(orb, Rect2(ORBS[index] * factor, XenogearsAssets.menu_sizes.orb * factor), false)
    for index in LABELS.size():
        if reveal_ticks < 8 and (index == 3 or 2 - index >= reveal_ticks / 2):
            continue
        var label: Texture2D = XenogearsAssets.menu_textures.get(LABELS[index])
        if label != null:
            draw_texture_rect(label, Rect2(POSITIONS[index] * factor, XenogearsAssets.menu_sizes[LABELS[index]] * factor), false)
