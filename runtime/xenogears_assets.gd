extends Node
## Installed content and formats belong to Xeno; the engine executes translated events.
var root_path := "res://assets/local/xenogears/"
var event_program: Dictionary = {}
var boot_movie: VideoStream
var opening_movie: VideoStream
var stars_movie: VideoStream
var title_texture: Texture2D
var menu_textures: Dictionary = {}
var menu_sizes: Dictionary = {}
var failure := ""
var pack_root := "user://packs/"
var packs: Array[Dictionary] = []
var enabled_packs: Array[String] = []
var pack_errors: Array[String] = []
var resolved_assets: Dictionary = {}
var asset_metadata: Dictionary = {}


func _ready() -> void:
    if FileAccess.file_exists("user://xenogears/manifest.json"):root_path = "user://xenogears/"
    reload_assets()

func reload_assets() -> void:
    failure = ""
    var manifest_path := root_path + "manifest.json"
    if not FileAccess.file_exists(manifest_path):
        failure = "Provide your US Xenogears Disc1 and Disc2 images to install the game content."
        return
    var manifest: Variant = JSON.parse_string(FileAccess.get_file_as_string(manifest_path))
    if not manifest is Dictionary or manifest.get("schema") != 4 or not manifest.get("assets") is Dictionary:
        failure = "The installation is invalid or needs updating. Reinstall your discs."
        return
    var content: String = manifest.get("content_dir", "")
    if not content.is_empty() and (content.get_base_dir() != "content" or content.get_file().length() != 32 or not content.get_file().is_valid_hex_number(false)):
        failure = "The installation content directory is invalid."
        return
    var source_root := root_path + (content + "/" if not content.is_empty() else "")
    var assets: Dictionary = manifest.assets
    for key in ["boot_movie", "opening_movie", "stars_movie", "title", "menu_new_game", "menu_continue", "menu_sound", "menu_settings", "menu_cursor", "menu_orb", "menu_orb_selected", "title_events"]:
        var record: Variant = assets.get(key)
        if not record is Dictionary or not record.get("file") is String:
            failure = "Invalid installed asset record: " + key
            return
        var filename: String = record.file
        if filename != filename.get_file() or not FileAccess.file_exists(source_root + filename):
            failure = "Missing installed asset: " + key
            return
    for key in assets:
        var record: Variant = assets[key]
        if not record is Dictionary or not record.get("file") is String or record.file != record.file.get_file() or not FileAccess.file_exists(source_root + record.file):
            failure = "Invalid installed content: " + str(key)
            return
        # Native content is verified before execution. Large archival originals
        # are checked by the importer; they are not read during the title loop.
        if key not in ["disc1_archive", "disc2_archive"] and FileAccess.get_sha256(source_root + record.file) != record.get("sha256", ""):
            failure = "Installed asset checksum failed: " + str(key)
            return
    # Original content remains the fallback beneath the ordered override stack.
    resolved_assets.clear()
    asset_metadata = assets.duplicate(true)
    for key in assets:
        resolved_assets[key] = source_root + assets[key].file
    for key in ["new_game", "continue", "sound", "settings", "cursor", "orb", "orb_selected"]:
        var original := Image.new()
        if original.load_png_from_buffer(FileAccess.get_file_as_bytes(resolved_assets["menu_" + key])) != OK:
            failure = "Invalid original menu image: " + key
            return
        menu_sizes[key] = Vector2(original.get_size())
    scan_packs()
    for id in enabled_packs:
        for pack in packs:
            if pack.id != id:continue
            for key in pack.assets:
                resolved_assets[key] = pack.assets[key]
                asset_metadata[key] = pack.records[key]
    var program: Variant = JSON.parse_string(FileAccess.get_file_as_string(source_root + assets.title_events.file))
    if not program is Dictionary or program.get("schema") != 1 or not program.get("catalog") is Array or not program.get("world") is Dictionary or not program.get("actions") is Dictionary:
        failure = "Installed title events are invalid."
        return
    event_program = program
    for key in ["boot_movie", "opening_movie", "stars_movie"]:
        var video := VideoStreamTheora.new()
        video.file = resolved_assets[key]
        set(key, video)
    # User installations contain raw PNGs, so they do not depend on editor imports.
    for key in ["title", "menu_new_game", "menu_continue", "menu_sound", "menu_settings", "menu_cursor", "menu_orb", "menu_orb_selected"]:
        var picture := Image.new()
        var decoded := picture.load_png_from_buffer(FileAccess.get_file_as_bytes(resolved_assets[key]))
        if decoded != OK or picture.is_empty():
            failure = "Cannot decode installed image: " + key
            return
        var texture := ImageTexture.create_from_image(picture)
        if key == "title":title_texture = texture
        else:menu_textures[key.trim_prefix("menu_")] = texture

func scan_packs() -> void:
    packs.clear()
    pack_errors.clear()
    if not DirAccess.dir_exists_absolute(pack_root):return
    var folders := DirAccess.get_directories_at(pack_root)
    folders.sort()
    for folder in folders:
        var base := pack_root.path_join(folder) + "/"
        if not FileAccess.file_exists(base + "pack.json"):continue
        var pack: Variant = JSON.parse_string(FileAccess.get_file_as_string(base + "pack.json"))
        if not pack is Dictionary or pack.get("schema") != 1 or pack.get("id") != folder or not pack.get("name") is String or not pack.get("assets") is Dictionary:
            pack_errors.append(folder + ": invalid manifest")
            continue
        var overrides: Dictionary = {}
        var valid := true
        for key in pack.assets:
            var record: Variant = pack.assets[key]
            var supported: bool = key in ["boot_movie", "opening_movie", "stars_movie", "title"] or key.begins_with("menu_") or key.begins_with("music/") or key.begins_with("sound/") or key.begins_with("graphics/") or key.begins_with("fmv/")
            if not supported or not record is Dictionary or not record.get("file") is String:
                valid = false
                break
            var filename: String = record.file
            var expected := "ogv" if key.ends_with("_movie") or key.begins_with("fmv/") else "ogg" if key.begins_with("music/") or key.begins_with("sound/") else "png"
            if expected=="ogg" and record.get("loop_start")!=null:
                var start: Variant = record.loop_start
                var rate: Variant = record.get("sample_rate",44100)
                if not (start is float or start is int) or not is_finite(float(start)) or float(start)<0 or not (rate is float or rate is int) or not is_finite(float(rate)) or float(rate)<=0:
                    valid = false
                    break
            if filename.is_absolute_path() or ".." in filename.split("/") or "\\" in filename or filename.get_extension().to_lower() != expected or not FileAccess.file_exists(base + filename):
                valid = false
                break
            if FileAccess.get_sha256(base + filename) != record.get("sha256", ""):
                valid = false
                break
            if expected == "png":
                var image := Image.new()
                if image.load_png_from_buffer(FileAccess.get_file_as_bytes(base + filename)) != OK:
                    valid = false
                    break
            else:
                var stream := FileAccess.open(base + filename, FileAccess.READ)
                var header := stream.get_buffer(8192) if stream != null else PackedByteArray()
                var codec := "7468656f7261" if expected == "ogv" else "766f72626973"
                if header.size() < 4 or header.slice(0, 4).get_string_from_ascii() != "OggS" or not codec in header.hex_encode():
                    valid = false
                    break
            overrides[key] = base + filename
        if not valid:
            pack_errors.append(folder + ": invalid asset or checksum; using original content")
            continue
        packs.append({"id": pack.id, "name": pack.name, "assets": overrides,"records":pack.assets.duplicate(true)})

func set_enabled_packs(ids: Array[String]) -> void:
    enabled_packs = ids.duplicate()
    reload_assets()

func audio_asset(family: String,id: String) -> AudioStreamOggVorbis:
    if family not in ["music","sound"]:return null
    var key := family+"/"+id
    var path: String = resolved_assets.get(key, "")
    if path.is_empty():return null
    var stream := AudioStreamOggVorbis.load_from_file(path)
    if stream==null:return null
    var metadata: Dictionary = asset_metadata.get(key,{})
    stream.loop = metadata.get("loop_start")!=null if metadata.has("loop_start") else family=="music"
    stream.loop_offset = float(metadata.get("loop_start",0))/float(metadata.get("sample_rate",44100)) if metadata.get("loop_start")!=null else 0.0
    return stream

func field_content(id: Variant) -> Dictionary:
    var key: String = str(id) if id is String else "field."+str(int(id))
    var path: String = resolved_assets.get(key, "")
    if path.is_empty():return {}
    var document: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
    if not document is Dictionary or document.get("schema") != 1 or not document.get("textures") is Dictionary:return {}
    var textures: Dictionary = {}
    for name in document.textures:
        var texture_path: String = resolved_assets.get(document.textures[name], "")
        if texture_path.is_empty():return {}
        var picture := Image.new()
        if picture.load_png_from_buffer(FileAccess.get_file_as_bytes(texture_path)) != OK:return {}
        if picture.generate_mipmaps() != OK:return {}
        textures[name] = ImageTexture.create_from_image(picture)
    return {"document": document, "textures": textures}

func character_content(id: String) -> Dictionary:
    var path: String = resolved_assets.get("character." + id, "")
    if path.is_empty():return {}
    var definition: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
    if not definition is Dictionary or definition.get("schema") != 1 or not definition.get("frames") is Dictionary:return {}
    var images: Dictionary = {}
    for name in definition.frames:
        var picture := Image.new()
        var texture_path: String = resolved_assets.get(definition.frames[name].get("asset", ""), "")
        if texture_path.is_empty() or picture.load_png_from_buffer(FileAccess.get_file_as_bytes(texture_path)) != OK:return {}
        images[name] = ImageTexture.create_from_image(picture)
    return {"definition": definition, "images": images}

func font_asset(id: String) -> Font:
    var path: String = resolved_assets.get("font." + id, "")
    if path.is_empty():return null
    var definition: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
    if not definition is Dictionary or definition.get("schema") != 1 or not definition.get("glyphs") is Dictionary:return null
    var image := Image.new()
    var texture_path: String = resolved_assets.get(definition.get("texture", ""), "")
    if texture_path.is_empty() or image.load_png_from_buffer(FileAccess.get_file_as_bytes(texture_path)) != OK:return null
    var font := FontFile.new()
    font.fixed_size = int(definition.size)
    font.set_texture_image(0,Vector2i(int(definition.size),0),0,image)
    font.set_cache_ascent(0,int(definition.size),float(definition.ascent))
    font.set_cache_descent(0,int(definition.size),float(definition.descent))
    for character in definition.glyphs:
        var glyph: Dictionary = definition.glyphs[character]
        var size := Vector2i(int(definition.size),0)
        var rectangle: Array = glyph.rect
        font.set_glyph_advance(0,int(definition.size),int(character),Vector2(glyph.advance,0))
        font.set_glyph_offset(0,size,int(character),Vector2(0,-float(definition.ascent)))
        font.set_glyph_size(0,size,int(character),Vector2(rectangle[2],rectangle[3]))
        font.set_glyph_uv_rect(0,size,int(character),Rect2(rectangle[0],rectangle[1],rectangle[2],rectangle[3]))
        font.set_glyph_texture_idx(0,size,int(character),0)
    return font

func rig_content(id: Variant) -> Dictionary:
    var key := "rig."+(str(int(id)) if id is int or id is float else str(id))
    var path: String = resolved_assets.get(key,"")
    var definition_path: String = resolved_assets.get(key+".definition","")
    if path.is_empty() or definition_path.is_empty():return {}
    var definition: Variant = JSON.parse_string(FileAccess.get_file_as_string(definition_path))
    if not definition is Dictionary or definition.get("schema")!=1:return {}
    var document := GLTFDocument.new()
    var gltf := GLTFState.new()
    if document.append_from_buffer(FileAccess.get_file_as_bytes(path),"",gltf)!=OK:return {}
    var scene: Node3D = document.generate_scene(gltf)
    if scene==null:return {}
    var textures: Dictionary = {}
    for name in definition.get("materials",{}):
        var texture_path: String = resolved_assets.get(definition.materials[name],"")
        var image := Image.new()
        if texture_path.is_empty() or image.load_png_from_buffer(FileAccess.get_file_as_bytes(texture_path))!=OK:
            scene.free()
            return {}
        image.generate_mipmaps()
        textures[name] = ImageTexture.create_from_image(image)
    for mesh: MeshInstance3D in scene.find_children("*","MeshInstance3D",true,false):
        for surface in mesh.mesh.get_surface_count():
            var material: Material = mesh.mesh.surface_get_material(surface)
            if material is StandardMaterial3D and textures.has(material.resource_name):material.albedo_texture = textures[material.resource_name]
    return {"scene":scene,"plans":definition.get("plans",{})}
