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
    var identifier: Variant = TitleLoop.field_id
    var battle: bool = not TitleLoop.battle_request.is_empty()
    if battle:identifier = "battle."+str(TitleLoop.field_id)+"."+str(int(TitleLoop.battle_request.asset))
    var content: Dictionary = XenogearsAssets.field_content(identifier)
    if content.is_empty():TitleLoop.field_failed("Missing installed field " + str(TitleLoop.field_id));return
    document = content.document
    textures = content.textures
    field = Field.new()
    add_child(field)
    var result: Error = field.load_field(document,content.textures)
    if result != OK:TitleLoop.field_failed("Cannot construct installed field: " + error_string(result));return
    # Retail fields start with player movement available; authored FE54/FE53
    # events then disable/enable it for their own cinematics.
    field.control_enabled = not battle
    var lighting: Dictionary = document.get("lighting",{})
    if lighting.has("ambient"):field.present_command({"type":"environment.ambient","args":{"color":lighting.ambient,"color_space":lighting.get("color_space","")}})
    for light: Dictionary in lighting.get("lights",[]):field.present_command({"type":"lighting.directional","args":light})
    if battle:
        field.present_command({"type":"camera.script","args":{"enabled":true}})
        field.present_command({"type":"environment.ambient","args":{"color":[1,1,1]}})
        field.camera.set_frustum(224.0*0.05/512.0,Vector2(0,68.0*0.05/512.0),0.05,2000)
        for component: String in ["eye","target"]:
            var point: Array = document.camera[component]
            field.present_command({"type":"camera.snap","args":{"component":component,"destination":{"x":point[0],"y":point[1],"z":point[2]}}})
        for combatant: Dictionary in document.combatants:
            var actor := str(int(combatant.id))
            var rig: Dictionary = XenogearsAssets.rig_content(combatant.rig)
            if rig.is_empty() or field.set_rig(actor,rig.scene)!=OK:TitleLoop.field_failed("Missing opening battle rig: "+combatant.rig);return
            field.present_command({"type":"rig.animation","args":{"actor":actor,"clips":rig.plans["0"].clips,"loop":true}})
            field.present_command({"type":"actor.face_actor","args":{"actor":actor,"target":str(int(combatant.target))}})
        for character: Dictionary in document.get("characters",[]):
            var actor := str(int(character.id))
            var sprite_content: Dictionary = XenogearsAssets.character_content(character.asset)
            if sprite_content.is_empty() or field.set_character(actor,sprite_content.definition,sprite_content.images)!=OK:TitleLoop.field_failed("Missing opening battle character: "+str(character.asset));return
            field.present_command({"type":"actor.face","args":{"actor":actor,"radians":0.0}})
            field.present_command({"type":"actor.animation","args":{"actor":actor,"animation":1}})
        var effect_assets: Dictionary = {}
        for particle: Dictionary in document.get("effect_actors",[]):
            var key: String = particle.effect_asset
            if not effect_assets.has(key):effect_assets[key] = XenogearsAssets.character_content(key)
            var sprite: Dictionary = effect_assets[key]
            var actor := str(int(particle.id))
            if sprite.is_empty() or field.set_character(actor,sprite.definition,sprite.images)!=OK:TitleLoop.field_failed("Missing opening battle particle asset: "+key);return
            field.present_command({"type":"actor.visible","args":{"actor":actor,"visible":false}})
    field.dialogue_font = XenogearsAssets.font_asset("dialogue")
    if document.has("shadow"):
        field.shadow_texture = content.textures[document.shadow.texture]
        field.shadow_size = Vector2(document.shadow.size[0],document.shadow.size[1])
    for name in document.get("particle_shapes",{}):
        var shape: Dictionary = document.particle_shapes[name].duplicate(true)
        shape.texture = content.textures[shape.texture]
        field.particle_shapes[name] = shape
    for emitter: Dictionary in document.get("ambient_particles",[]):
        field.present_command({"type":"particles.reset","args":{"actor":emitter.actor,"attachment":emitter.actor}})
        field.present_command({"type":"particles.bank","args":{"bank":0,"count":emitter.count,"values":[emitter.delay,emitter.emission_ticks]}})
        field.present_command({"type":"particles.parameters","args":emitter})
        field.present_command({"type":"particles.start","args":{"actor":emitter.actor}})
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
    var warm_particles: Array[Dictionary] = []
    if DisplayServer.get_name()!="headless":
        for particle: Dictionary in document.get("effect_actors",[]):
            var actor := str(int(particle.id))
            warm_particles.append({"actor":actor,"position":field.actors[actor].position,"visible":field.actors[actor].visible})
            field.actors[actor].position = field.camera_target
            field.actors[actor].visible = true
            field.present_command({"type":"sprite.style","args":{"actor":actor,"blend":"add","color":[0,0,0,0]}})
    if DisplayServer.get_name()!="headless":
        await RenderingServer.frame_post_draw
        await RenderingServer.frame_post_draw
    else:await get_tree().process_frame
    for particle: Dictionary in warm_particles:
        field.actors[particle.actor].position = particle.position
        field.actors[particle.actor].visible = particle.visible
        field.present_command({"type":"sprite.style","args":{"actor":particle.actor,"color":[1,1,1,1]}})
    field.reset_physics_interpolation()
    field.set_physics_process(was_processing)
    TitleLoop.paused = was_paused

func present_command(command: Dictionary) -> Error:
    var args: Dictionary = command.args
    var actor: String = str(args.get("actor",""))
    match command.type:
        "dialogue.portrait":
            if args.get("clear",false):return field.present_command(command)
            var native: Dictionary = command.duplicate(true)
            for side: String in ["left","right"]:
                var path: String = XenogearsAssets.resolved_assets.get("graphics/dialogue.portrait."+str(int(args.character))+"."+side,"")
                if path.is_empty():return ERR_FILE_MISSING_DEPENDENCIES
                var image := Image.load_from_file(path)
                if image==null:return ERR_FILE_CORRUPT
                native.args[side] = ImageTexture.create_from_image(image)
            native.args["mirror_right"] = true
            return field.present_command(native)
        "dialogue.open":
            var native: Dictionary = command.duplicate(true)
            var style: Dictionary = args.get("style",{}).duplicate(true)
            var flags: int = int(args.get("flags",0))
            if not TitleLoop.battle_request.is_empty():
                if flags==0:flags=int(style.get("flags",496))
                var has_portrait: bool = field.dialogue_portraits.has(actor) and (flags&2)==0
                var width: int = int(style.get("width",16))*12+(88 if has_portrait else 24)
                style["width"] = width
                style["height_pixels"] = mini(4,int(style.get("height",8)))*13+20
                if int(style.get("x",32767))==32767:style["x"] = 160-width/2
                if int(style.get("y",32767))==32767:style["y"] = 140 if flags&4 else 16
                native.args["portrait_side"] = "right" if flags&1 else "left"
                native.args["show_portrait"] = has_portrait
            else:
                flags = (int(style.get("flags",0))&0xff00)|flags if flags!=0 else int(style.get("flags",0))
                native.args["frameless"] = (flags&0x40)!=0
                var anchor: String = str(args.get("anchor",actor))
                var portrait_actor: String = anchor if args.get("copy_portrait",false) else actor
                var has_portrait: bool = field.dialogue_portraits.has(portrait_actor) and (flags&2)==0
                var dimensions: Dictionary = args.message.get("dimensions",{})
                var columns: int = int(style.get("width",0))
                if columns==0:columns=int(dimensions.get("width",68))
                var lines: int = int(style.get("height",0))
                if lines==0:lines=int(dimensions.get("height",4))
                var point := Vector2(160,112)
                if field.actors.has(anchor):
                    point = field.camera.unproject_position(field.actors[anchor].global_position+Vector3.UP)
                    point *= Vector2(320,224)/get_viewport().get_visible_rect().size
                var display_mode: int = (flags>>4)&3
                var top: bool = display_mode==1 or (display_mode==0 and point.y>112)
                if has_portrait:
                    columns=maxi(24,columns)+17
                    lines=4
                var width: int = columns*4+16
                var x: float = clampf(point.x-width/2.0,12,308-width)
                var y: float = point.y-lines*14-36 if top else point.y+48
                if has_portrait:y=16 if top else 148
                if int(args.get("mode",0))==3:y=20 if top else 148
                y=clampf(y,16,204-lines*14)
                if int(style.get("x",0))!=0:x=float(style.x)
                if int(style.get("y",0))!=0:y=float(style.y)
                style["x"] = x
                style["y"] = y-8
                style["width"] = width
                style["height_pixels"] = lines*14+16
                native.args["show_portrait"] = has_portrait
                native.args["portrait_side"] = "right" if flags&4 else "left"
            native.args["style"] = style
            return field.present_command(native)
        "actor.rig":
            var content: Dictionary = XenogearsAssets.rig_content(args.asset)
            if content.is_empty():return ERR_FILE_MISSING_DEPENDENCIES
            rig_plans[actor] = content.plans
            var result: Error = field.set_rig(actor,content.scene)
            if result!=OK:return result
            return field.present_command({"type":"rig.animation","args":{"actor":actor,"clips":content.plans["0"].clips,"loop":content.plans["0"].loop}})
        "rig.animation":
            if args.has("clips"):return field.present_command(command)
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
                if int(args.asset) not in [0,2]:return ERR_UNAVAILABLE
                identifier = document.get("character_assets",{}).get(str(int(args.asset)),"fei" if int(args.asset)==0 else "citan")
            elif command.type=="actor.sprite":
                identifier = "field-"+str(TitleLoop.field_id)+"-"+str(int(args.asset))
                if int(args.get("variant",0))!=0:identifier += "-variant-"+str(int(args.variant))
            else:identifier = "special-"+str(int(args.asset))
            var content: Dictionary = XenogearsAssets.character_content(identifier)
            if content.is_empty():return ERR_FILE_MISSING_DEPENDENCIES
            var definition: Dictionary = content.definition.duplicate(true)
            definition["anchor_depth_bias"] = 0.125
            definition["ground_origin"] = true
            definition["camera_facing"] = true
            var result: Error = field.set_character(actor,definition,content.images,"special." if command.type=="actor.special_animation" else "")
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

