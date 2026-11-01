extends Node
## The game owns its imported disc content; the shared engine owns rendering.

const ROOT := "res://assets/local/xenogears/"
var boot_movie: VideoStream
var opening_movie: VideoStream
var stars_movie: VideoStream
var title_texture: Texture2D
var menu_textures: Dictionary = {}
var failure := ""


func _ready() -> void:
    var manifest_path := ROOT + "manifest.json"
    if not FileAccess.file_exists(manifest_path):
        failure = "Original disc assets have not been imported.\nRun: python3 import_assets.py /path/to/disc1.bin --disc2 /path/to/disc2.bin"
        return
    var manifest: Variant = JSON.parse_string(FileAccess.get_file_as_string(manifest_path))
    if not manifest is Dictionary or manifest.get("schema") != 3:
        failure = "The local Xenogears asset manifest is invalid. Reimport both discs."
        return
    var assets: Variant = manifest.get("assets")
    if not assets is Dictionary:
        failure = "The local Xenogears asset manifest has no asset records."
        return
    for key in ["boot_movie", "opening_movie", "stars_movie", "title", "menu_new_game", "menu_continue", "menu_sound", "menu_settings", "menu_cursor", "menu_orb", "menu_orb_selected"]:
        var record: Variant = assets.get(key)
        if not record is Dictionary or not record.get("file") is String:
            failure = "The local Xenogears asset record is invalid: " + key
            return
        var filename: String = record["file"]
        if filename != filename.get_file() or not ResourceLoader.exists(ROOT + filename):
            failure = "A local Xenogears asset is missing: " + key + ". Reimport Disc1."
            return
    boot_movie = load(ROOT + assets["boot_movie"]["file"]) as VideoStream
    opening_movie = load(ROOT + assets["opening_movie"]["file"]) as VideoStream
    stars_movie = load(ROOT + assets["stars_movie"]["file"]) as VideoStream
    for key in ["new_game", "continue", "sound", "settings", "cursor", "orb", "orb_selected"]:
        menu_textures[key] = load(ROOT + assets["menu_" + key]["file"]) as Texture2D
        if menu_textures[key] == null:
            failure = "An imported menu texture could not be decoded: " + key
            return
    title_texture = load(ROOT + assets["title"]["file"]) as Texture2D
    if title_texture == null or boot_movie == null or opening_movie == null or stars_movie == null:
        failure = "An imported Xenogears asset could not be decoded. Reimport Disc1."
        return
