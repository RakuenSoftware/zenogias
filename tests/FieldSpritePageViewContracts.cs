// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Asset-only rendering of actual signed-count field archives. No world, cards, scripts, battles or progression.</summary>
public partial class FieldSpritePageViewContracts:Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int result=1;
        try
        {
            string output=OS.GetCmdlineUserArgs().Single(a=>a.StartsWith("--output="))[9..];Directory.CreateDirectory(output);
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");assets.ReloadAssets();if(assets.Failure!="")throw new Exception(assets.Failure);
            var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);var shared=FieldSharedResources.For(disc);
            GD.Print("FIELD_SPRITE_PAGE_GPU scope=actual_assets_only world=false cards=false scripts=false campaign=false camera=fixture_overview");
            foreach(int id in new[]{165,164})
            {
                var data=FieldSceneSource.Load(disc,id,shared);byte[] pages=data.Archive.SpritePages;int at=BinaryPrimitives.ReadInt32LittleEndian(pages.AsSpan(4));
                if(BinaryPrimitives.ReadInt32LittleEndian(pages.AsSpan(at))!=-518975202)throw new Exception("Actual signed entry word changed.");
                var (document,textures)=FieldDiscDocument.Build(data);var field=new FieldScene{MirrorView=XenoHandedness.MirrorView};AddChild(field);
                if(field.SetAffineTextures(new Vector2I(320,224))!=Error.Ok || field.LoadField(document,textures)!=Error.Ok)throw new Exception("Actual asset document failed GPU load.");
                field.PrepareEnvironment();if(field.SetAmbientLight(Colors.White,false)!=Error.Ok)throw new Exception("Field ambient binding failed.");
                if(!field.HasBounds || field.ModelMeshes.Count==0)throw new Exception("Native field geometry was empty.");
                Vector3 target=field.Bounds.GetCenter();float radius=Math.Max(2,field.Bounds.Size.Length());
                field.SetCameraScriptMode(true);field.SnapCamera(CameraPart.Target,target);field.SnapCamera(CameraPart.Eye,target+new Vector3(radius*.25f,radius*.55f,radius*.7f));field.Camera.MakeCurrent();
                for(int tick=0;tick<20;tick++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                var image=GetViewport().GetTexture().GetImage();if(image.SavePng(Path.Combine(output,$"field-{id}-overview.png"))!=Error.Ok)throw new Exception("Capture failed.");
                File.WriteAllText(Path.Combine(output,$"field-{id}.json"),JsonSerializer.Serialize(new{field=id,archiveSha256=data.ArchiveSha256,models=data.Models.Count,objects=data.Objects.Count,negativeFirstEntry=-518975202,loadedMeshes=field.ModelMeshes.Count,bounds=field.Bounds.ToString(),scope="asset-only overview; no field scripts/cards/world/progress"}));
                GD.Print($"FIELD_SPRITE_PAGE_GPU_PASS field={id} models={data.Models.Count} objects={data.Objects.Count} meshes={field.ModelMeshes.Count} archive={data.ArchiveSha256}");
                field.QueueFree();await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            result=0;
        }
        catch(Exception error){GD.PrintErr("FIELD_SPRITE_PAGE_GPU_ERROR "+error);}
        GetTree().Quit(result);
    }
}
