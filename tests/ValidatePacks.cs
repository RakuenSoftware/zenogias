using Godot;
using System;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno.Tests;

public partial class ValidatePacks : Node
{
    public override void _Ready()
    {
        var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string root = assets.PackRoot; var enabled = assets.EnabledPacks.Duplicate();
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true; if (assets.Failure != "") throw new InvalidOperationException(assets.Failure); var program = assets.EventProgram.Duplicate(true); var originalSize = assets.TitleTexture!.GetSize(); assets.PackRoot = "res://.cache/csharp-pack-runtime/";
            foreach (string id in new[] {"fixture-a","fixture-b"})
            {
                string path = assets.PackRoot.PathJoin(id)+"/"; DirAccess.MakeDirRecursiveAbsolute(path); using var image = Image.CreateEmpty(640,448,false,Image.Format.Rgb8); image.Fill(id=="fixture-a"?Colors.Blue:Colors.Green); image.SavePng(path+"title.png"); using var letter = Image.CreateEmpty(88,18,false,Image.Format.Rgba8); letter.Fill(Colors.White); letter.SavePng(path+"letter.png");
                foreach (string file in new[] {"movie.ogv","music.ogg"}) { using var destination = FileAccess.Open(path+file,FileAccess.ModeFlags.Write); destination.StoreBuffer(FileAccess.GetFileAsBytes("res://.cache/pack-fixtures/"+file)); }
                var overrides = new GDictionary(); foreach (var pair in new[]{("title","title.png"),("menu_new_game","letter.png"),("opening_movie","movie.ogv"),("music/fixture","music.ogg")}) overrides[pair.Item1] = new GDictionary { ["file"] = pair.Item2,["sha256"] = FileAccess.GetSha256(path+pair.Item2) };
                using var manifest = FileAccess.Open(path+"pack.json",FileAccess.ModeFlags.Write); manifest.StoreString(Json.Stringify(new GDictionary { ["schema"] = 1,["id"] = id,["name"] = id,["assets"] = overrides }));
            }
            assets.SetEnabledPacks(new() {"fixture-a","fixture-b"});
            if (assets.Failure != "" || assets.Packs.Count!=2 || assets.TitleTexture!.GetSize()!=new Vector2(640,448) || !assets.TitleTexture.GetImage().GetPixel(0,0).IsEqualApprox(Colors.Green) || ((Texture2D)assets.MenuTextures["new_game"].AsGodotObject()).GetSize()!=new Vector2(88,18) || assets.MenuSizes["new_game"].AsVector2()!=new Vector2(44,9) || assets.AudioAsset("music","fixture")==null || ((VideoStreamTheora)assets.OpeningMovie!).File != assets.PackRoot+"fixture-b/movie.ogv" || !assets.EventProgram.RecursiveEqual(program)) throw new InvalidOperationException("Ordered audiovisual override changed original event data or menu dimensions.");
            assets.SetEnabledPacks(new() {"fixture-b","fixture-a"}); if (!assets.TitleTexture!.GetImage().GetPixel(0,0).IsEqualApprox(Colors.Blue)) throw new InvalidOperationException("Override priority is reversed.");
            // A pack is rejected as a whole if it tries to replace executable event data.
            string bad = assets.PackRoot+"fixture-b/pack.json"; var parsed = Json.ParseString(FileAccess.GetFileAsString(bad)).AsGodotDictionary(); parsed["assets"].AsGodotDictionary()["title_events"] = new GDictionary { ["file"]="title.png",["sha256"]=FileAccess.GetSha256(assets.PackRoot+"fixture-b/title.png") }; using(var file=FileAccess.Open(bad,FileAccess.ModeFlags.Write)) file.StoreString(Json.Stringify(parsed));
            assets.SetEnabledPacks(new(){"fixture-b"}); if (assets.PackErrors.Count!=1 || assets.TitleTexture!.GetSize()!=originalSize) throw new InvalidOperationException("Executable override was accepted.");
            assets.SetEnabledPacks(new()); if (assets.TitleTexture!.GetSize()!=originalSize || !assets.EventProgram.RecursiveEqual(program)) throw new InvalidOperationException("Disabling packs lost originals.");
            GD.Print("XENO_CSHARP_PACKS_PASS order=2 fallback=1 menu_footprint=1 music=1 movie=1 executable_override_rejected=1");
        }
        catch(Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); return; }
        finally { assets.PackRoot=root; assets.SetEnabledPacks(enabled); }
        GetTree().Quit();
    }
}
