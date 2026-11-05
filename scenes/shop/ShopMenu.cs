using Godot;
using System;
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

    public Error Show(FieldScene field, GDictionary shop, int sourceTick = 0)
    {
        if (!IsInstanceValid(field) || sourceTick < 0) return Error.InvalidParameter;
        string page = shop.GetValueOrDefault("page", "").AsString();
        if (page is not ("main" or "buy")) return Error.Unavailable;
        int selection = 0;
        if (page == "main")
        {
            var value = shop.GetValueOrDefault("selection");
            if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble()) || value.AsDouble() < 0 || value.AsDouble() > 2) return Error.InvalidParameter;
            selection = value.AsInt32();
        }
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
        if (page == "main")
        {
            for (int index = 0; index < entries.Count; index++)
            {
                using var entry = entries[index].AsGodotDictionary();
                layout.Add((entry["orb"].AsInt32() + (index == selection ? menu["selected_orb_offset"].AsInt32() : 0), origin[0].AsSingle(), origin[1].AsSingle(), 0));
                layout.Add((entry["label"].AsInt32(), origin[0].AsSingle(), origin[1].AsSingle(), 1));
            }
            using var cursors = menu["cursors"].AsGodotArray(); using var cursor = cursors[selection].AsGodotArray();
            layout.Add((menu["cursor_glyph"].AsInt32(), cursor[0].AsSingle(), cursor[1].AsSingle(), 2));
        }
        var raster = new List<(GDictionary Label, float X, float Y, Color Tint, string Blend)>();
        if (page == "buy")
        {
            if (shop.GetValueOrDefault("stock").VariantType != Variant.Type.Array || shop.GetValueOrDefault("basket").VariantType != Variant.Type.Array || shop.GetValueOrDefault("buy_available").VariantType != Variant.Type.Array) return Error.InvalidParameter;
            using var stock = shop["stock"].AsGodotArray(); using var basket = shop["basket"].AsGodotArray(); using var available = shop["buy_available"].AsGodotArray();
            if (stock.Count > 8 || basket.Count != stock.Count || available.Count != 8) return Error.InvalidParameter;
            using var rows = _interface["buy_rows"].AsGodotDictionary(); using var nameOrigin = rows["name_origin"].AsGodotArray(); using var priceOrigin = rows["price_origin"].AsGodotArray(); using var quantityX = rows["quantity_x"].AsGodotArray();
            using var names = _interface["names"].AsGodotDictionary(); using var prices = _interface["prices"].AsGodotDictionary();
            var cursorValue = shop.GetValueOrDefault("cursor");
            if (cursorValue.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(cursorValue.AsDouble()) || cursorValue.AsDouble() != Math.Truncate(cursorValue.AsDouble()) || cursorValue.AsDouble() < 0 || cursorValue.AsDouble() > 7) return Error.InvalidParameter;
            using var cursor = rows["cursor"].AsGodotDictionary(); using var cursorOrigin = cursor["origin"].AsGodotArray(); using var frames = cursor["glyphs"].AsGodotArray();
            int frame = (int)(((long)sourceTick + (cursor["advance_before_draw"].AsBool() ? 1 : 0)) / cursor["frame_ticks"].AsInt32() % frames.Count);
            layout.Add((frames[frame].AsInt32(), cursorOrigin[0].AsSingle(), cursorOrigin[1].AsSingle() + cursorValue.AsInt32() * rows["row_height"].AsSingle(), 2));
            for (int row = 0; row < stock.Count; row++)
            {
                using var item = stock[row].AsGodotDictionary(); string id = item["item"].AsInt32().ToString();
                var quantity = basket[row]; if (quantity.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(quantity.AsDouble()) || quantity.AsDouble() != Math.Truncate(quantity.AsDouble()) || quantity.AsDouble() < 0 || quantity.AsDouble() > 99) return Error.InvalidParameter;
                if (!names.ContainsKey(id) || !prices.ContainsKey(id)) return Error.FileMissingDependencies;
                int flag = available[row].AsInt32(); if (flag is not (0 or 128)) return Error.InvalidParameter;
                float brightness = flag == 128 ? 1 : rows["unavailable_tint"].AsSingle(); var tint = new Color(brightness, brightness, brightness, 1);
                float y = row * rows["row_height"].AsSingle();
                raster.Add((names[id].AsGodotDictionary(), nameOrigin[0].AsSingle(), nameOrigin[1].AsSingle() + y, tint, flag == 128 ? "mix" : rows["unavailable_blend"].AsString()));
                raster.Add((prices[id].AsGodotDictionary(), priceOrigin[0].AsSingle(), priceOrigin[1].AsSingle() + y, tint, flag == 128 ? "mix" : rows["unavailable_blend"].AsString()));
                int pending = quantity.AsInt32();
                if (pending > 0)
                {
                    float quantityY = rows["quantity_y"].AsSingle() + y;
                    layout.Add((rows["quantity_marker"].AsInt32(), quantityX[0].AsSingle(), quantityY, 1));
                    if (pending >= 10) layout.Add((pending / 10, quantityX[1].AsSingle(), quantityY, 1));
                    layout.Add((pending % 10, quantityX[2].AsSingle(), quantityY, 1));
                }
            }
            int selected = cursorValue.AsInt32();
            if (selected < stock.Count)
            {
                using var item = stock[selected].AsGodotDictionary(); using var descriptions = _interface["descriptions"].AsGodotDictionary(); using var position = rows["description_origin"].AsGodotArray();
                string id = item["item"].AsInt32().ToString(); if (!descriptions.ContainsKey(id)) return Error.FileMissingDependencies;
                raster.Add((descriptions[id].AsGodotDictionary(), position[0].AsSingle(), position[1].AsSingle(), Colors.White, "mix"));
            }
            using var stored = rows["stored_label"].AsGodotDictionary(); using var storedOrigin = stored["origin"].AsGodotArray(); using var text = _interface["text"].AsGodotDictionary();
            raster.Add((text[stored["id"].AsInt32().ToString()].AsGodotDictionary(), storedOrigin[0].AsSingle(), storedOrigin[1].AsSingle(), Colors.White, "mix"));
            var storedCount = shop.GetValueOrDefault("stored_count");
            if (storedCount.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(storedCount.AsDouble()) || storedCount.AsDouble() != Math.Truncate(storedCount.AsDouble()) || storedCount.AsDouble() < 0 || storedCount.AsDouble() > 99) return Error.InvalidParameter;
            using var counts = _interface["counts"].AsGodotDictionary(); using var countOrigin = rows["stored_count_origin"].AsGodotArray();
            raster.Add((counts[storedCount.AsInt32().ToString()].AsGodotDictionary(), countOrigin[0].AsSingle(), countOrigin[1].AsSingle(), Colors.White, "mix"));
        }
        var polygonsByLayer = new List<(GDictionary Quad, int Layer)>();
        if (page == "buy")
        {
            using var windows = _interface["windows"].AsGodotDictionary(); using var boxes = windows["buy"].AsGodotArray();
            foreach (var value in boxes)
            {
                using var box = value.AsGodotDictionary(); using var parts = box["quads"].AsGodotArray();
                foreach (var part in parts) polygonsByLayer.Add((part.AsGodotDictionary().Duplicate(), -1));
                polygonsByLayer.Add((new GDictionary { ["offset"] = box["origin"], ["size"] = box["size"], ["color"] = windows["fill_color"] }, -1));
            }
        }
        foreach (var placement in layout)
        {
            using var glyph = glyphs[placement.Glyph.ToString()].AsGodotDictionary(); using var polygons = glyph["quads"].AsGodotArray();
            foreach (var value in polygons)
            {
                using var polygon = value.AsGodotDictionary(); if (!polygon.ContainsKey("texture")) continue;
                string key = polygon["texture"].AsString();
                using var offset = polygon["offset"].AsGodotArray();
                polygonsByLayer.Add((new GDictionary { ["texture"] = key, ["offset"] = new GArray { placement.X + offset[0].AsSingle(), placement.Y + offset[1].AsSingle() }, ["size"] = polygon["size"], ["flip_x"] = polygon["flip_x"], ["flip_y"] = polygon["flip_y"] }, placement.Layer));
            }
        }
        foreach (var label in raster)
        {
            using var record = label.Label; string key = record["texture"].AsString();
            polygonsByLayer.Add((new GDictionary { ["texture"] = key, ["offset"] = new GArray { label.X, label.Y }, ["size"] = record["size"], ["color"] = new GArray { label.Tint.R, label.Tint.G, label.Tint.B, label.Tint.A }, ["blend"] = label.Blend }, 0));
        }
        foreach (var entry in polygonsByLayer)
        {
            if (!entry.Quad.ContainsKey("texture")) continue;
            string key = entry.Quad["texture"].AsString();
            if (!_textures.TryGetValue(key, out var texture))
            {
                string path = assets.ResolvedAssets.GetValueOrDefault(key, "").AsString(); if (path == "") return Error.FileMissingDependencies;
                using var image = Image.LoadFromFile(path); if (image == null) return Error.FileCorrupt;
                texture = ImageTexture.CreateFromImage(image); texture.ResourceName = key; _textures[key] = texture;
            }
            entry.Quad["texture"] = texture;
        }
        // The menu submits separate label/orb buffers to its ordering table;
        // the final draw places the orbs behind labels, with the cursor above.
        var quads = new GArray();
        for (int layer = -1; layer < 3; layer++) for (int index = polygonsByLayer.Count - 1; index >= 0; index--) if (polygonsByLayer[index].Layer == layer) quads.Add(polygonsByLayer[index].Quad);
        return field.PresentCommand(new() { ["type"] = "screen.quads.show", ["args"] = new GDictionary { ["key"] = "shop.menu", ["screen_position"] = new GArray { 0, 0 }, ["quads"] = quads } });
    }
}
