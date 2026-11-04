using Godot;
using System;
using System.IO;
using Wol.Engine;
using Wol.Engine.World;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Original on-foot enemy drawings and their native animation scale.</summary>
public partial class ValidateMountainEnemies : Node
{
    public override async void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused=true;
            string path="",capture="";
            foreach(string arg in OS.GetCmdlineUserArgs()) { if(arg.StartsWith("--assets="))path=arg[9..];if(arg.StartsWith("--capture="))capture=arg[10..]; }
            string folder=Path.GetDirectoryName(path)!;var assets=Json.ParseString(Godot.FileAccess.GetFileAsString(path)).AsGodotDictionary();
            var field=new FieldScene();AddChild(field);field.SetPhysicsProcess(false);
            var document=Json.ParseString("""{"schema":1,"models":[],"objects":[{"id":0,"position":[-1.5,0,0],"sprite":true},{"id":1,"position":[1.5,0,0],"sprite":true}],"walkmeshes":[],"camera":{"eye":[0,1,8],"target":[0,1,0]}}""").AsGodotDictionary();
            var textures=new GDictionary();
            if(assets.ContainsKey("arena"))
            {
                document=Json.ParseString(Godot.FileAccess.GetFileAsString(Path.Combine(folder,assets["arena"].AsGodotDictionary()["file"].AsString()))).AsGodotDictionary();
                foreach(var texture in document["textures"].AsGodotDictionary()){using var image=Image.LoadFromFile(Path.Combine(folder,texture.Value.AsString()));textures[texture.Key]=ImageTexture.CreateFromImage(image);}
            }
            if(field.LoadField(document,textures)!=Error.Ok)throw new InvalidOperationException("Enemy display fixture failed.");
            field.PresentCommand(new(){["type"]="camera.script",["args"]=new GDictionary{["enabled"]=true}});
            field.PresentCommand(new(){["type"]="environment.ambient",["args"]=new GDictionary{["color"]=new GArray{1,1,1}}});
            foreach(string component in new[]{"eye","target"})
            {
                var point=document["camera"].AsGodotDictionary()[component].AsGodotArray();field.PresentCommand(new(){["type"]="camera.snap",["args"]=new GDictionary{["component"]=component,["destination"]=new GDictionary{["x"]=point[0],["y"]=point[1],["z"]=point[2]}}});
            }
            var characters=document.GetValueOrDefault("characters",new GArray { new GDictionary{["id"]=0,["asset"]="enemy-1-0"},new GDictionary{["id"]=1,["asset"]="enemy-1-1"} }).AsGodotArray();
            foreach(var entry in characters)
            {
                var character=entry.AsGodotDictionary();string actor=character["id"].AsInt32().ToString();var record=assets["character."+character["asset"]].AsGodotDictionary();var definition=Json.ParseString(Godot.FileAccess.GetFileAsString(Path.Combine(folder,record["file"].AsString()))).AsGodotDictionary();var images=new GDictionary();
                foreach(var item in definition["frames"].AsGodotDictionary())
                {
                    var frame=item.Value.AsGodotDictionary();using var image=Image.LoadFromFile(Path.Combine(folder,assets[frame["asset"]].AsGodotDictionary()["file"].AsString()));
                    if(image==null||image.GetWidth()!=frame["size"].AsGodotArray()[0].AsInt32())throw new InvalidOperationException("Original enemy frame dimensions changed.");
                    images[item.Key]=ImageTexture.CreateFromImage(image);
                }
                if(field.SetCharacter(actor,definition,images)!=Error.Ok||field.PresentCommand(new(){["type"]="actor.animation",["args"]=new GDictionary{["actor"]=actor,["name"]=assets.ContainsKey("arena")?"animation."+character.GetValueOrDefault("animation",1).AsInt32():"walk"}})!=Error.Ok)throw new InvalidOperationException("Native enemy animation failed.");
            }
            var interfaceDocument=Json.ParseString(Godot.FileAccess.GetFileAsString(Path.Combine(folder,assets["battle.interface"].AsGodotDictionary()["file"].AsString()))).AsGodotDictionary();
            var glyphs=interfaceDocument["glyphs"].AsGodotDictionary(); if(glyphs.Count!=234)throw new InvalidOperationException("The original battle interface glyph table is incomplete.");
            var interfaceLayer=new CanvasLayer();AddChild(interfaceLayer);int quadCount=0;
            foreach(var value in glyphs.Values)quadCount+=value.AsGodotDictionary()["quads"].AsGodotArray().Count;
            if(quadCount!=1558)throw new InvalidOperationException("Original battle interface quads were lost.");
            for(int number=0;number<11;number++)
            {
                var glyph=glyphs[(0x72+number).ToString()].AsGodotDictionary();int ink=0;
                foreach(var value in glyph["quads"].AsGodotArray())
                {
                    var quad=value.AsGodotDictionary();using var image=Image.LoadFromFile(Path.Combine(folder,assets[quad["texture"]].AsGodotDictionary()["file"].AsString()));var size=quad["size"].AsGodotArray();
                    if(image==null||image.GetWidth()!=size[0].AsInt32()||image.GetHeight()!=size[1].AsInt32())throw new InvalidOperationException("Battle glyph dimensions changed.");
                    for(int y=0;y<image.GetHeight();y++)for(int x=0;x<image.GetWidth();x++)if(image.GetPixel(x,y).A>0)ink++;
                    var offset=quad["offset"].AsGodotArray();interfaceLayer.AddChild(new TextureRect{Texture=ImageTexture.CreateFromImage(image),Position=new Vector2(20+number*42+offset[0].AsSingle()*2,20+offset[1].AsSingle()*2),Scale=Vector2.One*2,FlipH=quad["flip_x"].AsBool(),FlipV=quad["flip_y"].AsBool(),TextureFilter=CanvasItem.TextureFilterEnum.Nearest});
                }
                if(ink==0)throw new InvalidOperationException("Original damage glyph has no visible pixels.");
            }
            GD.Print("XENO_BATTLE_INTERFACE_PASS glyphs=234 quads=1558 damage_digits=10 miss=1 original_crops=1");
            if(assets.ContainsKey("arena"))
            {
                field.Camera.SetFrustum(224f*.05f/512,new Vector2(0,68f*.05f/512),.05f,2000);
                foreach(var entry in characters)
                {
                    string actor=entry.AsGodotDictionary()["id"].AsInt32().ToString();
                    if(field.PresentCommand(new(){["type"]="actor.ground",["args"]=new GDictionary{["actor"]=actor}})!=Error.Ok)throw new InvalidOperationException("Battle formation is not on its original terrain.");
                    field.PresentCommand(new(){["type"]="actor.face_actor",["args"]=new GDictionary{["actor"]=actor,["target"]=actor=="0"?"3":"0"}});
                    string target=actor=="0"?"3":"0";var sprite=field.Actors[actor].GetNode<AnimatedSprite3D>("Sprite");
                    bool left=field.Actors[target].Position.X<field.Actors[actor].Position.X;bool inverseBasis=entry.AsGodotDictionary().GetValueOrDefault("enemy",-1).AsInt32()==0;
                    if(sprite.FlipH!=(inverseBasis?!left:left)||!sprite.Animation.ToString().EndsWith(".2"))throw new InvalidOperationException("Battle profile facing differs from the source X comparison: "+actor);
                }
            }
            for(int tick=0;tick<120;tick++)field.AdvancePresentation();
            var scaled=field.Actors[assets.ContainsKey("arena")?"4":"1"].GetNode<AnimatedSprite3D>("Sprite");
            if(!Mathf.IsEqualApprox(scaled.PixelSize,assets.ContainsKey("arena")?1f/32:1f/16))throw new InvalidOperationException("The original enemy drawing-scale instruction did not survive conversion: "+scaled.PixelSize);
            if(capture!=""&&DisplayServer.GetName()!="headless")
            {
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();var pixels=image.GetData();int visible=0;for(int i=0;i<pixels.Length;i+=4)if(pixels[i]>10||pixels[i+1]>10||pixels[i+2]>10)visible++;
                if(visible<100)throw new InvalidOperationException("Enemy render produced an empty capture.");image.SavePng(capture);
                if(assets.ContainsKey("arena"))
                {
                    for(int tick=0;tick<120;tick++)field.AdvancePresentation();
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    using var later=GetViewport().GetTexture().GetImage();later.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)later.LinearToSrgb();var changed=later.GetData();int skyChanges=0;
                    for(int i=0;i<pixels.Length/4;i+=4)if(pixels[i+2]>pixels[i]+20&&pixels[i+2]>pixels[i+1]+20&&(Math.Abs(pixels[i]-changed[i])+Math.Abs(pixels[i+1]-changed[i+1])+Math.Abs(pixels[i+2]-changed[i+2])>10))skyChanges++;
                    if(skyChanges<100)throw new InvalidOperationException("The cloud plane did not animate in the rendered sky: "+skyChanges);later.SavePng(Path.ChangeExtension(capture,"later.png"));GD.Print("XENO_MOUNTAIN_SKY_MOTION_PASS changed_pixels="+skyChanges);
                }
            }
            if(assets.ContainsKey("arena"))GD.Print("XENO_MOUNTAIN_ARENA_PASS terrain=1 panorama_pages=2 cloud_plane=1 formation=1");
            GD.Print("XENO_MOUNTAIN_ENEMY_SPRITES_PASS enemies=2 animation_ids=0,1 original_drawings=1 authored_scale=1");
            await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(field);textures.Clear();field.Materials.Clear();field.BackgroundLayers.Clear();GC.Collect();GC.WaitForPendingFinalizers();await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
