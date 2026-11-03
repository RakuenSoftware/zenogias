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
            if(field.LoadField(document,new())!=Error.Ok)throw new InvalidOperationException("Enemy display fixture failed.");
            field.PresentCommand(new(){["type"]="camera.script",["args"]=new GDictionary{["enabled"]=true}});
            field.PresentCommand(new(){["type"]="environment.ambient",["args"]=new GDictionary{["color"]=new GArray{1,1,1}}});
            foreach(string component in new[]{"eye","target"})
            {
                var point=document["camera"].AsGodotDictionary()[component].AsGodotArray();field.PresentCommand(new(){["type"]="camera.snap",["args"]=new GDictionary{["component"]=component,["destination"]=new GDictionary{["x"]=point[0],["y"]=point[1],["z"]=point[2]}}});
            }
            for(int enemy=0;enemy<2;enemy++)
            {
                var record=assets["character.enemy-1-"+enemy].AsGodotDictionary();var definition=Json.ParseString(Godot.FileAccess.GetFileAsString(Path.Combine(folder,record["file"].AsString()))).AsGodotDictionary();var images=new GDictionary();
                foreach(var item in definition["frames"].AsGodotDictionary())
                {
                    var frame=item.Value.AsGodotDictionary();using var image=Image.LoadFromFile(Path.Combine(folder,assets[frame["asset"]].AsGodotDictionary()["file"].AsString()));
                    if(image==null||image.GetWidth()!=frame["size"].AsGodotArray()[0].AsInt32())throw new InvalidOperationException("Original enemy frame dimensions changed.");
                    images[item.Key]=ImageTexture.CreateFromImage(image);
                }
                if(field.SetCharacter(enemy.ToString(),definition,images)!=Error.Ok||field.PresentCommand(new(){["type"]="actor.animation",["args"]=new GDictionary{["actor"]=enemy.ToString(),["name"]="walk"}})!=Error.Ok)throw new InvalidOperationException("Native enemy animation failed.");
            }
            for(int tick=0;tick<120;tick++)field.AdvancePresentation();
            var scaled=field.Actors["1"].GetNode<AnimatedSprite3D>("Sprite");
            if(!Mathf.IsEqualApprox(scaled.PixelSize,1f/16))throw new InvalidOperationException("The original enemy drawing-scale instruction did not survive conversion: "+scaled.PixelSize);
            if(capture!=""&&DisplayServer.GetName()!="headless")
            {
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();var pixels=image.GetData();int visible=0;for(int i=0;i<pixels.Length;i+=4)if(pixels[i]>10||pixels[i+1]>10||pixels[i+2]>10)visible++;
                if(visible<100)throw new InvalidOperationException("Enemy render produced an empty capture.");image.SavePng(capture);
            }
            GD.Print("XENO_MOUNTAIN_ENEMY_SPRITES_PASS enemies=2 clips=40 original_drawings=1 authored_scale=1");
            await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(field);GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
