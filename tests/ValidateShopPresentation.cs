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
                    using var sample = sampleValue.AsGodotDictionary(); int selection = sample["selection"].AsInt32();
                    if (menu.ShowMain(field, selection) != Error.Ok) throw new InvalidOperationException("Cannot draw source shop menu.");
                    var control = (Control)field.ScreenQuads["shop.main"]["control"].AsGodotObject();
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
                        using var image = GetViewport().GetTexture().GetImage(); if (image.SavePng(root.PathJoin($"main-{size.X}-{selection}.png")) != Error.Ok) throw new InvalidOperationException("Cannot capture rendered shop menu.");
                    }
                    checks++;
                }
            }
            if (menu.ShowMain(field, -1) != Error.InvalidParameter || menu.ShowMain(field, 3) != Error.InvalidParameter || retained == null || retained.GetChildCount() != 8) throw new InvalidOperationException("Invalid selection changed the visible shop menu.");
            GD.Print($"XENO_SHOP_PRESENTATION_PASS source_states={checks} shared_renderer=1 source_glyph_geometry=1 source_cursor=1 control_reuse=1 framing_4_3=1 full_shop_unverified=1"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
