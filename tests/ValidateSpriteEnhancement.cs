using Godot;
using System;
using Wol.Engine.Display;
using Wol.Engine.World;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Checks 2x/4x/8x enhancement, independent art/text toggles and native-size rendering with synthetic art.</summary>
public partial class ValidateSpriteEnhancement : Node
{
    public override void _Ready()
    {
        try
        {
            const string root = "res://.cache/sprite-enhancement/";
            DirAccess.MakeDirRecursiveAbsolute(root);
            using var pixels = Image.CreateEmpty(3, 3, false, Image.Format.Rgba8); pixels.Fill(Colors.Transparent); pixels.SetPixel(1, 0, Colors.Red); pixels.SetPixel(0, 1, Colors.Red); pixels.SavePng(root + "sprite.png");
            string sourceHash = FileAccess.GetSha256(root + "sprite.png");
            var definition = Json.ParseString("""{"schema":1,"pixel_size":0.03125,"frames":{"1":{"asset":"fixture.sprite","size":[3,3],"offset":[1,2]}},"animations":{}}""").AsGodotDictionary();
            definition["frames"].AsGodotDictionary()["2"] = Json.ParseString("""{"asset":"fixture.sprite","size":[6,6],"offset":[0,0]}""");
            for (int view = 0; view < 5; view++) foreach (string name in new[] { "idle", "walk" }) definition["animations"].AsGodotDictionary()[name + "." + view] = Json.ParseString("""[{"frame":1,"ticks":2}]""").AsGodotArray();
            using (var file = FileAccess.Open(root + "character.json", FileAccess.ModeFlags.Write)) file.StoreString(Json.Stringify(definition));
            var display = new DisplaySettings();
            var assets = new XenogearsAssets { Display = display }; assets.ResolvedAssets["character.fixture"] = root + "character.json"; assets.ResolvedAssets["fixture.sprite"] = root + "sprite.png";
            if (display.SpriteScaling != new TextureScaling(2, false) || display.FontScaling != new TextureScaling(4, true)) throw new InvalidOperationException("Enhanced defaults are not 2x art and 4x text.");
            display.SetAssetScaling(false, 2, true, 4);
            if (assets.SpriteScaling.Enlarges || assets.TextScaling != new TextureScaling(4, true) || assets.InterfaceScaling("graphics/shop.names.1").Factor != 4 || assets.InterfaceScaling("graphics/shop.ui.frame").Enlarges) throw new InvalidOperationException("Disabling enhanced art changed text, or labels followed the art setting.");
            display.SetAssetScaling(true, 2, false, 4);
            if (assets.TextScaling.Enlarges || assets.SpriteScaling != new TextureScaling(2, false) || assets.InterfaceScaling("graphics/battle.names.0.12").Enlarges) throw new InvalidOperationException("Disabling enhanced text changed art.");
            display.SetAssetScaling(false, 2, true, 4); var original = assets.CharacterContent("fixture"); var originalTexture = (Texture2D)original["images"].AsGodotDictionary()["1"].AsGodotObject();
            if (originalTexture.GetSize() != new Vector2(3, 3) || originalTexture.GetInstanceId() != assets.CharacterContent("fixture")["images"].AsGodotDictionary()["1"].AsGodotObject().GetInstanceId()) throw new InvalidOperationException("Original sprite pixels or image reuse changed.");
            display.SetAssetScaling(true, 2, true, 4); var enhanced = assets.CharacterContent("fixture"); var enhancedTexture = (Texture2D)enhanced["images"].AsGodotDictionary()["1"].AsGodotObject();
            if (((Texture2D)enhanced["images"].AsGodotDictionary()["2"].AsGodotObject()).GetSize() != new Vector2(3, 3)) throw new InvalidOperationException("Image reuse ignored different authored sprite dimensions.");
            using var result = enhancedTexture.GetImage();
            if (result.GetSize() != new Vector2I(6, 6) || !result.GetPixel(2, 2).IsEqualApprox(Colors.Red) || result.GetPixel(3, 3).A != 0 || FileAccess.GetSha256(root + "sprite.png") != sourceHash) throw new InvalidOperationException("Enhancement failed to reconstruct the diagonal or modified source content.");
            var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
            var doc = Json.ParseString("""{"schema":1,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary();
            if (field.LoadField(doc, new()) != Error.Ok || field.SetCharacter("0", original["definition"].AsGodotDictionary(), original["images"].AsGodotDictionary()) != Error.Ok) throw new InvalidOperationException("Original fixture failed to bind.");
            var sprite = field.Actors["0"].GetNode<AnimatedSprite3D>("Sprite"); float footprint = originalTexture.GetWidth() * sprite.PixelSize; var anchor = sprite.Offset * sprite.PixelSize;
            if (field.SetCharacter("0", enhanced["definition"].AsGodotDictionary(), enhanced["images"].AsGodotDictionary()) != Error.Ok || !Mathf.IsEqualApprox(enhancedTexture.GetWidth() * sprite.PixelSize, footprint) || !anchor.IsEqualApprox(sprite.Offset * sprite.PixelSize)) throw new InvalidOperationException("Enhancement changed the sprite's size or foot anchor.");
            using var hd = Image.CreateEmpty(9, 9, false, Image.Format.Rgba8); hd.Fill(Colors.Green); hd.SavePng(root + "hd.png"); assets.ResolvedAssets["fixture.sprite"] = root + "hd.png";
            var packed = assets.CharacterContent("fixture"); var packedTexture = (Texture2D)packed["images"].AsGodotDictionary()["1"].AsGodotObject();
            if (packedTexture.GetSize() != new Vector2(9, 9) || field.SetCharacter("0", packed["definition"].AsGodotDictionary(), packed["images"].AsGodotDictionary()) != Error.Ok || !Mathf.IsEqualApprox(packedTexture.GetWidth() * sprite.PixelSize, footprint)) throw new InvalidOperationException("A higher-resolution replacement was filtered again or changed size.");
            assets.ResolvedAssets["fixture.sprite"] = root + "sprite.png";
            foreach (int factor in new[] { 4, 8 })
            {
                display.SetAssetScaling(true, factor, true, 4); var larger = assets.CharacterContent("fixture"); var largerTexture = (Texture2D)larger["images"].AsGodotDictionary()["1"].AsGodotObject();
                if (largerTexture.GetSize() != new Vector2(3 * factor, 3 * factor) || field.SetCharacter("0", larger["definition"].AsGodotDictionary(), larger["images"].AsGodotDictionary()) != Error.Ok || !Mathf.IsEqualApprox(largerTexture.GetWidth() * sprite.PixelSize, footprint) || !anchor.IsEqualApprox(sprite.Offset * sprite.PixelSize)) throw new InvalidOperationException($"{factor}x enhancement changed the sprite's size or foot anchor.");
            }
            display.SetAssetScaling(false, 8, true, 4);
            if (((Texture2D)assets.CharacterContent("fixture")["images"].AsGodotDictionary()["1"].AsGodotObject()).GetSize() != new Vector2(3, 3)) throw new InvalidOperationException("Disabling enhancement did not restore original pixels.");
            assets.Free(); display.Free(); field.QueueFree(); GD.Print("XENO_SPRITE_ENHANCEMENT_PASS original=1 diagonal=1 transparency=1 footprint=1 anchor=1 factors=2,4,8 independent_toggles=1 hd_pack_bypass=1 cache=1 source_unchanged=1"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
