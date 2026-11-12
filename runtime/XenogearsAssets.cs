using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json;
using Wol.Engine.Display;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

/// <summary>Installed disc formats and audiovisual overrides belong to the game.</summary>
public partial class XenogearsAssets : Node
{
    private static readonly StringName NativeFiles = "FileAccess", NativeJson = "JSON";
    public string RootPath = "res://assets/local/xenogears/", Failure = "", PackRoot = "user://packs/";
    public readonly Dictionary<string, Texture2D> MenuTextures = new(StringComparer.Ordinal);
    public readonly Dictionary<string, Vector2> MenuSizes = new(StringComparer.Ordinal);
    public readonly Dictionary<string, string> ResolvedAssets = new(StringComparer.Ordinal);
    public readonly Dictionary<string, AssetAudioSettings> AssetMetadata = new(StringComparer.Ordinal);
    public VideoStream? BootMovie, OpeningMovie, StarsMovie;
    public Texture2D? TitleTexture;
    public readonly List<ContentPack> Packs = new();
    public readonly List<string> EnabledPacks = new(), PackErrors = new();
    private readonly Dictionary<(string Path, TextureScaling Scaling, int Width, int Height), Texture2D> _characterImages = new();
    private readonly Dictionary<(int Character, bool Right), Texture2D> _portraitImages = new();
    /// <summary>Shared display preferences; the autoload in the running game.</summary>
    public DisplaySettings? Display { get; set; }
    /// <summary>Enhanced 2D art (sprites, portraits, menus, interface tiles); original pixels when disabled.</summary>
    public TextureScaling SpriteScaling => Display?.SpriteScaling ?? new(DisplaySettings.DefaultSpriteScale, false);
    /// <summary>Enhanced text (dialogue font and pre-rendered labels); original pixels when disabled.</summary>
    public TextureScaling TextScaling => Display?.FontScaling ?? new(DisplaySettings.DefaultFontScale, true);
    /// <summary>Installed interface textures: pre-rendered text labels follow the text setting, all other tiles the 2D art setting.</summary>
    public TextureScaling InterfaceScaling(string key) => key.Contains(".names.", StringComparison.Ordinal) ? TextScaling : SpriteScaling;
    public override void _Ready()
    {
        if (FileAccess.FileExists("user://xenogears/manifest.json")) RootPath = "user://xenogears/";
        var display = GetNode<DisplaySettings>("/root/DisplaySettings"); Display = display;
        using var config = new ConfigFile();
        if (config.Load(DisplaySettings.Preferences) == Error.Ok)
        {
            // Earlier builds stored a Xeno-only sprite toggle; the shared preference replaces it.
            if (config.HasSectionKey("xeno", "enhance_sprites") && !config.HasSectionKey("graphics", "enhance_sprites"))
                display.SetAssetScaling(config.GetValue("xeno", "enhance_sprites", true).AsBool(), display.SpriteScale, display.EnhanceText, display.FontScale);
            using var packs = config.GetValue("content", "packs", new GArray());
            if (packs.VariantType == Variant.Type.Array) foreach (var id in packs.AsGodotArray()) if (id.VariantType == Variant.Type.String) EnabledPacks.Add(id.AsString());
            if (packs.VariantType == Variant.Type.PackedStringArray) EnabledPacks.AddRange(packs.AsStringArray());
        }
        ReloadAssets();
        display.AssetScalingChanged += OnAssetScalingChanged;
    }
    public override void _ExitTree() { if (Display is { } display && IsInstanceValid(display)) display.AssetScalingChanged -= OnAssetScalingChanged; }
    private void OnAssetScalingChanged()
    {
        _characterImages.Clear(); _portraitImages.Clear(); Revision = unchecked(Revision + 1);
        if (Failure == "") try { LoadTitleTextures(); } catch (FormatException error) { Failure = error.Message; }
    }
    /// <summary>Whether the copy install (disc1/, disc2/ with disc.json) is at <see cref="TitleLoop.DiscRoot"/>.</summary>
    public static bool CopiedDiscsInstalled => Xeno.Disc.XenoDiscSet.IsInstalled(ProjectSettings.GlobalizePath(TitleLoop.DiscRoot));
    private void LoadTitleTextures()
    {
        if (CopiedDiscsInstalled)
        {
            // The load screen is drawn by the menu program's routines from the disc (TitleMenu, Xeno.Menu.MenuTitleScreen).
            // The converted reference still shows its title picture; on the disc path field 490 draws it.
            if (ResolvedAssets.TryGetValue("title", out var titlePath))
            {
                using var title = new Image();
                if (title.LoadPngFromBuffer(FileAccess.GetFileAsBytes(titlePath)) != Error.Ok || title.IsEmpty()) throw new FormatException("Cannot decode installed image: title");
                TitleTexture = ScaledTexture(title, SpriteScaling);
            }
            return;
        }
        foreach (string key in new[] { "title", "menu_new_game", "menu_continue", "menu_sound", "menu_settings", "menu_cursor", "menu_orb", "menu_orb_selected" })
        {
            using var image = new Image();
            if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(ResolvedAssets[key])) != Error.Ok || image.IsEmpty()) throw new FormatException("Cannot decode installed image: " + key);
            var texture = ScaledTexture(image, SpriteScaling); if (key == "title") TitleTexture = texture; else MenuTextures[key[5..]] = texture;
        }
    }
    /// <summary>Texture at the requested enlargement; draw sizes stay in original pixels.</summary>
    private static ImageTexture ScaledTexture(Image image, TextureScaling scaling)
    {
        if (!scaling.Enlarges) return ImageTexture.CreateFromImage(image);
        using var enlarged = scaling.Apply(image); return ImageTexture.CreateFromImage(enlarged);
    }
    public long Revision { get; private set; }
    public void ReloadAssets()
    {
        Revision=unchecked(Revision+1);
        if (RootPath.Length > 0 && !RootPath.EndsWith('/')) RootPath += "/";
        _characterImages.Clear(); _portraitImages.Clear(); Failure = "";
        // The disc path runs from the copy install alone. An old converted install left beside it is not read: verifying it
        // hashed every converted file (gigabytes) on the main thread at each launch, so the window froze before it drew.
        bool converted = OS.GetEnvironment("XENO_DISC_FIELDS") == "0" || Array.Exists(OS.GetCmdlineUserArgs(), a => a == "--converted-fields");
        if (!FileAccess.FileExists(RootPath + "manifest.json") || CopiedDiscsInstalled && !converted)
        {
            // The copy install alone runs the game: the disc path reads every scene from the copied discs and the load
            // screen from the menu program (Xeno.Menu.MenuTitleScreen). No converted content is needed.
            if (!CopiedDiscsInstalled) { Failure = "Provide your US Xenogears Disc1 and Disc2 images to install the game content."; return; }
            ResolvedAssets.Clear(); AssetMetadata.Clear(); TitleTexture = null;
            try { LoadTitleTextures(); } catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or InvalidOperationException or FormatException) { Failure = "The copied discs did not load: " + error.Message; }
            return;
        }
        try
        {
            using var manifestSource = JsonDocument.Parse(FileAccess.GetFileAsBytes(RootPath + "manifest.json"));
            var manifest = manifestSource.RootElement;
            if (manifest.GetProperty("schema").GetInt32() != 4) throw new FormatException("The installation is invalid or needs updating. Reinstall your discs.");
            string content = manifest.TryGetProperty("content_dir", out var directory) ? directory.GetString() ?? "" : "";
            if (content != "" && (content.GetBaseDir() != "content" || content.GetFile().Length != 32 || !content.GetFile().All(Uri.IsHexDigit))) throw new FormatException("The installation content directory is invalid.");
            string sourceRoot = RootPath + (content == "" ? "" : content + "/"); var assets = manifest.GetProperty("assets");
            foreach (string key in new[] { "boot_movie", "opening_movie", "stars_movie", "title", "menu_new_game", "menu_continue", "menu_sound", "menu_settings", "menu_cursor", "menu_orb", "menu_orb_selected", "title_events" })
                if (!assets.TryGetProperty(key, out _)) throw new FormatException("Invalid installed asset record: " + key);
            foreach (var pair in assets.EnumerateObject())
            {
                string file = pair.Value.GetProperty("file").GetString() ?? throw new FormatException("Invalid asset path.");
                if (file.IsAbsolutePath() || file.Split('/').Contains("..") || file.Contains('\\') || !FileAccess.FileExists(sourceRoot + file)) throw new FormatException("Missing installed asset: " + pair.Name);
                if (pair.Name is not ("disc1_archive" or "disc2_archive") && FileAccess.GetSha256(sourceRoot + file) != pair.Value.GetProperty("sha256").GetString()) throw new FormatException("Installed asset checksum failed: " + pair.Name);
            }
            ResolvedAssets.Clear(); AssetMetadata.Clear();
            foreach (var pair in assets.EnumerateObject())
            {
                ResolvedAssets.Add(pair.Name, sourceRoot + pair.Value.GetProperty("file").GetString());
                AssetMetadata.Add(pair.Name, AssetAudioSettings.Load(pair.Value));
            }
            foreach (string key in new[] { "new_game", "continue", "sound", "settings", "cursor", "orb", "orb_selected" })
            {
                using var image = new Image();
                if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(ResolvedAssets["menu_" + key])) != Error.Ok) throw new FormatException("Invalid original menu image: " + key);
                MenuSizes[key] = image.GetSize();
            }
            ScanPacks();
            foreach (string id in EnabledPacks) foreach (var pack in Packs)
                if (pack.Id == id) foreach (var entry in pack.Assets) { ResolvedAssets[entry.Key] = entry.Value.Path; AssetMetadata[entry.Key] = entry.Value.Audio; }
            using var title = JsonDocument.Parse(FileAccess.GetFileAsBytes(sourceRoot + assets.GetProperty("title_events").GetProperty("file").GetString()));
            var program = title.RootElement;
            if (program.GetProperty("schema").GetInt32() != 1 || program.GetProperty("catalog").ValueKind != JsonValueKind.Array || program.GetProperty("world").ValueKind != JsonValueKind.Object || program.GetProperty("actions").ValueKind != JsonValueKind.Object) throw new FormatException("Installed title events are invalid.");
            BootMovie = new VideoStreamTheora { File = ResolvedAssets["boot_movie"] }; OpeningMovie = new VideoStreamTheora { File = ResolvedAssets["opening_movie"] }; StarsMovie = new VideoStreamTheora { File = ResolvedAssets["stars_movie"] };
            LoadTitleTextures();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException) { Failure = error.Message; }
    }
    public void ScanPacks()
    {
        Packs.Clear(); PackErrors.Clear(); if (!DirAccess.DirExistsAbsolute(PackRoot)) return;
        foreach (string folder in DirAccess.GetDirectoriesAt(PackRoot).Order(StringComparer.Ordinal))
        {
            string root = PackRoot.PathJoin(folder) + "/"; if (!FileAccess.FileExists(root + "pack.json")) continue;
            try
            {
                using var source = JsonDocument.Parse(FileAccess.GetFileAsBytes(root + "pack.json")); var manifest = source.RootElement;
                if (manifest.GetProperty("schema").GetInt32() != 1 || manifest.GetProperty("id").GetString() != folder) throw new FormatException("invalid manifest");
                string name = manifest.GetProperty("name").GetString() ?? throw new FormatException("invalid manifest");
                var overrides = new Dictionary<string, ContentOverride>(StringComparer.Ordinal);
                foreach (var entry in manifest.GetProperty("assets").EnumerateObject())
                {
                    string key = entry.Name;
                    bool supported = key is "boot_movie" or "opening_movie" or "stars_movie" or "title" || new[] { "menu_", "music/", "sound/", "graphics/", "fmv/" }.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal));
                    if (!supported) throw new FormatException("executable or unsupported override");
                    string file = entry.Value.GetProperty("file").GetString() ?? throw new FormatException("Invalid asset path.");
                    string extension = key.EndsWith("_movie", StringComparison.Ordinal) || key.StartsWith("fmv/", StringComparison.Ordinal) ? "ogv" : key.StartsWith("music/", StringComparison.Ordinal) || key.StartsWith("sound/", StringComparison.Ordinal) ? "ogg" : "png";
                    if (file.IsAbsolutePath() || file.Split('/').Contains("..") || file.Contains('\\') || file.GetExtension().ToLowerInvariant() != extension || !FileAccess.FileExists(root + file) || FileAccess.GetSha256(root + file) != entry.Value.GetProperty("sha256").GetString()) throw new FormatException("invalid asset or checksum");
                    var audio = AssetAudioSettings.Load(entry.Value);
                    if (extension == "png") { using var image = new Image(); if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(root + file)) != Error.Ok) throw new FormatException("invalid image"); }
                    else
                    {
                        using var stream = FileAccess.Open(root + file, FileAccess.ModeFlags.Read); byte[] header = stream?.GetBuffer(8192) ?? Array.Empty<byte>(); string codec = extension == "ogv" ? "7468656F7261" : "766F72626973";
                        if (header.Length < 4 || System.Text.Encoding.ASCII.GetString(header, 0, 4) != "OggS" || !Convert.ToHexString(header).Contains(codec, StringComparison.Ordinal)) throw new FormatException("invalid media");
                    }
                    overrides.Add(key, new(root + file, audio));
                }
                Packs.Add(new(folder, name, overrides));
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException) { PackErrors.Add(folder + ": " + error.Message + "; using original content"); }
        }
    }
    public void SetEnabledPacks(IEnumerable<string> ids)
    {
        if (!ReferenceEquals(ids, EnabledPacks)) { EnabledPacks.Clear(); EnabledPacks.AddRange(ids); }
        ReloadAssets();
    }
    public AudioStreamOggVorbis? AudioAsset(string family, string id)
    {
        // The disc path plays every music piece and sound through the one sound service (Sound(disc)); converted OGG
        // streams are the old pipeline's only.
        if (TitleLoop.DiscFields) throw new InvalidOperationException($"Installed {family} {id} requested on the disc path; use the sound service.");
        if (family is not ("music" or "sound")) return null;
        string key = family + "/" + id, path = ResolvedAssets.GetValueOrDefault(key, ""); if (path == "") return null;
        var stream = AudioStreamOggVorbis.LoadFromFile(path); if (stream == null) return null;
        stream.ResourceName=key;
        var metadata = AssetMetadata.GetValueOrDefault(key);
        stream.Loop = metadata.Mode == AudioLoopMode.Default ? family == "music" : metadata.Mode == AudioLoopMode.Samples;
        stream.LoopOffset = metadata.Mode == AudioLoopMode.Samples ? metadata.StartSample / metadata.SampleRate : 0; return stream;
    }
    public Texture2D? PortraitAsset(int character, bool right)
    {
        var key = (character, right); if (_portraitImages.TryGetValue(key, out var prepared)) return prepared;
        string asset = "graphics/dialogue.portrait." + character + (right ? ".right" : ".left");
        string path = ResolvedAssets.GetValueOrDefault(asset, ""); if (path == "") return null;
        using var image = Image.LoadFromFile(path); if (image == null) return null;
        prepared = ScaledTexture(image, SpriteScaling); _portraitImages.Add(key, prepared); return prepared;
    }
    public GDictionary FieldContent(Variant id)
    {
        // Reuse decoded resources within a field without retaining prior regions.
        _characterImages.Clear(); _portraitImages.Clear();
        string key = id.VariantType == Variant.Type.String ? id.AsString() : "field." + id.AsInt32(); string path = ResolvedAssets.GetValueOrDefault(key, ""); if (path == "") return new();
        Variant parsed;
        using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, path))
            parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
        using var parsedDocument = parsed; if (parsed.VariantType != Variant.Type.Dictionary) return new(); var document = parsed.AsGodotDictionary();
        if (document.GetValueOrDefault("schema").AsInt32() != 1 || document.GetValueOrDefault("textures").VariantType != Variant.Type.Dictionary) return new();
        var textures = new GDictionary();
        foreach (var pair in document["textures"].AsGodotDictionary())
        {
            string texturePath = ResolvedAssets.GetValueOrDefault(pair.Value.AsString(), ""); using var image = new Image();
            if (texturePath == "" || image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(texturePath)) != Error.Ok || image.GenerateMipmaps() != Error.Ok) return new();
            textures[pair.Key] = ImageTexture.CreateFromImage(image);
        }
        return new() { ["document"] = document, ["textures"] = textures };
    }
    /// <summary>Reads the installed binary data a field document names (its "data" table) by name.</summary>
    public Func<string, byte[]?> FieldData(GDictionary document)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (document.TryGetValue("data", out var table)) foreach (var pair in table.AsGodotDictionary()) names[pair.Key.AsString()] = pair.Value.AsString();
        return name => names.TryGetValue(name, out var key) && ResolvedAssets.TryGetValue(key, out var path) ? FileAccess.GetFileAsBytes(path) : null;
    }
    public GDictionary CharacterContent(string id)
    {
        if (id.StartsWith(DiscBankPrefix, StringComparison.Ordinal)) return DiscBankContent(id);
        string path = ResolvedAssets.GetValueOrDefault("character." + id, ""); if (path == "") return new(); Variant parsed;
        using (var sourceText = ClassDB.ClassCallStatic(NativeFiles, FileAccess.MethodName.GetFileAsString, path))
            parsed = ClassDB.ClassCallStatic(NativeJson, Json.MethodName.ParseString, sourceText);
        using var parsedDocument = parsed; if (parsed.VariantType != Variant.Type.Dictionary) return new();
        var definition = parsed.AsGodotDictionary(); if (definition.GetValueOrDefault("schema").AsInt32() != 1 || definition.GetValueOrDefault("frames").VariantType != Variant.Type.Dictionary) return new(); var images = new GDictionary();
        var frames = definition["frames"].AsGodotDictionary();
        foreach (var key in frames.Keys)
        {
            var frame = frames[key].AsGodotDictionary(); string texturePath = ResolvedAssets.GetValueOrDefault(frame.GetValueOrDefault("asset", "").AsString(), "");
            if (texturePath == "") return new();
            var authored = frame.GetValueOrDefault("size"); int authoredWidth = 0, authoredHeight = 0; var scaling = SpriteScaling;
            if (scaling.Enlarges && authored.VariantType == Variant.Type.Array && authored.AsGodotArray().Count == 2) { authoredWidth = authored.AsGodotArray()[0].AsInt32(); authoredHeight = authored.AsGodotArray()[1].AsInt32(); }
            var cacheKey = (texturePath, scaling, authoredWidth, authoredHeight);
            if (_characterImages.TryGetValue(cacheKey, out var cached)) images[key] = cached;
            else
            {
                using var image = new Image(); if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(texturePath)) != Error.Ok) return new();
                Texture2D texture;
                // The frame's authored size keeps drawing in original pixels. Community
                // images above the authored size are used as supplied.
                if (scaling.Enlarges && image.GetWidth() == authoredWidth && image.GetHeight() == authoredHeight) texture = ScaledTexture(image, scaling);
                else texture = ImageTexture.CreateFromImage(image);
                _characterImages[cacheKey] = texture; images[key] = texture;
            }
            // Layered drawings: one picture per layer on the frame's canvas, loaded like the frame picture.
            if (frame.TryGetValue("layers", out var layers)) for (int index = 0; index < layers.AsGodotArray().Count; index++)
            {
                string layerPath = ResolvedAssets.GetValueOrDefault(layers.AsGodotArray()[index].AsString(), ""); if (layerPath == "") return new();
                var layerKey = (layerPath, scaling, authoredWidth, authoredHeight);
                if (!_characterImages.TryGetValue(layerKey, out var layerTexture))
                {
                    using var layerImage = new Image(); if (layerImage.LoadPngFromBuffer(FileAccess.GetFileAsBytes(layerPath)) != Error.Ok) return new();
                    layerTexture = scaling.Enlarges && layerImage.GetWidth() == authoredWidth && layerImage.GetHeight() == authoredHeight ? ScaledTexture(layerImage, scaling) : ImageTexture.CreateFromImage(layerImage);
                    _characterImages[layerKey] = layerTexture;
                }
                images[key.AsString() + ".layer." + index] = layerTexture;
            }
        }
        var textures = new GDictionary();
        var effects = definition.GetValueOrDefault("model_effects", new GDictionary()).AsGodotDictionary();
        foreach (var pair in effects.GetValueOrDefault("textures", new GDictionary()).AsGodotDictionary())
        {
            string texturePath = ResolvedAssets.GetValueOrDefault(pair.Value.AsString(), ""); if (texturePath == "") return new();
            var cacheKey = (texturePath, TextureScaling.Original, 0, 0);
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
        string path = ResolvedAssets.GetValueOrDefault("font." + id, ""); if (path == "") return null;
        using var definition = System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsBytes(path));
        string texturePath = ResolvedAssets.GetValueOrDefault(definition.RootElement.GetProperty("texture").GetString()!, ""); if (texturePath == "") return null;
        using var image = Image.LoadFromFile(texturePath); if (image == null) return null;
        return Wol.Engine.Ui.BitmapFontAsset.Load(definition.RootElement, image, TextScaling.Factor);
    }
    public XenoRigAsset? RigContent(string id)
    {
        string key = "rig." + id, path = ResolvedAssets.GetValueOrDefault(key,""), definitionPath = ResolvedAssets.GetValueOrDefault(key + ".definition","");
        if (path == "" || definitionPath == "") return null;
        Node3D? scene = null;
        try
        {
            using var definition = JsonDocument.Parse(FileAccess.GetFileAsBytes(definitionPath)); var source = definition.RootElement;
            if (source.GetProperty("schema").GetInt32() != 1) return null;
            var plans = new Dictionary<string,RigAnimation>(StringComparer.Ordinal);
            foreach (var plan in source.GetProperty("plans").EnumerateObject())
                plans.Add(plan.Name,RigAnimation.Load(plan.Value));
            if (!plans.ContainsKey("0")) return null;
            using var document = new GltfDocument(); using var gltf = new GltfState();
            if (document.AppendFromBuffer(FileAccess.GetFileAsBytes(path),"",gltf) != Error.Ok) return null;
            // Retain constant channels: otherwise outgoing attack poses leak into the next clip.
            var generated = document.GenerateScene(gltf,30,false,false);
            if (generated is not Node3D root) { generated?.Free(); return null; } scene = root;
            var textures = new Dictionary<string,Texture2D>(StringComparer.Ordinal);
            if (source.TryGetProperty("materials",out var materials)) foreach (var material in materials.EnumerateObject())
            {
                string texturePath = ResolvedAssets.GetValueOrDefault(material.Value.GetString()!,""); using var image = new Image();
                if (texturePath == "" || image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(texturePath)) != Error.Ok) { scene.Free(); return null; }
                image.GenerateMipmaps(); textures.Add(material.Name,ImageTexture.CreateFromImage(image));
            }
            foreach (var child in scene.FindChildren("*","MeshInstance3D",true,false))
            {
                var mesh = (MeshInstance3D)child;
                for (int surface=0;surface<mesh.Mesh.GetSurfaceCount();surface++)
                    if (mesh.Mesh.SurfaceGetMaterial(surface) is StandardMaterial3D material && textures.TryGetValue(material.ResourceName,out var texture)) material.AlbedoTexture=texture;
            }
            return new(scene,plans);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or OverflowException)
        {
            scene?.Free(); return null;
        }
    }
}
