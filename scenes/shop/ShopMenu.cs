using Godot;
using System.Collections.Generic;
using Wol.Engine.World;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>Projects the original shop menu graphics through shared screen quads.</summary>
public partial class ShopMenu : Node
{
    private GDictionary _interface = new();
    private readonly Dictionary<string, Texture2D> _textures = new();

    public Error ShowMain(FieldScene field, int selection)
    {
        if (!IsInstanceValid(field) || selection is < 0 or > 2) return Error.InvalidParameter;
        var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
        if (_interface.Count == 0)
        {
            string path = assets.ResolvedAssets.GetValueOrDefault("shop.interface", "").AsString();
            if (path == "") return Error.FileMissingDependencies;
            using var parsed = Json.ParseString(FileAccess.GetFileAsString(path));
            if (parsed.VariantType != Variant.Type.Dictionary) return Error.FileCorrupt;
            _interface = parsed.AsGodotDictionary().Duplicate(true);
            if (_interface.GetValueOrDefault("glyphs").VariantType != Variant.Type.Dictionary || _interface.GetValueOrDefault("main_menu").VariantType != Variant.Type.Dictionary) return Error.FileCorrupt;
        }
        using var menu = _interface["main_menu"].AsGodotDictionary(); using var glyphs = _interface["glyphs"].AsGodotDictionary();
        using var entries = menu["entries"].AsGodotArray(); using var origin = menu["origin"].AsGodotArray();
        var layout = new List<(int Glyph, float X, float Y, int Layer)>();
        for (int index = 0; index < entries.Count; index++)
        {
            using var entry = entries[index].AsGodotDictionary();
            layout.Add((entry["orb"].AsInt32() + (index == selection ? menu["selected_orb_offset"].AsInt32() : 0), origin[0].AsSingle(), origin[1].AsSingle(), 0));
            layout.Add((entry["label"].AsInt32(), origin[0].AsSingle(), origin[1].AsSingle(), 1));
        }
        using var cursors = menu["cursors"].AsGodotArray(); using var cursor = cursors[selection].AsGodotArray();
        layout.Add((menu["cursor_glyph"].AsInt32(), cursor[0].AsSingle(), cursor[1].AsSingle(), 2));
        var polygonsByLayer = new List<(GDictionary Quad, int Layer)>();
        foreach (var placement in layout)
        {
            using var glyph = glyphs[placement.Glyph.ToString()].AsGodotDictionary(); using var polygons = glyph["quads"].AsGodotArray();
            foreach (var value in polygons)
            {
                using var polygon = value.AsGodotDictionary(); if (!polygon.ContainsKey("texture")) continue;
                string key = polygon["texture"].AsString();
                if (!_textures.TryGetValue(key, out var texture))
                {
                    string path = assets.ResolvedAssets.GetValueOrDefault(key, "").AsString(); if (path == "") return Error.FileMissingDependencies;
                    using var image = Image.LoadFromFile(path); if (image == null) return Error.FileCorrupt;
                    texture = ImageTexture.CreateFromImage(image); texture.ResourceName = key; _textures[key] = texture;
                }
                using var offset = polygon["offset"].AsGodotArray();
                polygonsByLayer.Add((new GDictionary { ["texture"] = texture, ["offset"] = new GArray { placement.X + offset[0].AsSingle(), placement.Y + offset[1].AsSingle() }, ["size"] = polygon["size"], ["flip_x"] = polygon["flip_x"], ["flip_y"] = polygon["flip_y"] }, placement.Layer));
            }
        }
        // The menu submits separate label/orb buffers to its ordering table;
        // the final draw places the orbs behind labels, with the cursor above.
        var quads = new GArray();
        for (int layer = 0; layer < 3; layer++) for (int index = polygonsByLayer.Count - 1; index >= 0; index--) if (polygonsByLayer[index].Layer == layer) quads.Add(polygonsByLayer[index].Quad);
        return field.PresentCommand(new() { ["type"] = "screen.quads.show", ["args"] = new GDictionary { ["key"] = "shop.main", ["screen_position"] = new GArray { 0, 0 }, ["quads"] = quads } });
    }
}
