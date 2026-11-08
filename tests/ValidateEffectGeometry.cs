using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Render an owned, converted effect through the ordinary shared field model path.</summary>
public partial class ValidateEffectGeometry : Node
{
    public override async void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").SetPhysicsProcess(false);
            string input="",output="";
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--geometry="))input=argument[11..];
                else if(argument.StartsWith("--image="))output=argument[8..];
            }
            if(input=="" || output=="")throw new ArgumentException("Supply private --geometry and --image paths.");
            using var document=Json.ParseString(System.IO.File.ReadAllText(input)).AsGodotDictionary();
            using var textures=new Godot.Collections.Dictionary();var ownedTextures=new List<Texture2D>();
            using(var names=document["textures"].AsGodotDictionary())
                foreach(var key in names.Keys)
                {
                    using var image=Image.LoadFromFile(Path.Combine(Path.GetDirectoryName(input)!,names[key].AsString()));
                    if(image==null || image.IsEmpty())throw new InvalidOperationException("Effect texture did not decode.");
                    var texture=ImageTexture.CreateFromImage(image);textures[key]=texture;ownedTextures.Add(texture);
                }
            var field=new FieldScene();AddChild(field);field.SetPhysicsProcess(false);
            if(field.LoadField(document,textures)!=Error.Ok)throw new InvalidOperationException("Effect geometry did not load through shared model groups.");
            field.SetCameraScriptMode(true);field.SnapCamera(CameraPart.Eye,new(.8f,.7f,1));field.SnapCamera(CameraPart.Target,Vector3.Zero);field.CommitPresentationFrame();
            field.SetScreenBackground(Colors.Black);
            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            using(var image=GetViewport().GetTexture().GetImage())
            {
                int visible=0;
                for(int y=0;y<image.GetHeight();y++)for(int x=0;x<image.GetWidth();x++)
                {
                    var color=image.GetPixel(x,y);if(Math.Max(color.R,Math.Max(color.G,color.B))>.05f)visible++;
                }
                if(visible<100)throw new InvalidOperationException("Imported effect produced no visible geometry: "+visible);
                if(image.SavePng(output)!=Error.Ok)throw new InvalidOperationException("Effect render capture failed.");
                GD.Print("XENO_EFFECT_GEOMETRY_RENDER_PASS visible_pixels="+visible+" textures="+ownedTextures.Count+" shared_field_renderer=1 attack_controller=unqualified");
            }
            field.Free();foreach(var texture in ownedTextures)texture.Dispose();GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
