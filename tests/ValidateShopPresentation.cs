using Godot;
using System;
using Wol.Engine.World;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

public partial class ValidateShopPresentation : Node
{
    public override async void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true;
            string root = ""; foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--shop-root=")) root = argument[12..];
            using var fixture = Json.ParseString(FileAccess.GetFileAsString(root.PathJoin("presentation-cases.json"))).AsGodotDictionary();
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach (var pair in fixture["assets"].AsGodotDictionary()) assets.ResolvedAssets[pair.Key] = root.PathJoin(pair.Value.AsGodotDictionary()["file"].AsString());
            using var ui = Json.ParseString(FileAccess.GetFileAsString(root.PathJoin("shop-interface.json"))).AsGodotDictionary();
            using var glyphs = ui["glyphs"].AsGodotDictionary();
            var field = new FieldScene(); AddChild(field);
            if (field.LoadField(new() { ["schema"] = 1, ["models"] = new GArray(), ["objects"] = new GArray(), ["walkmeshes"] = new GArray() }, new()) != Error.Ok) throw new InvalidOperationException("Cannot prepare shared field presentation.");
            var menu = new ShopMenu(); AddChild(menu); RenderingServer.SetDefaultClearColor(Colors.Black);
            Control? retained = null; int checks = 0;
            foreach (var size in new[] { new Vector2I(960, 720), new Vector2I(1280, 720) })
            {
                if (DisplayServer.GetName() != "headless") GetWindow().Size = size;
                foreach (var sampleValue in fixture["samples"].AsGodotArray())
                {
                    using var sample = sampleValue.AsGodotDictionary(); int selection = sample["selection"].AsInt32(); string page = sample["page"].AsString();
                    if (menu.Show(field, new() { ["page"] = page, [page == "sell" ? "sell_category" : "selection"] = selection }) != Error.Ok) throw new InvalidOperationException("Cannot draw source shop menu.");
                    var control = (Control)field.ScreenQuads["shop.menu"]["control"].AsGodotObject();
                    if (retained != null && retained != control) throw new InvalidOperationException("Menu redraw replaced its shared control."); retained = control;
                    int index = 0;
                    foreach (var callValue in sample["draw_calls"].AsGodotArray())
                    {
                        using var call = callValue.AsGodotDictionary(); using var origin = call["origin"].AsGodotArray();
                        using var glyph = glyphs[call["glyph"].AsInt32().ToString()].AsGodotDictionary();
                        using var polygons = glyph["quads"].AsGodotArray();
                        for (int polygonIndex = polygons.Count - 1; polygonIndex >= 0; polygonIndex--)
                        {
                            using var polygon = polygons[polygonIndex].AsGodotDictionary(); if (!polygon.ContainsKey("texture")) continue;
                            var picture = control.GetChild<TextureRect>(index++); using var offset = polygon["offset"].AsGodotArray(); using var extent = polygon["size"].AsGodotArray();
                            if (picture.Position != new Vector2(origin[0].AsSingle() + offset[0].AsSingle(), origin[1].AsSingle() + offset[1].AsSingle()) || picture.Size != new Vector2(extent[0].AsSingle(), extent[1].AsSingle()) || picture.Texture.ResourceName != polygon["texture"].AsString() || picture.FlipH != polygon["flip_x"].AsBool() || picture.FlipV != polygon["flip_y"].AsBool()) throw new InvalidOperationException("Shared quad differs from original glyph call.");
                        }
                    }
                    if (control.GetChildCount() != index || field.ScreenQuads.Count != 1) throw new InvalidOperationException("Shop redraw retained stale polygons.");
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    var viewport = GetViewport().GetVisibleRect().Size; var fitted = new Vector2(Math.Min(viewport.X, viewport.Y * 4 / 3), Math.Min(viewport.Y, viewport.X * 3 / 4));
                    if (!field.DialogueLayer.Scale.IsEqualApprox(fitted / new Vector2(320, 224)) || !field.DialogueLayer.Position.IsEqualApprox((viewport - fitted) / 2)) throw new InvalidOperationException("Shop menu lost shared 4:3 framing.");
                    if (DisplayServer.GetName() != "headless")
                    {
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); if (image.SavePng(root.PathJoin($"{page}-{size.X}-{selection}.png")) != Error.Ok) throw new InvalidOperationException("Cannot capture rendered shop menu.");
                    }
                    checks++;
                }
            }
            if (menu.Show(field, new() { ["page"] = "main", ["selection"] = 2 }) != Error.Ok || menu.Show(field, new() { ["page"] = "main", ["selection"] = -1 }) != Error.InvalidParameter || menu.Show(field, new() { ["page"] = "main", ["selection"] = 3 }) != Error.InvalidParameter || menu.Show(field, new() { ["page"] = "sell", ["sell_category"] = 4 }) != Error.InvalidParameter || retained == null || retained.GetChildCount() != 8) throw new InvalidOperationException("Invalid selection changed the visible shop menu.");
            int buyChecks = 0; int confirmationChecks = 0; int sellChecks = 0; int selectorChecks = 0;
            foreach (var size in new[] { new Vector2I(960, 720), new Vector2I(1280, 720) })
            {
                if (DisplayServer.GetName() != "headless") GetWindow().Size = size;
                foreach (var sampleValue in fixture["buy_samples"].AsGodotArray())
                {
                    using var sample = sampleValue.AsGodotDictionary(); using var shop = sample["shop"].AsGodotDictionary();
                    if (menu.Show(field, shop, sample["source_tick"].AsInt32()) != Error.Ok) throw new InvalidOperationException("Cannot draw original buy rows.");
                    var control = (Control)field.ScreenQuads["shop.menu"]["control"].AsGodotObject();
                    if (control != retained) throw new InvalidOperationException("Buy page replaced the shared menu control.");
                    using var rasters = sample["rasters"].AsGodotArray(); int index = 0;
                    using var windows = ui["windows"].AsGodotDictionary(); using var boxes = windows[shop["page"].AsString() is "buy" or "sell_items" ? shop["page"].AsString() : "confirmation"].AsGodotArray(); using var fill = windows["fill_color"].AsGodotArray();
                    for (int boxIndex = boxes.Count - 1; boxIndex >= 0; boxIndex--)
                    {
                        using var box = boxes[boxIndex].AsGodotDictionary(); using var origin = box["origin"].AsGodotArray(); using var extent = box["size"].AsGodotArray();
                        var background = control.GetChild<ColorRect>(index++);
                        if (background.Position != new Vector2(origin[0].AsSingle(), origin[1].AsSingle()) || background.Size != new Vector2(extent[0].AsSingle(), extent[1].AsSingle()) || background.Color != new Color(fill[0].AsSingle(), fill[1].AsSingle(), fill[2].AsSingle(), fill[3].AsSingle())) throw new InvalidOperationException("Window fill differs from the original rectangle.");
                        using var parts = box["quads"].AsGodotArray();
                        for (int partIndex = parts.Count - 1; partIndex >= 0; partIndex--)
                        {
                            using var part = parts[partIndex].AsGodotDictionary(); using var position = part["offset"].AsGodotArray(); using var sizePart = part["size"].AsGodotArray(); var picture = control.GetChild<TextureRect>(index++);
                            if (picture.Position != new Vector2(position[0].AsSingle(), position[1].AsSingle()) || picture.Size != new Vector2(sizePart[0].AsSingle(), sizePart[1].AsSingle()) || picture.Texture.ResourceName != part["texture"].AsString() || picture.FlipH != part["flip_x"].AsBool() || picture.FlipV != part["flip_y"].AsBool()) throw new InvalidOperationException("Window frame differs from the original corner or edge geometry.");
                        }
                    }
                    for (int row = rasters.Count - 1; row >= 0; row--)
                    {
                        using var raster = rasters[row].AsGodotDictionary(); using var origin = raster["origin"].AsGodotArray(); using var extent = raster["size"].AsGodotArray();
                        var picture = control.GetChild<TextureRect>(index++); float brightness = raster["brightness"].AsSingle();
                        var expectedBlend = raster["blend"].AsString() == "add" ? CanvasItemMaterial.BlendModeEnum.Add : CanvasItemMaterial.BlendModeEnum.Mix;
                        if (picture.Position != new Vector2(origin[0].AsSingle(), origin[1].AsSingle()) || picture.Size != new Vector2(extent[0].AsSingle(), extent[1].AsSingle()) || picture.Texture.ResourceName != raster["texture"].AsString() || picture.Modulate != new Color(brightness, brightness, brightness, 1) || (picture.Material as CanvasItemMaterial)?.BlendMode != expectedBlend) throw new InvalidOperationException("Buy raster differs from original row geometry or availability tint.");
                    }
                    using var calls = sample["glyphs"].AsGodotArray();
                    for (int callIndex = calls.Count - 1; callIndex >= 0; callIndex--)
                    {
                        using var call = calls[callIndex].AsGodotDictionary(); using var origin = call["origin"].AsGodotArray(); using var glyph = glyphs[call["glyph"].AsInt32().ToString()].AsGodotDictionary(); using var polygons = glyph["quads"].AsGodotArray();
                        for (int polygonIndex = polygons.Count - 1; polygonIndex >= 0; polygonIndex--)
                        {
                            using var polygon = polygons[polygonIndex].AsGodotDictionary(); if (!polygon.ContainsKey("texture")) continue;
                            using var offset = polygon["offset"].AsGodotArray(); using var extent = polygon["size"].AsGodotArray(); var picture = control.GetChild<TextureRect>(index++);
                            if (picture.Position != new Vector2(origin[0].AsSingle() + offset[0].AsSingle(), origin[1].AsSingle() + offset[1].AsSingle()) || picture.Size != new Vector2(extent[0].AsSingle(), extent[1].AsSingle()) || picture.Texture.ResourceName != polygon["texture"].AsString()) throw new InvalidOperationException("Pending quantity differs from original glyph call.");
                        }
                    }
                    if (shop["page"].AsString() == "sell_equipped")
                    {
                        using var outline = sample["outline"].AsGodotArray();
                        for (int edgeIndex = outline.Count - 1; edgeIndex >= 0; edgeIndex--)
                        {
                            using var edge = outline[edgeIndex].AsGodotDictionary(); using var position = edge["origin"].AsGodotArray(); using var extent = edge["size"].AsGodotArray();
                            var line = control.GetChild<ColorRect>(index++);
                            if (line.Position != new Vector2(position[0].AsSingle(), position[1].AsSingle()) || line.Size != new Vector2(extent[0].AsSingle(), extent[1].AsSingle()) || line.Color != new Color(1, 0, 0, 1)) throw new InvalidOperationException("Equipped selector outline differs from original line geometry.");
                        }
                    }
                    else
                    {
                        using var cursor = sample["cursor"].AsGodotDictionary(); using var cursorOrigin = cursor["origin"].AsGodotArray(); using var cursorGlyph = glyphs[cursor["glyph"].AsInt32().ToString()].AsGodotDictionary(); using var cursorPolygons = cursorGlyph["quads"].AsGodotArray(); using var cursorQuad = cursorPolygons[0].AsGodotDictionary();
                        using var cursorSize = cursor["size"].AsGodotArray(); var cursorPicture = control.GetChild<TextureRect>(index++);
                        if (cursorPicture.Position != new Vector2(cursorOrigin[0].AsSingle(), cursorOrigin[1].AsSingle()) || cursorPicture.Size != new Vector2(cursorSize[0].AsSingle(), cursorSize[1].AsSingle()) || cursorPicture.Texture.ResourceName != cursorQuad["texture"].AsString()) throw new InvalidOperationException("Row cursor differs from the original animation clock or row placement.");
                    }
                    if (control.GetChildCount() != index) throw new InvalidOperationException("Buy page retained stale main menu polygons.");
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    var viewport = GetViewport().GetVisibleRect().Size; var fitted = new Vector2(Math.Min(viewport.X, viewport.Y * 4 / 3), Math.Min(viewport.Y, viewport.X * 3 / 4));
                    if (!field.DialogueLayer.Scale.IsEqualApprox(fitted / new Vector2(320, 224)) || !field.DialogueLayer.Position.IsEqualApprox((viewport - fitted) / 2)) throw new InvalidOperationException("Buy page lost shared 4:3 framing.");
                    if (DisplayServer.GetName() != "headless")
                    {
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); if (image.SavePng(root.PathJoin($"{shop["page"].AsString()}-{size.X}-{buyChecks + confirmationChecks + sellChecks + selectorChecks}.png")) != Error.Ok) throw new InvalidOperationException("Cannot capture buy rows.");
                    }
                    if (shop["page"].AsString() == "buy") buyChecks++; else if (shop["page"].AsString() == "sell_items") sellChecks++; else if (shop["page"].AsString() == "sell_equipped") selectorChecks++; else confirmationChecks++;
                }
            }
            int retainedCount = retained?.GetChildCount() ?? -1;
            foreach (var invalid in new[] {
                new GDictionary { ["page"] = "sell_equipped", ["equipped_members"] = new GArray { 2, 0 }, ["equipped_cursor"] = 0 },
                new GDictionary { ["page"] = "sell_equipped", ["equipped_members"] = new GArray { 0, 2, 10 }, ["equipped_cursor"] = 3 },
                new GDictionary { ["page"] = "sell_equipped", ["equipped_members"] = new GArray { .5 }, ["equipped_cursor"] = 0 } })
                if (menu.Show(field, invalid) != Error.InvalidParameter || retained == null || retained.GetChildCount() != retainedCount) throw new InvalidOperationException("Invalid equipped selector changed its existing presentation.");
            GD.Print($"XENO_SHOP_PRESENTATION_PASS source_states={checks} buy_states={buyChecks} confirmation_states={confirmationChecks} sell_states={sellChecks} selector_states={selectorChecks} shared_renderer=1 source_glyph_geometry=1 source_cursor=1 control_reuse=1 framing_4_3=1 full_shop_unverified=1"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
