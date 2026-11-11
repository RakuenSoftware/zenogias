using Godot;
using System;
using System.Text.Json;
using Xeno.Disc;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

public partial class XenogearsAssets
{
    /// <summary>Where Startup copies the discs (<c>disc1/</c>, <c>disc2/</c>).</summary>
    public string DiscRoot = "user://xenogears/";
    private XenoDiscSet? _discs;
    private readonly WorldMapProgram?[] _worldMapPrograms = new WorldMapProgram?[XenoDiscSet.DiscCount];

    /// <summary>The installed Disc 1 and Disc 2, opened once (sizes verified) and shared by every decoder.</summary>
    public XenoDiscSet Discs
    {
        get
        {
            if (_discs != null) return _discs;
            string root = ProjectSettings.GlobalizePath(DiscRoot);
            if (!XenoDiscSet.IsInstalled(root)) throw new InvalidOperationException($"The Xenogears discs are not installed at {root} (disc1/ and disc2/ with disc.json).");
            return _discs = XenoDiscSet.Open(root);
        }
    }

    /// <summary>The world-map program of an installed disc, read once.</summary>
    public WorldMapProgram WorldMapProgram(int disc) => _worldMapPrograms[disc - 1] ??= Xeno.WorldMapProgram.Load(Discs.Disc(disc));

    /// <summary>A world-map configuration decoded from the installed disc.</summary>
    public WorldMapPackage WorldMap(int disc, int configuration) => WorldMapPackage.Load(Discs, disc, configuration, WorldMapProgram(disc));

    /// <summary>
    /// The drawable world map decoded from the installed disc (<see cref="WorldMapScene"/>) in the field load format, with
    /// the party's sprite objects and sprite banks of <paramref name="party"/> (the converted map document, until the
    /// party actors come from the campaign) kept as they are.
    /// </summary>
    public GDictionary WorldMapContent(int disc, int configuration, GDictionary party)
    {
        var scene = WorldMapScene.Load(Discs.Disc(disc), WorldMap(disc, configuration));
        var (built, pictures) = WorldMapSceneDocument.Build(scene);
        using var parsed = Json.ParseString(JsonSerializer.Serialize(built));
        if (parsed.VariantType != Variant.Type.Dictionary) throw new InvalidOperationException("The decoded world-map document did not round-trip.");
        var document = parsed.AsGodotDictionary();
        // Sprite objects (the party) follow the map's own objects; their banks stay the party's.
        if (party.TryGetValue("objects", out var partyObjects))
        {
            var objects = document["objects"].AsGodotArray();
            foreach (var item in partyObjects.AsGodotArray()) if (item.AsGodotDictionary().GetValueOrDefault("sprite", false).AsBool()) objects.Add(item);
        }
        foreach (string key in new[] { "character_assets", "gear_assets" }) if (party.TryGetValue(key, out var value)) document[key] = value;
        var textures = new GDictionary();
        foreach (var (name, picture) in pictures)
        {
            using var image = Image.CreateFromData(picture.Width, picture.Height, false, Image.Format.Rgba8, picture.Pixels);
            if (image.GenerateMipmaps() != Error.Ok) throw new InvalidOperationException("Cannot prepare world-map picture " + name);
            textures[name] = ImageTexture.CreateFromImage(image);
        }
        return new() { ["document"] = document, ["textures"] = textures };
    }
}
