using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;
using Wol.Engine.Audio;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Original drawing arithmetic executes against native scene, audio, and effect owners.</summary>
public partial class ValidateNativeEffectValues:Node3D,IFlowPresentation<XenoPresentation>
{
    private FlowRuntime<XenoWorld,XenoPresentation>? _events;
    private AudioDirector _audio=null!;
    public override void _Ready()
    {
        GetNode<TitleLoop>("/root/TitleLoop").Paused=true;_audio=GetNode<TitleLoop>("/root/TitleLoop").Audio;
        try
        {
            string path="";foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--cases="))path=argument[8..];
            using var fixture=JsonDocument.Parse(FileAccess.GetFileAsString(path));int cases=0,assertions=0;
            foreach(var test in fixture.RootElement.EnumerateArray())
            {
                var scene=new FieldScene();AddChild(scene);scene.SetPhysicsProcess(false);
                using var document=Json.ParseString("""{"schema":1,"presentation_hz":60,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true},{"id":3,"position":[3,2,4],"sprite":true},{"id":1000,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary();
                if(test.TryGetProperty("actors",out var importedActors))document["objects"]=Json.ParseString(importedActors.GetRawText()).AsGodotArray();
                using var textures=new Godot.Collections.Dictionary();if(scene.LoadField(document,textures)!=Error.Ok)throw new Exception("Cannot load native drawing actors.");
                using var pixels=Image.CreateEmpty(2,2,false,Image.Format.Rgba8);pixels.Fill(Colors.White);using var texture=ImageTexture.CreateFromImage(pixels);
                using var definition=Json.ParseString("""{"schema":1,"pixel_size":0.015625,"frames":{"0":{"size":[2,2],"offset":[0,0],"source_extent":0,"source_height":0}},"animations":{"idle.0":[{"frame":0,"ticks":1}],"idle.1":[{"frame":0,"ticks":1}],"idle.2":[{"frame":0,"ticks":1}],"idle.3":[{"frame":0,"ticks":1}],"idle.4":[{"frame":0,"ticks":1}]}}""").AsGodotDictionary();
                int extent=test.TryGetProperty("target_extent",out var rawExtent)?rawExtent.GetInt32():0;
                definition["frames"].AsGodotDictionary()["0"].AsGodotDictionary()["source_extent"]=extent>255?extent/2:extent;
                if(test.TryGetProperty("target_height",out var height))definition["frames"].AsGodotDictionary()["0"].AsGodotDictionary()["source_height"]=height.GetInt32();
                using var atlas=new Godot.Collections.Dictionary { ["0"]=texture };
                foreach(string actor in scene.Actors.Keys)if(scene.SetCharacter(actor,definition,atlas)!=Error.Ok)throw new Exception("Cannot bind native drawing fixture.");
                if(test.TryGetProperty("camera_pose",out var cameraPose))
                {
                    var eye=cameraPose.GetProperty("eye");var at=cameraPose.GetProperty("target");
                    scene.Camera.Fov=(float)(Math.Atan(112d/cameraPose.GetProperty("projection").GetDouble())*360/Math.PI);
                    if(cameraPose.TryGetProperty("frustum",out var frustum) && frustum.GetBoolean())
                    {
                        scene.Camera.Fov=75;scene.Camera.SetFrustum((float)(224*.05/cameraPose.GetProperty("projection").GetDouble()),new Vector2(0,(float)(52*.05/cameraPose.GetProperty("projection").GetDouble())),.05f,2000);
                    }
                    scene.SnapCamera(CameraPart.Eye,new(eye[0].GetSingle(),eye[1].GetSingle(),eye[2].GetSingle()));scene.SnapCamera(CameraPart.Target,new(at[0].GetSingle(),at[1].GetSingle(),at[2].GetSingle()));
                }
                var world=new XenoWorld { RandomSeed=test.GetProperty("world").GetProperty("random_seed").GetUInt32() };
                if(test.TryGetProperty("target_extent",out _))
                {
                    var battle=world.BeginBattle();battle[3].SetEnemy(new CharacterState(3));battle[3].SourceScale=extent>255?8192:4096;
                }
                if(test.TryGetProperty("camera_mask",out _))
                {
                    scene.Camera.Projection=Camera3D.ProjectionType.Perspective;
                    var playback=world.BeginBattle().Queue.Playback;
                    var plan=new System.Collections.Generic.List<BattleAction> { new(BattleActionKind.Item,TargetMask:1<<10) };playback.Begin(ref plan);
                }
                if(test.TryGetProperty("recipient_mask",out var recipientMask))
                {
                    var battle=world.BeginBattle();battle.Queue.Actor=battle[3];
                    var plan=new System.Collections.Generic.List<BattleAction>{new(BattleActionKind.Attack,TargetMask:recipientMask.GetInt32()){Target=0}};battle.Queue.Playback.Begin(ref plan);battle.Queue.Playback.Advance();
                }
                using var stageMaterial=new StandardMaterial3D {AlbedoColor=new(1,.5f,.25f,.75f)};
                using var effectMaterial=new StandardMaterial3D {AlbedoColor=new(.2f,.4f,.6f,.8f)};
                using var stageMesh=new ArrayMesh();using var effectMesh=new ArrayMesh();
                if(test.TryGetProperty("geometry_tint",out var tint))
                {
                    using var arrays=new Godot.Collections.Array();arrays.Resize((int)Mesh.ArrayType.Max);arrays[(int)Mesh.ArrayType.Vertex]=new Vector3[]{Vector3.Zero,Vector3.Right,Vector3.Up};
                    stageMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);stageMesh.SurfaceSetMaterial(0,stageMaterial);
                    effectMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);effectMesh.SurfaceSetMaterial(0,effectMaterial);
                    scene.ModelMeshes.Add(stageMesh);scene.ModelMeshes.Add(effectMesh);
                    if(scene.PrepareGeometryTint(1)!=Error.Ok || scene.SetGeometryTint(tint.GetProperty("first").GetInt32(),1)!=Error.Ok || scene.SetGeometryTint(tint.GetProperty("last").GetInt32(),tint.GetProperty("duration").GetInt32())!=Error.Ok)throw new Exception("Cannot bind the arena palette.");
                    scene.GeometryTint!.Advance(tint.GetProperty("elapsed").GetInt32());int weight=tint.GetProperty("weight").GetInt32();float gain=1-weight/32f;
                    if(scene.GeometryTint.Weight!=weight || stageMaterial.AlbedoColor!=new Color(gain,gain*.5f,gain*.25f,.75f) || effectMaterial.AlbedoColor!=new Color(.2f,.4f,.6f,.8f))throw new Exception("The arena tint changed its native integer clock, alpha or effect palette: "+test.GetProperty("name"));
                    assertions+=4;
                }
                if(test.TryGetProperty("motion_steering",out var steering))
                {
                    var velocity=steering.GetProperty("velocity");var point=steering.GetProperty("destination");var expected=steering.GetProperty("expected");
                    float quantum=128*60f/(65536*64);
                    var update=new ActorMotionUpdate(Velocity:new(velocity[0].GetSingle(),velocity[1].GetSingle(),velocity[2].GetSingle()),Destination:new(point[0].GetSingle(),point[1].GetSingle(),point[2].GetSingle()),CaptureDestination:true);
                    var turn=new ActorMotionUpdate(SteeringRadians:steering.GetProperty("maximum").GetInt32()*4*Mathf.Tau/4096,PositionQuantum:1/64f,SteeringVelocityQuantum:quantum,SteeringAngleQuantum:Mathf.Tau/4096);
                    if(scene.SetActorMotion("1000",update)!=Error.Ok || scene.SetActorMotion("1000",turn)!=Error.Ok)throw new Exception("Cannot steer the native integrator.");
                    var actual=scene.ActorMotion["1000"].Velocity;
                    for(int axis=0;axis<3;axis++)if(Math.Abs(actual[axis]-expected[axis].GetSingle())>quantum*4)throw new Exception($"{test.GetProperty("name")}: steered velocity {actual}, native {expected}.");
                    assertions+=3;
                }
                if(test.TryGetProperty("motion_step",out var motionStep))
                {
                    var velocity=motionStep.GetProperty("velocity");int ticks=motionStep.GetProperty("ticks").GetInt32();
                    var update=new ActorMotionUpdate(Velocity:new(velocity[0].GetSingle(),velocity[1].GetSingle(),velocity[2].GetSingle()),Acceleration:new(0,motionStep.GetProperty("gravity").GetSingle(),0),Integration:MotionIntegration.Explicit);
                    if(scene.SetActorMotion("1000",update)!=Error.Ok || scene.AdvanceActorMotion("1000",ticks)!=Error.Ok || scene.ActorPresentationTick!=0)throw new Exception("Motion prewarming advanced another owner or clock.");
                    assertions++;
                }
                var bindings=new XenoSceneBindings(test,scene,_audio,static(_,asset)=>new AudioStreamWav { ResourceName=asset,MixRate=8000,Data=new byte[8000] });
                var catalog=test.GetProperty("catalog");var programs=new FlowProgram<XenoWorld,XenoPresentation>[catalog.GetArrayLength()];int slot=0;
                foreach(var program in catalog.EnumerateArray()) { programs[slot]=FlowProgram<XenoWorld,XenoPresentation>.Compile(program,bindings,waitSignal:slot,observerSlot:slot);slot++; }
                bindings.Seal();bindings.ReleaseAuthoring();_events=new(world,programs,this,bindings.ClockObservers);bindings.Field.Events=_events;
                long sounds=_audio.SoundSerial;_events.Drain();
                if(test.TryGetProperty("camera_mask",out var selection))
                {
                    var playback=world.Battle!.Queue.Playback;
                    playback.Preparation[0].TargetMask=selection.GetInt32();playback.Advance();
                }
                for(int tick=0;tick<test.GetProperty("ticks").GetInt32();tick++) { _events.AdvanceTick();scene.AdvancePresentation(); }
                var state=bindings.Field.Effects;var effect=state.Invocations[0];
                if(test.TryGetProperty("expected_actor_heading",out var heading))
                {
                    if(Math.Abs(Mathf.AngleDifference(scene.ActorHeadings["1000"],heading.GetSingle()))>.00001f)throw new Exception("A linked effect used a later angle instead of its captured turn operand.");assertions++;
                }
                if(test.TryGetProperty("expected_camera_eye",out var cameraEye))
                {
                    var required=new Vector3(cameraEye[0].GetSingle(),cameraEye[1].GetSingle(),cameraEye[2].GetSingle());
                    if(scene.CameraEye.DistanceTo(required)>(test.TryGetProperty("camera_tolerance",out var tolerance)?tolerance.GetSingle():1f/64))throw new Exception($"{test.GetProperty("name")}: radial camera {scene.CameraEye}, native {required}.");assertions+=3;
                }
                if(test.TryGetProperty("expected_captured_speed",out var capturedSpeed))
                {
                    if(!Array.Exists(effect.Bound,operand=>Math.Abs(operand.SpeedTowardDestination-capturedSpeed.GetDouble())<.00001))throw new Exception("A linked projectile overwrote its captured movement speed.");assertions++;
                }
                if(test.TryGetProperty("expected_motion_destination",out var destination))
                {
                    var required=new Vector3(destination[0].GetSingle(),destination[1].GetSingle(),destination[2].GetSingle());
                    if(scene.ActorMotion["1000"].Destination!.Value.DistanceTo(required)>.00001f)throw new Exception("The effect captured another actor's destination or lost source coordinate rounding.");assertions+=3;
                }
                if(test.TryGetProperty("expected_actor_position",out var position))
                {
                    var required=new Vector3(position[0].GetSingle(),position[1].GetSingle(),position[2].GetSingle());
                    if(scene.Actors["1000"].Position.DistanceTo(required)>.00001f)throw new Exception($"{test.GetProperty("name")}: effect position {scene.Actors["1000"].Position}, expected {required}.");assertions+=3;
                }
                if(test.TryGetProperty("expected_screen_effect",out var screen))
                {
                    var channels=screen.GetProperty("color");var actual=scene.ScreenEffect.Color;
                    for(int channel=0;channel<4;channel++)if(Math.Abs(actual[channel]-channels[channel].GetSingle())>.00001f)throw new Exception("The retained native fader changed its color: "+test.GetProperty("name"));
                    if(scene.HasColorEffect!=screen.GetProperty("present").GetBoolean() || (int)scene.ColorEffectBlend!=screen.GetProperty("blend").GetInt32() || scene.ColorEffectGain!=screen.GetProperty("gain").GetSingle())throw new Exception("The retained native fader changed its blend or gain: "+test.GetProperty("name"));
                    assertions+=7;
                }
                if(test.TryGetProperty("expected_child_target",out var childTarget))
                {
                    string target=childTarget.GetInt32().ToString();
                    if(state.Invocations[1].TargetSlot!=childTarget.GetInt32() || !scene.Actors["1001"].Position.IsEqualApprox(scene.Actors[target].Position))throw new Exception("A running child effect followed a later drawing recipient.");
                    assertions+=2;
                }
                if(test.TryGetProperty("expected_scale",out var scales))
                {
                    if(!scene.TryGetActorAppearance("1000",out var appearance))throw new Exception("Missing signed drawing appearance.");
                    var material=scene.Actors["1000"].GetNode<AnimatedSprite3D>("Sprite").MaterialOverride as ShaderMaterial;
                    var signs=material!.GetShaderParameter("scale_sign").AsVector3();
                    for(int axis=0;axis<3;axis++)if(Math.Abs(appearance.Scale[axis]-scales[axis].GetSingle())>.00001f || signs[axis]!=Math.Sign(appearance.Scale[axis]))throw new Exception("Native signed drawing scale changed: "+test.GetProperty("name"));
                    assertions+=6;
                }
                foreach(var expected in test.GetProperty("expected").EnumerateArray())
                {
                    var address=expected.GetProperty("path");double actual;
                    if(address[0].GetString()=="random_seed")actual=world.RandomSeed;
                    else if(address[0].GetString()=="presentation")actual=state.Active;
                    else if(address[0].GetString()=="battle")actual=address[1].GetString()=="display"?world.Battle!.Displays.Requested:world.Battle!.CurrentDrawingRecipient;
                    else if(address[1].GetString()=="_shared")actual=state.SharedLocals[int.Parse(address[3].GetString()!)];
                    else if(address[1].GetString()=="_voices")actual=state.VoiceSeen;
                    else actual=address[2].GetString() switch
                    {
                        "scratch"=>effect.Scratch,"move_speed"=>effect.MoveSpeed,"motion_speed"=>effect.MotionSpeed,"completed"=>effect.Completed,"attachment_y"=>effect.AttachmentY,
                        "color_bytes"=>effect.ColorBytes[int.Parse(address[3].GetString()!)],"display_color"=>effect.DisplayColor[int.Parse(address[3].GetString()!)],
                        _=>throw new Exception("Unknown native effect assertion: "+address)
                    };
                    double required=expected.GetProperty("value").GetDouble();if(Math.Abs(actual-required)>1e-8)throw new Exception($"{test.GetProperty("name")} {address}: expected {required}, actual {actual}.");assertions++;
                }
                if(test.TryGetProperty("expected_command_counts",out var counts))foreach(var count in counts.EnumerateObject())
                {
                    if(count.Name=="sound.play")
                    {
                        if(_audio.SoundSerial-sounds!=count.Value.GetInt64())throw new Exception("Native voice gate repeated or suppressed a sound: "+test.GetProperty("name"));
                        if(count.Value.GetInt32()>0)
                        {
                            string asset=test.GetProperty("expected_command_args").GetProperty("sound.play").GetProperty("asset").GetString()!;bool found=false;
                            foreach(Node node in _audio.GetChildren())if(node is AudioStreamPlayer player && player.Stream?.ResourceName==asset)found=true;
                            if(!found)throw new Exception("Native voice selected another sound resource: "+asset);
                        }
                    }
                    else if(count.Name=="actor.attach")
                    {
                        var expected=scene.Actors["3"].Position+new Vector3(0,(float)effect.AttachmentY,0);
                        if(!scene.Actors["1000"].Position.IsEqualApprox(expected))throw new Exception("Native target attachment lost the live drawing extent.");
                    }
                    else if(count.Name=="camera.fit")
                    {
                        var fit=scene.CameraFit;if(fit==null || !fit.AllowEmpty || fit.SelectionMask!=(ulong)test.GetProperty("camera_mask").GetInt32())throw new Exception("The native effect froze an earlier recipient group.");
                        int index=0;foreach(string actor in fit.Actors)if(actor!=(index++).ToString())throw new Exception("Camera selection lost original actor addresses.");
                    }
                    else throw new Exception("Unbound native drawing presentation assertion: "+count.Name);
                    assertions++;
                }
                for(int index=0;index<_events.ProgramCount;index++)_events.Cancel(index);
                bindings.Field.Events=null;_events=null;for(int channel=0;channel<8;channel++)_audio.StopSound(channel);
                scene.Free();cases++;
            }
            GD.Print($"XENO_NATIVE_EFFECT_VALUES_PASS cases={cases} assertions={assertions} actual_scene=1 actual_audio_channels=1 canonical_effect_registers=1");GetTree().Quit();
        }
        catch(Exception error) { GD.PushError(error.ToString());GetTree().Quit(1); }
    }
    public void Present(in PresentationReceipt receipt,in XenoPresentation command)
    {
        var events=_events??throw new Exception("The drawing no longer owns its flow runtime.");
        var result=command.Execute(events.World,receipt);if(result!=Error.Ok)throw new Exception("Native drawing command failed: "+result);
        if(receipt.Awaited && !command.OwnsCompletion)events.Complete(receipt);
    }
    public void Cancel(in PresentationReceipt receipt)=>_audio.Cancel(receipt);
}
