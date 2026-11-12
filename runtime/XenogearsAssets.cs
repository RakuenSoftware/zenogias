using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Wol.Engine.Display;
using Wol.Engine.Install;
using Xeno.Disc;
using GArray = Godot.Collections.Array;

namespace Xeno;

/// <summary>
/// The game's content owner over the copy install: the discs (<see cref="Discs"/>), the decoders' scaled pictures, the one
/// sound service, and the community audiovisual packs that replace a disc movie or music piece by its logical name
/// (<see cref="Replacement"/>). Nothing converted is read.
/// </summary>
public partial class XenogearsAssets : Node
{
    public string Failure = "", PackRoot = "user://packs/";
    public readonly List<ContentPack> Packs = new();
    public readonly List<string> EnabledPacks = new(), PackErrors = new();
    /// <summary>Shared display preferences; the autoload in the running game.</summary>
    public DisplaySettings? Display { get; set; }
    /// <summary>Enhanced 2D art (sprites, portraits, menus, interface tiles); original pixels when disabled.</summary>
    public TextureScaling SpriteScaling => Display?.SpriteScaling ?? new(DisplaySettings.DefaultSpriteScale, false);
    /// <summary>Enhanced text (dialogue font and pre-rendered labels); original pixels when disabled.</summary>
    public TextureScaling TextScaling => Display?.FontScaling ?? new(DisplaySettings.DefaultFontScale, true);
    public override void _Ready()
    {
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
    private void OnAssetScalingChanged() => Revision = unchecked(Revision + 1);
    /// <summary>Whether the copy install (disc1/, disc2/ with disc.json) is at <see cref="TitleLoop.DiscRoot"/>.</summary>
    public static bool CopiedDiscsInstalled => Xeno.Disc.XenoDiscSet.IsInstalled(ProjectSettings.GlobalizePath(TitleLoop.DiscRoot));
    /// <summary>Texture at the requested enlargement; draw sizes stay in original pixels.</summary>
    private static ImageTexture ScaledTexture(Image image, TextureScaling scaling)
    {
        if (!scaling.Enlarges) return ImageTexture.CreateFromImage(image);
        using var enlarged = scaling.Apply(image); return ImageTexture.CreateFromImage(enlarged);
    }
    public long Revision { get; private set; }
    /// <summary>Checks the copy install and binds the enabled packs. The discs are read on demand (each read checks its file's
    /// size; install verified every hash), so the start reads only the two disc.json indexes.</summary>
    public void ReloadAssets()
    {
        Revision = unchecked(Revision + 1); Failure = "";
        if (!CopiedDiscsInstalled) { Failure = "Provide your US Xenogears Disc1 and Disc2 images to install the game content."; return; }
        ScanPacks();
    }

    /// <summary>
    /// The audiovisual replacement for logical asset <paramref name="key"/> from the enabled packs (a later enabled pack wins),
    /// or null to keep the disc's own. The disc path asks for a movie when it plays one (<see cref="MovieKey"/>) and for a music
    /// piece when the sound driver opens it (<c>music/N</c>, the driver's piece number).
    /// </summary>
    public ContentOverride? Replacement(string key)
    {
        ContentOverride? found = null;
        foreach (string id in EnabledPacks) foreach (var pack in Packs) if (pack.Id == id && pack.Assets.TryGetValue(key, out var entry)) found = entry;
        return found;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^text/(field\.d[12]\.[0-9]{4}|table\.d[12]\.[a-z]+\.[0-9]+)$")]
    private static partial System.Text.RegularExpressions.Regex TextKey();

    /// <summary>
    /// The game's rule for content packs: the format of a logical asset a pack may replace, null for anything else (event
    /// and script data are never replaceable). Movies (boot_movie, opening_movie, stars_movie, fmv/D.N), music/N and
    /// sound/N, pictures (title, menu_*, graphics/*), and message text: <c>text/field.dD.NNNN</c> replaces messages of
    /// field NNNN's dialogue block on disc D, <c>text/table.dD.ARCHIVE.N</c> entries of a text table.
    /// </summary>
    public static ContentFormat? PackFormat(string key)
    {
        if (key is "boot_movie" or "opening_movie" or "stars_movie" || key.StartsWith("fmv/", StringComparison.Ordinal)) return ContentFormat.Video;
        if (key.StartsWith("music/", StringComparison.Ordinal) || key.StartsWith("sound/", StringComparison.Ordinal)) return ContentFormat.Audio;
        if (key == "title" || key.StartsWith("menu_", StringComparison.Ordinal) || key.StartsWith("graphics/", StringComparison.Ordinal)) return ContentFormat.Picture;
        return TextKey().IsMatch(key) ? ContentFormat.Replacements : null;
    }

    private readonly Dictionary<string, ContentReplacements> _replacementDocuments = new(StringComparer.Ordinal);

    /// <summary>The replacement document the enabled packs give for <paramref name="key"/> (a later enabled pack wins), or
    /// null. A document is read once; <see cref="ScanPacks"/> has already checked it against its recorded SHA-256.</summary>
    public ContentReplacements? Replacements(string key)
    {
        if (Replacement(key) is not { } found) return null;
        if (!_replacementDocuments.TryGetValue(found.Path, out var document)) _replacementDocuments[found.Path] = document = new ContentReplacements(FileAccess.GetFileAsBytes(found.Path));
        return document;
    }

    /// <summary>Field <paramref name="field"/>'s dialogue block on disc <paramref name="disc"/> as the enabled packs leave it:
    /// the disc's own block, or that block with the pack's messages in place (<see cref="XenoText.Replace"/>).</summary>
    public byte[] FieldDialogue(XenoDisc disc, int field, byte[] block) =>
        Replacements($"text/field.d{disc.DiscNumber}.{field:0000}") is { } document ? XenoText.Replace(block, document, XenoFont.Load(disc)) : block;

    /// <summary>The logical name of the movie in directory 0x19 file <paramref name="file"/> of disc <paramref name="disc"/>: the
    /// title's three (<see cref="MovieView.TitleMovies"/>: boot_movie, opening_movie, stars_movie), every other one
    /// <c>fmv/DISC.FILE</c>.</summary>
    public static string MovieKey(int disc, int file)
    {
        foreach (var (key, source) in MovieView.TitleMovies) if (source == (disc, file)) return key;
        return FormattableString.Invariant($"fmv/{disc}.{file}");
    }

    /// <summary>A music replacement as a stream: it loops from zero (or from its loop_start), or plays once with loop_start null.</summary>
    public AudioStreamOggVorbis? MusicReplacement(int music)
    {
        string key = FormattableString.Invariant($"music/{music}");
        if (Replacement(key) is not { } entry) return null;
        var stream = AudioStreamOggVorbis.LoadFromFile(entry.Path); if (stream == null) return null;
        stream.ResourceName = key;
        stream.Loop = entry.Audio.Mode != AudioLoopMode.None;
        stream.LoopOffset = entry.Audio.Mode == AudioLoopMode.Samples ? entry.Audio.StartSample / entry.Audio.SampleRate : 0;
        return stream;
    }

    public void ScanPacks()
    {
        Packs.Clear(); PackErrors.Clear(); _replacementDocuments.Clear(); if (!DirAccess.DirExistsAbsolute(PackRoot)) return;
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
                    string key = entry.Name; var format = PackFormat(key) ?? throw new FormatException("executable or unsupported override"); string extension = ContentPackInstaller.Extension(format);
                    string file = entry.Value.GetProperty("file").GetString() ?? throw new FormatException("Invalid asset path.");
                    if (file.IsAbsolutePath() || file.Split('/').Contains("..") || file.Contains('\\') || file.GetExtension().ToLowerInvariant() != extension || !FileAccess.FileExists(root + file) || FileAccess.GetSha256(root + file) != entry.Value.GetProperty("sha256").GetString()) throw new FormatException("invalid asset or checksum");
                    var audio = AssetAudioSettings.Load(entry.Value);
                    if (format == ContentFormat.Picture) { using var image = new Image(); if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(root + file)) != Error.Ok) throw new FormatException("invalid image"); }
                    else if (format == ContentFormat.Replacements)
                    {
                        try { _ = new ContentReplacements(FileAccess.GetFileAsBytes(root + file)); }
                        catch (System.IO.InvalidDataException error) { throw new FormatException(error.Message); }
                    }
                    else
                    {
                        using var stream = FileAccess.Open(root + file, FileAccess.ModeFlags.Read); byte[] header = stream?.GetBuffer(8192) ?? Array.Empty<byte>();
                        if (!ContentPackInstaller.OggStream(header, format)) throw new FormatException("invalid media");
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
        ScanPacks(); Revision = unchecked(Revision + 1);
    }

    /// <summary>A sprite bank named by <see cref="DiscBank"/> ("disc:DISC:DIRECTORY:NUMBER"), decoded from the copied disc.</summary>
    public Godot.Collections.Dictionary CharacterContent(string id)
    {
        if (!id.StartsWith(DiscBankPrefix, StringComparison.Ordinal)) throw new ArgumentException("A sprite bank is read from a disc directory file (disc:DISC:DIRECTORY:NUMBER), not " + id);
        return DiscBankContent(id);
    }
}
