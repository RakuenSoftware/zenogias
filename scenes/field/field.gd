extends Node3D
## Disc asset binding only. Shared WoL flows execute every translated event.
const Field=preload("res://addons/wol_engine/runtime/world/field_scene.gd")
var field: Node3D
var document: Dictionary = {}
var special_animations: Dictionary = {}
var textures: Dictionary = {}
var rig_plans: Dictionary = {}

func _ready() -> void:
    # Present the scene after its first native camera update, never from the
    # default camera at the world origin while initialization is pending.
    visible = false
    var content: Dictionary = XenogearsAssets.field_content(TitleLoop.field_id)
    if content.is_empty():TitleLoop.field_failed("Missing installed field " + str(TitleLoop.field_id));return
    document = content.document
    textures = content.textures
    field = Field.new()
    add_child(field)
    var result: Error = field.load_field(document,content.textures)
    if result != OK:TitleLoop.field_failed("Cannot construct installed field: " + error_string(result));return
    # Retail fields start with player movement available; authored FE54/FE53
    # events then disable/enable it for their own cinematics.
    field.control_enabled = true
    var lighting: Dictionary = document.get("lighting",{})
    if lighting.has("ambient"):field.present_command({"type":"environment.ambient","args":{"color":lighting.ambient}})
    for light: Dictionary in lighting.get("lights",[]):field.present_command({"type":"lighting.directional","args":light})
    field.dialogue_font = XenogearsAssets.font_asset("dialogue")
    if document.has("shadow"):
        field.shadow_texture = content.textures[document.shadow.texture]
        field.shadow_size = Vector2(document.shadow.size[0],document.shadow.size[1])
    for name in document.get("particle_shapes",{}):
        var shape: Dictionary = document.particle_shapes[name].duplicate(true)
        shape.texture = content.textures[shape.texture]
        field.particle_shapes[name] = shape
    field.command_completed.connect(TitleLoop.field_command_completed)
    # Retail field vertices already contain their lighting.
    for material: StandardMaterial3D in field.materials:material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
    DisplaySettings.apply_graphics()
    TitleLoop.field_ready(self)

func prepare_for_presentation() -> void:
    if field==null or not TitleLoop.failure.is_empty():return
    var was_paused := TitleLoop.paused
    var was_processing := field.is_physics_processing()
    TitleLoop.paused = true
    field.set_physics_process(false)
    # Prepare the first presentation sample under the shared loading overlay.
    # The next event tick consumes this sample rather than advancing it twice.
    field.advance_presentation()
    TitleLoop.presentation_prepared = true
    visible = true
    if DisplayServer.get_name()!="headless":
        await RenderingServer.frame_post_draw
        await RenderingServer.frame_post_draw
    else:await get_tree().process_frame
    field.reset_physics_interpolation()
    field.set_physics_process(was_processing)
    TitleLoop.paused = was_paused

func present_command(command: Dictionary) -> Error:
    var args: Dictionary = command.args
    var actor: String = str(args.get("actor",""))
    match command.type:
        "actor.rig":
            var content: Dictionary = XenogearsAssets.rig_content(args.asset)
            if content.is_empty():return ERR_FILE_MISSING_DEPENDENCIES
            rig_plans[actor] = content.plans
            var result: Error = field.set_rig(actor,content.scene)
            if result!=OK:return result
            return field.present_command({"type":"rig.animation","args":{"actor":actor,"clips":content.plans["0"].clips,"loop":content.plans["0"].loop}})
        "rig.animation":
            var plan: Dictionary = rig_plans.get(actor,{}).get(str(int(args.animation)),{})
            if plan.is_empty():return ERR_FILE_MISSING_DEPENDENCIES
            var native: Dictionary = command.duplicate(true)
            native.args = {"actor":actor,"clips":plan.clips,"loop":plan.loop}
            return field.present_command(native)
        "textures.patch":
            if not document.get("texture_patches",{}).has(args.patch):return ERR_FILE_MISSING_DEPENDENCIES
            var patch: Dictionary = document.get("texture_patches",{}).get(args.patch,{})
            var replacements: Dictionary = {}
            for key in patch:replacements[key] = textures[patch[key]]
            return field.present_command({"type":"textures.patch","args":{"textures":replacements}})
        "actor.character","actor.sprite","actor.special_animation":
            var identifier: String
            if command.type=="actor.character":
                if int(args.asset)!=0:return ERR_UNAVAILABLE
                identifier = "fei"
            elif command.type=="actor.sprite":identifier = "field-"+str(TitleLoop.field_id)+"-"+str(int(args.asset))
            else:identifier = "special-"+str(int(args.asset))
            var content: Dictionary = XenogearsAssets.character_content(identifier)
            if content.is_empty():return ERR_FILE_MISSING_DEPENDENCIES
            var result: Error = field.set_character(actor,content.definition,content.images,"special." if command.type=="actor.special_animation" else "")
            if result != OK:return result
            if command.type=="actor.character" and actor=="1" and not document.entries.is_empty():
                if TitleLoop.field_entry>=document.entries.size():return ERR_INVALID_DATA
                var entry: Dictionary = document.entries[TitleLoop.field_entry]
                field.actors[actor].position = Vector3(entry.position[0],entry.position[1],entry.position[2])
                return field.attach_player(actor,document.walkmeshes[int(entry.layer)])
            return OK
        _:return field.present_command(command)

func _unhandled_input(event: InputEvent) -> void:
    if TitleLoop.paused:return
    if event.is_action_pressed("ui_accept"):
        if field.dialogues.is_empty():field.request_interaction()
        else:field.advance_dialogue()
        get_viewport().set_input_as_handled()
    elif not field.dialogues.is_empty() and (event.is_action_pressed("ui_up") or event.is_action_pressed("ui_down")):
        field.select_dialogue(-1 if event.is_action_pressed("ui_up") else 1)
        get_viewport().set_input_as_handled()

