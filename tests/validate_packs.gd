extends SceneTree
func _initialize() -> void:
    call_deferred("_run")
func _run() -> void:
    var assets := root.get_node("XenogearsAssets")
    assert(assets.failure.is_empty())
    var original_root: String = assets.pack_root
    var original_enabled: Array[String] = assets.enabled_packs.duplicate()
    var source_program: Dictionary = assets.event_program.duplicate(true)
    var source_texture: Vector2 = assets.title_texture.get_size()
    assets.pack_root = "res://.cache/pack-runtime/"
    for id in ["fixture-a", "fixture-b"]:
        var path: String = assets.pack_root.path_join(id) + "/"
        DirAccess.make_dir_recursive_absolute(path)
        var image := Image.create(640, 448, false, Image.FORMAT_RGB8)
        image.fill(Color.BLUE if id == "fixture-a" else Color.GREEN)
        assert(image.save_png(path + "title.png") == OK)
        var letter := Image.create(88, 18, false, Image.FORMAT_RGBA8)
        letter.fill(Color.WHITE)
        assert(letter.save_png(path + "letter.png") == OK)
        var movie: PackedByteArray = FileAccess.get_file_as_bytes("res://.cache/pack-fixtures/movie.ogv")
        var audio: PackedByteArray = FileAccess.get_file_as_bytes("res://.cache/pack-fixtures/music.ogg")
        var file := FileAccess.open(path + "movie.ogv", FileAccess.WRITE)
        file.store_buffer(movie);file.close()
        file = FileAccess.open(path + "music.ogg", FileAccess.WRITE)
        file.store_buffer(audio);file.close()
        var overrides: Dictionary = {}
        for entry in [["title", "title.png"], ["menu_new_game", "letter.png"], ["opening_movie", "movie.ogv"], ["music/fixture", "music.ogg"]]:
            overrides[entry[0]] = {"file": entry[1], "sha256": FileAccess.get_sha256(path + entry[1])}
        file = FileAccess.open(path + "pack.json", FileAccess.WRITE)
        file.store_string(JSON.stringify({"schema": 1, "id": id, "name": id, "assets": overrides}));file.close()
    var enabled: Array[String] = ["fixture-a", "fixture-b"]
    assets.set_enabled_packs(enabled)
    assert(assets.failure.is_empty() and assets.packs.size() == 2)
    assert(assets.title_texture.get_size() == Vector2(640, 448))
    assert(assets.title_texture.get_image().get_pixel(0, 0).is_equal_approx(Color.GREEN))
    assert(assets.menu_textures.new_game.get_size() == Vector2(88, 18) and assets.menu_sizes.new_game == Vector2(44, 9))
    assert(assets.audio_asset("music","fixture") != null)
    assert(assets.opening_movie.file.ends_with("fixture-b/movie.ogv"))
    assert(assets.event_program == source_program)
    enabled.reverse()
    assets.set_enabled_packs(enabled)
    assert(assets.title_texture.get_image().get_pixel(0, 0).is_equal_approx(Color.BLUE))
    var empty: Array[String] = []
    assets.set_enabled_packs(empty)
    assert(assets.title_texture.get_size() == source_texture)
    assert(assets.event_program == source_program)
    assets.pack_root = original_root
    assets.set_enabled_packs(original_enabled)
    print("XENO_CONTENT_PACKS_PASS: ordered overrides, disable/fallback, high-resolution menu footprint, music/movie resolution and unchanged engine events")
    quit()
