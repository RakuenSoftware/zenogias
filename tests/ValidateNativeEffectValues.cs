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
                using var atlas=new Godot.Collections.Dictionary { ["0"]=texture };
                foreach(string actor in scene.Actors.Keys)if(scene.SetCharacter(actor,definition,atlas)!=Error.Ok)throw new Exception("Cannot bind native drawing fixture.");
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
                foreach(var expected in test.GetProperty("expected").EnumerateArray())
                {
                    var address=expected.GetProperty("path");double actual;
                    if(address[0].GetString()=="random_seed")actual=world.RandomSeed;
                    else if(address[0].GetString()=="presentation")actual=state.Active;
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
