using Godot;
using System;
using System.Security.Cryptography;
using Wol.Engine;

namespace Xeno.Tests;

public partial class ValidateArchitecture : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string output="";
            bool chosen=false;
            foreach(string arg in OS.GetCmdlineUserArgs())
                if(arg.StartsWith("--output=")) output=arg[9..];
                else if(arg.StartsWith("--assets-root=")){chosen=true;assets.RootPath=arg[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException($"The installation at {assets.RootPath} did not load: {assets.Failure}");}
            // The check needs an installed field 1 (Lahan). A named installation without it is an error; a checkout
            // with no installation at all (an agent worktree) has nothing to check and says so.
            if(!assets.ResolvedAssets.ContainsKey("field.1"))
            {
                if(chosen)throw new InvalidOperationException($"The installation at {assets.RootPath} has no field 1.");
                GD.Print($"XENO_ARCHITECTURE_SKIP no installation with field 1 at {assets.RootPath} ({(assets.Failure==""?"no field.1 asset":assets.Failure)}); pass -- --assets-root=<installation>");
                GetTree().Quit();return;
            }
            string path=assets.ResolvedAssets["field.1"];byte[] original=SHA256.HashData(FileAccess.GetFileAsBytes(path));
            if(assets.ResolvedAssets.TryGetValue("field.1.events.7",out var program))assets.ResolvedAssets["field.1.events"]=program;
            loop.ChangeField(1,7);
            for(int tick=0;tick<180;tick++) {loop._PhysicsProcess(1d/30);if(IsInstanceValid(loop.FieldView))loop.FieldView!.Field.SetPhysicsProcess(false);if(tick%10==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
            if(loop.Failure!="" || loop.FieldView==null)throw new InvalidOperationException(loop.Failure);
            loop.Paused=true;var view=loop.FieldView;var field=view.Field;var source=field.ModelMeshes[56];
            using var sourceArrays=source.SurfaceGetArrays(0);var sourceVertices=sourceArrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var entrances=view.Definition.Entries.AsSpan().ToArray();var scenery=field.Actors["20"].Transform;var walkmesh=field.WalkVertices;var player=field.Actors["1"].Position;
            field.SetCameraScriptMode(true);field.SetProcess(false);
            foreach(bool rounded in new[] {false,true})
            {
                field.RoundCurvedModels=rounded;
                var displayed=(ArrayMesh)field.Actors["125"].GetChild<MeshInstance3D>(0).Mesh;
                if(rounded ? displayed==source : displayed!=source)throw new InvalidOperationException("The display did not swap independently of its source.");
                if(rounded)
                {
                    // The geometry decides: the house is curved; terrain (ground), the surrounding backdrop shell
                    // (enclosure) and the flat transition plane keep their source meshes with no list naming them.
                    var house=field.ModelCurvatureOf(56)!;
                    using var rendered=displayed.SurfaceGetArrays(0);
                    if(!house.Curved || rendered[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length<=sourceVertices.Length)throw new InvalidOperationException("The house's round walls and roof were not refined.");
                    var terrain=field.ModelCurvatureOf(71)!;var backdrop=field.ModelCurvatureOf(72)!;var plane=field.ModelCurvatureOf(74)!;
                    if(terrain.Curved || terrain.GroundFaces!=terrain.EligibleFaces || backdrop.Curved || backdrop.Enclosures.Count==0 || plane.Curved)throw new InvalidOperationException("Terrain, backdrop or transition plane classified as round.");
                    foreach(int exact in new[]{71,72,74})if(field.DisplayedModelMesh(exact)!=field.ModelMeshes[exact])throw new InvalidOperationException($"Exact model {exact} was replaced.");
                    GD.Print($"XENO_ARCHITECTURE_CLASSES house_profiles={house.Profiles.Count} house_steps={house.Subdivisions} terrain_ground_faces={terrain.GroundFaces} backdrop_enclosures={backdrop.Enclosures.Count} plane_profiles={plane.Profiles.Count}");
                    if(displayed.SurfaceGetMaterial(0)!=source.SurfaceGetMaterial(0))throw new InvalidOperationException("Rounding replaced the source material.");
                    ulong mesh=displayed.GetInstanceId();field.RoundCurvedModels=true;
                    if(field.Actors["125"].GetChild<MeshInstance3D>(0).Mesh.GetInstanceId()!=mesh)throw new InvalidOperationException("Repeated policy rebuilt a prepared mesh.");
                }
                if(output!="" && DisplayServer.GetName()!="headless")
                {
                    DirAccess.MakeDirRecursiveAbsolute(output);
                    int shot=0;
                    foreach(var camera in new[] { (Eye:new Vector3(18,10,12),Target:new Vector3(10,3,-1)),(Eye:new Vector3(0,12,29),Target:new Vector3(-10,3,18)),(Eye:new Vector3(28,30,42),Target:new Vector3(-4,1,1)) })
                    {
                        field.Camera.SetPerspective(45,.05f,1000);field.SnapCamera(Wol.Engine.World.CameraPart.Eye,camera.Eye);field.SnapCamera(Wol.Engine.World.CameraPart.Target,camera.Target);field.CommitPresentationFrame();
                        for(int frame=0;frame<4;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                        using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(output.PathJoin($"house-{shot++}-{(rounded?"rounded":"original")}.png"));
                    }
                }
            }
            using var unchanged=source.SurfaceGetArrays(0);var after=unchanged[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if(!sourceVertices.AsSpan().SequenceEqual(after) || !original.AsSpan().SequenceEqual(SHA256.HashData(FileAccess.GetFileAsBytes(path))) || !entrances.AsSpan().SequenceEqual(view.Definition.Entries) || scenery!=field.Actors["20"].Transform || !ReferenceEquals(walkmesh,field.WalkVertices) || player!=field.Actors["1"].Position)
                throw new InvalidOperationException("Rounding changed source assets, authored origins, walkmesh or gameplay positions.");
            GD.Print("XENO_ARCHITECTURE_PASS original_bytes_unchanged=1 source_mesh_unchanged=1 original_materials=1 geometry_classified=1 terrain_backdrop_plane_exact=1 cached=1 entrances=1 moving_scenery=1 collision=1 gameplay_positions=1");
            loop.Paused=true;await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene);GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
