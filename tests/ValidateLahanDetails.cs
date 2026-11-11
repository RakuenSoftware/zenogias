using Godot;
using System;
using System.Security.Cryptography;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Original Lahan assets with runtime prop/interior geometry and local windmill ambience.</summary>
public partial class ValidateLahanDetails : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");var scenes=GetNode<SceneManager>("/root/SceneManager");string output="";bool visualsOnly=Array.IndexOf(OS.GetCmdlineUserArgs(),"--visuals-only")>=0;
            foreach(string arg in OS.GetCmdlineUserArgs())if(arg.StartsWith("--output="))output=arg[9..];
            if(output!="")DirAccess.MakeDirRecursiveAbsolute(output);
            if(assets.ResolvedAssets.TryGetValue("field.1.events.7",out var program))assets.ResolvedAssets["field.1.events"]=program;
            loop.ChangeField(1,7);
            for(int tick=0;tick<180;tick++){loop._PhysicsProcess(1d/30);if(IsInstanceValid(loop.FieldView))loop.FieldView!.Field.SetPhysicsProcess(false);if(tick%8==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
            if(loop.Failure!=""||loop.FieldView==null)throw new Exception(loop.Failure);
            loop.Paused=true;var view=loop.FieldView;var field=view.Field;
            foreach(var prop in new[] { (Model:5,Actor:"68",Name:"cart"),(Model:11,Actor:"74",Name:"bucket"),(Model:13,Actor:"76",Name:"tub"),(Model:19,Actor:"82",Name:"buckets") })
            {
                var source=field.ModelMeshes[prop.Model];var displayed=(ArrayMesh)field.Actors[prop.Actor].GetChild<MeshInstance3D>(0).Mesh;
                if(displayed==source)throw new Exception("Original round prop was not detected: "+prop.Name);
                if(source.GetSurfaceCount()!=displayed.GetSurfaceCount())throw new Exception("Prop materials were lost.");
                if(output==""||DisplayServer.GetName()=="headless")continue;
                var viewport=new SubViewport { Size=new(800,600),OwnWorld3D=true,UseHdr2D=GetViewport().UseHdr2D,RenderTargetUpdateMode=SubViewport.UpdateMode.Always };AddChild(viewport);
                var picture=new MeshInstance3D();viewport.AddChild(picture);
                var bounds=source.GetAabb();float size=bounds.Size.Length();
                var camera=new Camera3D { Position=new Vector3(1,.8f,1)*size,Environment=new Godot.Environment { BackgroundMode=Godot.Environment.BGMode.Color,BackgroundColor=new(.08f,.08f,.08f) } };viewport.AddChild(camera);camera.SetPerspective(35,.01f,1000);camera.LookAt(Vector3.Zero);camera.Current=true;
                foreach(bool enabled in new[] {false,true})
                {
                    picture.Mesh=enabled?displayed:source;picture.Position=-bounds.GetCenter();
                    for(int frame=0;frame<4;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    using var image=viewport.GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(viewport.UseHdr2D)image.LinearToSrgb();image.SavePng(output.PathJoin(prop.Name+(enabled?"-round":"-original")+".png"));
                }
                await scenes.RetireRenderedNode(viewport);
            }
            GD.Print("XENO_LAHAN_PROPS_PASS cart_wheels=1 bucket_rims=1 tubs=1 multiple_round_components=1 original_materials=1");
            // Run the actual source windmill controller. Its bursts must remain local,
            // while retaining the original timing and original sound stream.
            if(!visualsOnly)
            {
            var sound=loop.Audio.GetChild<AudioStreamPlayer>(1);
            int quietBursts=0,nearBursts=0;
            foreach(bool near in new[] {false,true})
            {
                loop.Audio.StopSound(0);field.Actors[field.PlayerId].Position=near?field.Actors["19"].Position+Vector3.Right*3:new Vector3(-1,0,3);field.ControlEnabled=false;loop.Paused=false;
                for(int tick=0;tick<6000;tick++)
                {
                    long serial=loop.Audio.SoundSerial;loop._PhysicsProcess(1d/30);
                    if(loop.Failure!="")throw new Exception(loop.Failure);
                    if(loop.FieldId!=1 || loop.FieldView?.Field!=field)throw new Exception("Ambience fixture crossed a field boundary: "+loop.FieldId);
                    if(loop.Audio.SoundSerial!=serial && sound.Stream is { ResourceName: "sound/14" or "sound/15" or "sound/16" or "sound/17" or "sound/18" })
                    {
                        if(!near){quietBursts++;if(sound.VolumeLinear>.00001f)throw new Exception("The remote windmill is audible across Lahan.");}
                        else if(sound.VolumeLinear>.01f)nearBursts++;
                    }
                    if(tick%20==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if(!near&&quietBursts>=4||near&&nearBursts>=2)break;
                }
                loop.Paused=true;
            }
            if(quietBursts<1||nearBursts<1)throw new Exception($"Original windmill cues were not observed: distant={quietBursts}, near={nearBursts}, serial={loop.Audio.SoundSerial}, tick={view.ScriptEvents!.Tick}, tree_paused={GetTree().Paused}.");
            GD.Print($"XENO_LAHAN_AMBIENCE_PASS source_controller=1 distant_bursts={quietBursts} near_bursts={nearBursts} far_silent=1 nearby_preserved=1");
            }
            foreach(int room in new[] {5,6,7,8,9,10,11,12,13,14})
            {
                string path=assets.ResolvedAssets["field."+room];byte[] sourceBytes=SHA256.HashData(FileAccess.GetFileAsBytes(path));
                loop.ChangeField(room);
                for(int tick=0;tick<180;tick++){loop._PhysicsProcess(1d/30);if(IsInstanceValid(loop.FieldView))loop.FieldView!.Field.SetPhysicsProcess(false);if(tick%8==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
                if(loop.Failure!=""||loop.FieldView==null)throw new Exception("Interior "+room+": "+loop.Failure);
                loop.Paused=true;view=loop.FieldView;field=view.Field;var collision=field.WalkVertices;var entrances=view.Definition.Entries.AsSpan().ToArray();
                foreach(bool enabled in new[] {false,true})
                {
                    field.RoundCurvedModels=enabled;
                    if(output!=""&&DisplayServer.GetName()!="headless")
                    {
                        for(int frame=0;frame<4;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                        using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(output.PathJoin($"interior-{room}-{(enabled?"round":"original")}.png"));
                    }
                }
                if(!ReferenceEquals(collision,field.WalkVertices)||!entrances.AsSpan().SequenceEqual(view.Definition.Entries)||!sourceBytes.AsSpan().SequenceEqual(SHA256.HashData(FileAccess.GetFileAsBytes(path))))throw new Exception("Interior source, entrance or collision data changed.");
                int rounded=0;
                for(int model=0;model<field.ModelMeshes.Count;model++)
                {
                    bool curved=field.ModelCurvatureOf(model)?.Curved==true;if(curved)rounded++;
                    if(curved==(field.DisplayedModelMesh(model)==field.ModelMeshes[model]))throw new Exception($"Interior {room} model {model}: display does not follow its geometry (curved={curved}).");
                }
                GD.Print("XENO_INTERIOR_DETAIL_PASS field=",room," rounded_models=",rounded," original_bytes=1 entrances=1 collision=1");
            }
            loop.Paused=true;await scenes.RetireRenderedNode(GetTree().CurrentScene);GD.Print($"XENO_LAHAN_DETAILS_PASS interiors=10 procedural_props=1 original_assets_unchanged=1 ambience_checked={!visualsOnly}");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
