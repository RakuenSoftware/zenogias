using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

/// <summary>Installed disc formats and audiovisual overrides belong to the game.</summary>
public partial class XenogearsAssets : Node
{
    private static readonly StringName NativeProgramRules = "NativeWorldRules", FreezeProgramMethod = "freeze_program";
    private static readonly StringName NativeFiles = "FileAccess", NativeJson = "JSON";
    public string RootPath = "res://assets/local/xenogears/", Failure = "", PackRoot = "user://packs/";
    public GDictionary EventProgram = new(), MenuTextures = new(), MenuSizes = new(), ResolvedAssets = new(), AssetMetadata = new();
    public VideoStream? BootMovie, OpeningMovie, StarsMovie;
    public Texture2D? TitleTexture;
    public GArray Packs = new(), EnabledPacks = new(), PackErrors = new();
    private readonly Dictionary<(string Path, bool Enhanced, int Width, int Height), Texture2D> _characterImages = new();
    private bool _enhanceSprites = true;
    public bool EnhanceSprites
    {
        get => _enhanceSprites;
        set { if (_enhanceSprites == value) return; _enhanceSprites = value; _characterImages.Clear(); }
    }
    public override void _Ready()
    {
        if (FileAccess.FileExists("user://xenogears/manifest.json")) RootPath = "user://xenogears/";
        using var config = new ConfigFile();
        if (config.Load(TitleLoop.Preferences) == Error.Ok)
        {
            using var packs = config.GetValue("content", "packs", new GArray());
            if (packs.VariantType == Variant.Type.Array) foreach (var id in packs.AsGodotArray()) if (id.VariantType == Variant.Type.String) EnabledPacks.Add(id);
        }
        ReloadAssets();
    }
    public void ReloadAssets()
    {
        if (RootPath.Length > 0 && !RootPath.EndsWith('/')) RootPath += "/";
        _characterImages.Clear(); Failure = "";
        if (!FileAccess.FileExists(RootPath + "manifest.json")) { Failure = "Provide your US Xenogears Disc1 and Disc2 images to install the game content."; return; }
        Variant parsed;
        using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, RootPath + "manifest.json"))
            parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
        using var parsedManifest = parsed;
        if (parsed.VariantType != Variant.Type.Dictionary) { Failure = "The installation is invalid or needs updating. Reinstall your discs."; return; }
        var manifest = parsed.AsGodotDictionary();
        if (manifest.GetValueOrDefault("schema").AsInt32() != 4 || manifest.GetValueOrDefault("assets").VariantType != Variant.Type.Dictionary) { Failure = "The installation is invalid or needs updating. Reinstall your discs."; return; }
        string content = manifest.GetValueOrDefault("content_dir", "").AsString();
        if (content != "" && (content.GetBaseDir() != "content" || content.GetFile().Length != 32 || !content.GetFile().All(Uri.IsHexDigit))) { Failure = "The installation content directory is invalid."; return; }
        string sourceRoot = RootPath + (content == "" ? "" : content + "/"); var assets = manifest["assets"].AsGodotDictionary();
        foreach (string key in new[] { "boot_movie", "opening_movie", "stars_movie", "title", "menu_new_game", "menu_continue", "menu_sound", "menu_settings", "menu_cursor", "menu_orb", "menu_orb_selected", "title_events" })
            if (!assets.ContainsKey(key)) { Failure = "Invalid installed asset record: " + key; return; }
        foreach (var pair in assets)
        {
            if (pair.Value.VariantType != Variant.Type.Dictionary || pair.Value.AsGodotDictionary().GetValueOrDefault("file").VariantType != Variant.Type.String) { Failure = "Invalid installed content: " + pair.Key; return; }
            var record = pair.Value.AsGodotDictionary(); string file = record["file"].AsString();
            if (file.IsAbsolutePath() || file.Split('/').Contains("..") || file.Contains('\\') || !FileAccess.FileExists(sourceRoot + file)) { Failure = "Missing installed asset: " + pair.Key; return; }
            if (pair.Key.AsString() is not ("disc1_archive" or "disc2_archive") && FileAccess.GetSha256(sourceRoot + file) != record.GetValueOrDefault("sha256", "").AsString()) { Failure = "Installed asset checksum failed: " + pair.Key; return; }
        }
        ResolvedAssets.Clear(); AssetMetadata.Dispose(); AssetMetadata = assets;
        foreach (var pair in assets) ResolvedAssets[pair.Key] = sourceRoot + pair.Value.AsGodotDictionary()["file"].AsString();
        foreach (string key in new[] { "new_game", "continue", "sound", "settings", "cursor", "orb", "orb_selected" })
        {
            using var image = new Image();
            if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(ResolvedAssets["menu_" + key].AsString())) != Error.Ok) { Failure = "Invalid original menu image: " + key; return; }
            MenuSizes[key] = (Vector2)image.GetSize();
        }
        ScanPacks();
        foreach (var id in EnabledPacks) foreach (var entry in Packs)
        {
            var pack = entry.AsGodotDictionary(); if (pack["id"].AsString() != id.AsString()) continue;
            foreach (var pair in pack["assets"].AsGodotDictionary()) { ResolvedAssets[pair.Key] = pair.Value; AssetMetadata[pair.Key] = pack["records"].AsGodotDictionary()[pair.Key]; }
        }
        using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, sourceRoot + assets["title_events"].AsGodotDictionary()["file"].AsString()))
            parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
        using var parsedTitle = parsed;
        if (parsed.VariantType != Variant.Type.Dictionary) { Failure = "Installed title events are invalid."; return; }
        var program = parsed.AsGodotDictionary();
        if (program.GetValueOrDefault("schema").AsInt32() != 1 || program.GetValueOrDefault("catalog").VariantType != Variant.Type.Array || program.GetValueOrDefault("world").VariantType != Variant.Type.Dictionary || program.GetValueOrDefault("actions").VariantType != Variant.Type.Dictionary) { Failure = "Installed title events are invalid."; return; }
        EventProgram = program;
        BootMovie = new VideoStreamTheora { File = ResolvedAssets["boot_movie"].AsString() }; OpeningMovie = new VideoStreamTheora { File = ResolvedAssets["opening_movie"].AsString() }; StarsMovie = new VideoStreamTheora { File = ResolvedAssets["stars_movie"].AsString() };
        foreach (string key in new[] { "title", "menu_new_game", "menu_continue", "menu_sound", "menu_settings", "menu_cursor", "menu_orb", "menu_orb_selected" })
        {
            using var image = new Image();
            if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(ResolvedAssets[key].AsString())) != Error.Ok || image.IsEmpty()) { Failure = "Cannot decode installed image: " + key; return; }
            var texture = ImageTexture.CreateFromImage(image); if (key == "title") TitleTexture = texture; else MenuTextures[key[5..]] = texture;
        }
    }
    public void ScanPacks()
    {
        Packs.Clear(); PackErrors.Clear(); if (!DirAccess.DirExistsAbsolute(PackRoot)) return;
        foreach (string folder in DirAccess.GetDirectoriesAt(PackRoot).Order(StringComparer.Ordinal))
        {
            string basePath = PackRoot.PathJoin(folder) + "/"; if (!FileAccess.FileExists(basePath + "pack.json")) continue;
            Variant parsed;
            using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, basePath + "pack.json"))
                parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
            using var parsedManifest = parsed;
            if (parsed.VariantType != Variant.Type.Dictionary) { PackErrors.Add(folder + ": invalid manifest"); continue; }
            var pack = parsed.AsGodotDictionary();
            if (pack.GetValueOrDefault("schema").AsInt32() != 1 || pack.GetValueOrDefault("id", "").AsString() != folder || pack.GetValueOrDefault("name").VariantType != Variant.Type.String || pack.GetValueOrDefault("assets").VariantType != Variant.Type.Dictionary) { PackErrors.Add(folder + ": invalid manifest"); continue; }
            var overrides = new GDictionary(); bool valid = true;
            foreach (var pair in pack["assets"].AsGodotDictionary())
            {
                string key = pair.Key.AsString(); bool supported = key is "boot_movie" or "opening_movie" or "stars_movie" or "title" || new[] { "menu_", "music/", "sound/", "graphics/", "fmv/" }.Any(key.StartsWith);
                if (!supported || pair.Value.VariantType != Variant.Type.Dictionary || pair.Value.AsGodotDictionary().GetValueOrDefault("file").VariantType != Variant.Type.String) { valid = false; break; }
                var record = pair.Value.AsGodotDictionary(); string file = record["file"].AsString(); string expected = key.EndsWith("_movie") || key.StartsWith("fmv/") ? "ogv" : key.StartsWith("music/") || key.StartsWith("sound/") ? "ogg" : "png";
                if (expected == "ogg" && record.GetValueOrDefault("loop_start").VariantType != Variant.Type.Nil)
                {
                    var start = record["loop_start"]; var rate = record.GetValueOrDefault("sample_rate", 44100);
                    if (start.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(start.AsDouble()) || start.AsDouble() < 0 || rate.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(rate.AsDouble()) || rate.AsDouble() <= 0) { valid = false; break; }
                }
                if (file.IsAbsolutePath() || file.Split('/').Contains("..") || file.Contains('\\') || file.GetExtension().ToLowerInvariant() != expected || !FileAccess.FileExists(basePath + file) || FileAccess.GetSha256(basePath + file) != record.GetValueOrDefault("sha256", "").AsString()) { valid = false; break; }
                if (expected == "png") { using var image = new Image(); if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(basePath + file)) != Error.Ok) { valid = false; break; } }
                else
                {
                    using var stream = FileAccess.Open(basePath + file, FileAccess.ModeFlags.Read); byte[] header = stream?.GetBuffer(8192) ?? Array.Empty<byte>(); string codec = expected == "ogv" ? "7468656F7261" : "766F72626973";
                    if (header.Length < 4 || System.Text.Encoding.ASCII.GetString(header, 0, 4) != "OggS" || !Convert.ToHexString(header).Contains(codec)) { valid = false; break; }
                }
                overrides[key] = basePath + file;
            }
            if (!valid) { PackErrors.Add(folder + ": invalid asset or checksum; using original content"); continue; }
            Packs.Add(new GDictionary { ["id"] = pack["id"], ["name"] = pack["name"], ["assets"] = overrides, ["records"] = pack["assets"].AsGodotDictionary().Duplicate(true) });
        }
    }
    public void SetEnabledPacks(GArray ids) { EnabledPacks = ids.Duplicate(); ReloadAssets(); }
    public AudioStreamOggVorbis? AudioAsset(string family, string id)
    {
        if (family is not ("music" or "sound")) return null;
        string key = family + "/" + id, path = ResolvedAssets.GetValueOrDefault(key, "").AsString(); if (path == "") return null;
        var stream = AudioStreamOggVorbis.LoadFromFile(path); if (stream == null) return null;
        var metadata = AssetMetadata.GetValueOrDefault(key, new GDictionary()).AsGodotDictionary(); bool hasLoop = metadata.GetValueOrDefault("loop_start").VariantType != Variant.Type.Nil;
        stream.Loop = metadata.ContainsKey("loop_start") ? hasLoop : family == "music";
        stream.LoopOffset = hasLoop ? metadata["loop_start"].AsDouble() / metadata.GetValueOrDefault("sample_rate", 44100).AsDouble() : 0; return stream;
    }
    public GDictionary EventContent(string key)
    {
        string path = ResolvedAssets.GetValueOrDefault(key, "").AsString(); if (path == "") return new();
        Variant parsed;
        using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, path))
            parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
        using var parsedDocument = parsed; if (parsed.VariantType != Variant.Type.Dictionary) return new();
        var program = parsed.AsGodotDictionary();
        if (program.GetValueOrDefault("catalog").VariantType != Variant.Type.Array) return new();
        if (program.ContainsKey("catalog_assets") && program["catalog_assets"].VariantType != Variant.Type.Array) return new();
        using var catalog = program["catalog"].AsGodotArray().Duplicate();
        // One private intern pool spans file boundaries. Normalize each file
        // immediately, so parsing can reuse retired duplicate storage.
        using var symbols = new GDictionary(); using var symbolsValue = (Variant)symbols;
        using var containers = new GDictionary(); using var containersValue = (Variant)containers;
        using var interning = new GDictionary { ["symbols"] = symbolsValue, ["containers"] = containersValue }; using var interningValue = (Variant)interning;
        using var emptyCatalog = new GArray(); using var emptyCatalogValue = (Variant)emptyCatalog;
        foreach (var reference in program.GetValueOrDefault("catalog_assets", new GArray()).AsGodotArray())
        {
            if (reference.VariantType != Variant.Type.String) return new();
            string source = ResolvedAssets.GetValueOrDefault(reference, "").AsString(); if (source == "") return new();
            Variant value;
            using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, source))
                value = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
            using var parsedDefinition = value; if (value.VariantType != Variant.Type.Dictionary) return new();
            using var definition = value.AsGodotDictionary();
            if (definition.GetValueOrDefault("id").VariantType != Variant.Type.String || definition.GetValueOrDefault("nodes").VariantType != Variant.Type.Dictionary && definition.GetValueOrDefault("template").VariantType != Variant.Type.String) return new();
            using var frozenDefinition = ClassDB.ClassCallStatic(NativeProgramRules, FreezeProgramMethod, emptyCatalogValue, value, interningValue);
            catalog.Add(value);
        }
        // This loader owns the decoded definitions. Freeze them before passing
        // them to the shared runtime so immutable bodies need no second graph.
        using var emptyActions = new GDictionary();
        using var frozenCatalog = ClassDB.ClassCallStatic(NativeProgramRules, FreezeProgramMethod, catalog, emptyActions, interningValue);
        program["catalog"] = catalog;
        if (program.ContainsKey("template_assets"))
        {
            if (program["template_assets"].VariantType != Variant.Type.Array || program.GetValueOrDefault("configuration").VariantType != Variant.Type.Dictionary) return new();
            using var configuration = program["configuration"].AsGodotDictionary();
            if (configuration.ContainsKey("flow_templates")) return new();
            using var templates = new GDictionary();
            foreach (var reference in program["template_assets"].AsGodotArray())
            {
                if (reference.VariantType != Variant.Type.String || templates.ContainsKey(reference)) return new();
                string source = ResolvedAssets.GetValueOrDefault(reference, "").AsString(); if (source == "") return new();
                Variant value;
                using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, source))
                    value = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
                using var parsedTemplate = value; if (value.VariantType != Variant.Type.Dictionary) return new();
                using var body = value.AsGodotDictionary();
                if (body.GetValueOrDefault("nodes").VariantType != Variant.Type.Dictionary || body.GetValueOrDefault("entry").VariantType != Variant.Type.String) return new();
                using var frozenBody = ClassDB.ClassCallStatic(NativeProgramRules, FreezeProgramMethod, emptyCatalogValue, value, interningValue);
                templates[reference] = value;
            }
            using var frozenTemplates = ClassDB.ClassCallStatic(NativeProgramRules, FreezeProgramMethod, emptyCatalogValue, templates, interningValue);
            configuration["flow_templates"] = templates;
        }
        return program;
    }
    public GDictionary FieldContent(Variant id)
    {
        // Reuse decoded poses within a field without retaining prior regions.
        _characterImages.Clear();
        string key = id.VariantType == Variant.Type.String ? id.AsString() : "field." + id.AsInt32(); string path = ResolvedAssets.GetValueOrDefault(key, "").AsString(); if (path == "") return new();
        Variant parsed;
        using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, path))
            parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
        using var parsedDocument = parsed; if (parsed.VariantType != Variant.Type.Dictionary) return new(); var document = parsed.AsGodotDictionary();
        if (document.GetValueOrDefault("schema").AsInt32() != 1 || document.GetValueOrDefault("textures").VariantType != Variant.Type.Dictionary) return new();
        var textures = new GDictionary();
        foreach (var pair in document["textures"].AsGodotDictionary())
        {
            string texturePath = ResolvedAssets.GetValueOrDefault(pair.Value, "").AsString(); using var image = new Image();
            if (texturePath == "" || image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(texturePath)) != Error.Ok || image.GenerateMipmaps() != Error.Ok) return new();
            textures[pair.Key] = ImageTexture.CreateFromImage(image);
        }
        return new() { ["document"] = document, ["textures"] = textures };
    }
    public GDictionary CharacterContent(string id)
    {
        string path = ResolvedAssets.GetValueOrDefault("character." + id, "").AsString(); if (path == "") return new(); Variant parsed;
        using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, path))
            parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
        using var parsedDocument = parsed; if (parsed.VariantType != Variant.Type.Dictionary) return new();
        var definition = parsed.AsGodotDictionary(); if (definition.GetValueOrDefault("schema").AsInt32() != 1 || definition.GetValueOrDefault("frames").VariantType != Variant.Type.Dictionary) return new(); var images = new GDictionary();
        var frames = definition["frames"].AsGodotDictionary();
        foreach (var key in frames.Keys)
        {
            var frame = frames[key].AsGodotDictionary(); string texturePath = ResolvedAssets.GetValueOrDefault(frame.GetValueOrDefault("asset", ""), "").AsString();
            if (texturePath == "") return new();
            var authored = frame.GetValueOrDefault("size"); int authoredWidth = 0, authoredHeight = 0;
            if (EnhanceSprites && authored.VariantType == Variant.Type.Array && authored.AsGodotArray().Count == 2) { authoredWidth = authored.AsGodotArray()[0].AsInt32(); authoredHeight = authored.AsGodotArray()[1].AsInt32(); }
            var cacheKey = (texturePath, EnhanceSprites, authoredWidth, authoredHeight);
            if (_characterImages.TryGetValue(cacheKey, out var cached)) { images[key] = cached; continue; }
            using var image = new Image(); if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(texturePath)) != Error.Ok) return new();
            Texture2D texture;
            if (EnhanceSprites && image.GetWidth() == authoredWidth && image.GetHeight() == authoredHeight)
            {
                // Scale2x operates on the user's decoded pixels. Community
                // images above the authored size bypass the built-in filter.
                image.Convert(Image.Format.Rgba8); int width = image.GetWidth(), height = image.GetHeight();
                var source = MemoryMarshal.Cast<byte, uint>(image.GetData()); var bytes = new byte[checked(width * height * 16)]; var output = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan()); int stride = width * 2;
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                {
                    uint center = source[y * width + x], above = source[Math.Max(0, y - 1) * width + x], below = source[Math.Min(height - 1, y + 1) * width + x];
                    uint left = source[y * width + Math.Max(0, x - 1)], right = source[y * width + Math.Min(width - 1, x + 1)]; int index = y * 2 * stride + x * 2;
                    output[index] = output[index + 1] = output[index + stride] = output[index + stride + 1] = center;
                    if (above != below && left != right)
                    {
                        if (left == above) output[index] = left; if (above == right) output[index + 1] = right;
                        if (left == below) output[index + stride] = left; if (below == right) output[index + stride + 1] = right;
                    }
                }
                using var enhanced = Image.CreateFromData(width * 2, height * 2, false, Image.Format.Rgba8, bytes); texture = ImageTexture.CreateFromImage(enhanced);
            }
            else texture = ImageTexture.CreateFromImage(image);
            _characterImages[cacheKey] = texture; images[key] = texture;
        }
        var textures = new GDictionary();
        var effects = definition.GetValueOrDefault("model_effects", new GDictionary()).AsGodotDictionary();
        foreach (var pair in effects.GetValueOrDefault("textures", new GDictionary()).AsGodotDictionary())
        {
            string texturePath = ResolvedAssets.GetValueOrDefault(pair.Value, "").AsString(); if (texturePath == "") return new();
            var cacheKey = (texturePath, false, 0, 0);
            if (!_characterImages.TryGetValue(cacheKey, out var texture))
            {
                using var image = new Image(); if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(texturePath)) != Error.Ok) return new();
                texture = ImageTexture.CreateFromImage(image); _characterImages[cacheKey] = texture;
            }
            textures[pair.Key] = texture;
        }
        return new() { ["definition"] = definition, ["images"] = images, ["textures"] = textures };
    }
    public Font? FontAsset(string id)
    {
        string path = ResolvedAssets.GetValueOrDefault("font." + id, "").AsString(); if (path == "") return null; Variant parsed;
        using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, path))
            parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
        using var parsedDocument = parsed; if (parsed.VariantType != Variant.Type.Dictionary) return null;
        var definition = parsed.AsGodotDictionary(); if (definition.GetValueOrDefault("schema").AsInt32() != 1 || definition.GetValueOrDefault("glyphs").VariantType != Variant.Type.Dictionary) return null;
        using var image = new Image(); string texturePath = ResolvedAssets.GetValueOrDefault(definition.GetValueOrDefault("texture", ""), "").AsString(); if (texturePath == "" || image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(texturePath)) != Error.Ok) return null;
        int size = definition["size"].AsInt32(); var font = new FontFile { FixedSize = size }; var cache = new Vector2I(size, 0); font.SetTextureImage(0, cache, 0, image); font.SetCacheAscent(0, size, definition["ascent"].AsSingle()); font.SetCacheDescent(0, size, definition["descent"].AsSingle());
        foreach (var pair in definition["glyphs"].AsGodotDictionary())
        {
            int character = int.Parse(pair.Key.AsString()); var glyph = pair.Value.AsGodotDictionary(); var rect = glyph["rect"].AsGodotArray();
            font.SetGlyphAdvance(0, size, character, new Vector2(glyph["advance"].AsSingle(), 0)); font.SetGlyphOffset(0, cache, character, new Vector2(0, -definition["ascent"].AsSingle())); font.SetGlyphSize(0, cache, character, new Vector2(rect[2].AsSingle(), rect[3].AsSingle())); font.SetGlyphUVRect(0, cache, character, new Rect2(rect[0].AsSingle(), rect[1].AsSingle(), rect[2].AsSingle(), rect[3].AsSingle())); font.SetGlyphTextureIdx(0, cache, character, 0);
        }
        return font;
    }
    public GDictionary RigContent(Variant id)
    {
        string key = "rig." + (id.VariantType is Variant.Type.Int or Variant.Type.Float ? id.AsInt32().ToString() : id.AsString()); string path = ResolvedAssets.GetValueOrDefault(key, "").AsString(), definitionPath = ResolvedAssets.GetValueOrDefault(key + ".definition", "").AsString(); if (path == "" || definitionPath == "") return new();
        Variant parsed;
        using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, definitionPath))
            parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
        using var parsedDocument = parsed; if (parsed.VariantType != Variant.Type.Dictionary) return new(); var definition = parsed.AsGodotDictionary(); if (definition.GetValueOrDefault("schema").AsInt32() != 1) return new();
        using var document = new GltfDocument(); using var gltf = new GltfState(); if (document.AppendFromBuffer(FileAccess.GetFileAsBytes(path), "", gltf) != Error.Ok) return new(); // Complete source clips include constant joint channels: removing them
        // lets previous attack poses leak into later holds and blends.
        var scene = document.GenerateScene(gltf, 30, false, false); if (scene == null) return new(); var textures = new GDictionary();
        foreach (var pair in definition.GetValueOrDefault("materials", new GDictionary()).AsGodotDictionary())
        {
            string texturePath = ResolvedAssets.GetValueOrDefault(pair.Value, "").AsString(); using var image = new Image(); if (texturePath == "" || image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(texturePath)) != Error.Ok) { scene.Free(); return new(); }
            image.GenerateMipmaps(); textures[pair.Key] = ImageTexture.CreateFromImage(image);
        }
        foreach (var child in scene.FindChildren("*", "MeshInstance3D", true, false))
        {
            var mesh = (MeshInstance3D)child; for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++) if (mesh.Mesh.SurfaceGetMaterial(surface) is StandardMaterial3D material && textures.ContainsKey(material.ResourceName)) material.AlbedoTexture = textures[material.ResourceName].AsGodotObject() as Texture2D;
        }
        return new() { ["scene"] = scene, ["plans"] = definition.GetValueOrDefault("plans", new GDictionary()) };
    }
}
