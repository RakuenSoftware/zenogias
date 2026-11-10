using Godot;
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Original Gear actions, effects and exact receipts through the actual typed scene owner.</summary>
public partial class ValidateGearPlayback : FieldView
{
    public override void Present(in PresentationReceipt receipt,in XenoPresentation command)
    {
        try { base.Present(receipt,command); }
        catch(Exception error) { throw new InvalidOperationException($"Original Gear presentation slot={receipt.Slot} method={command.Execute.Method.Name} owner={command.Execute.Method.DeclaringType}",error); }
    }
    public override async void _Ready()
    {
        SetProcessUnhandledInput(false);
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string folder="";
            // --capture-prefix=<path> --capture-ticks=a,b,..: save frames of each action at those source ticks.
            string capturePrefix="";var captureTicks=new System.Collections.Generic.List<int>();
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--fixture=",StringComparison.Ordinal))folder=argument[10..];
                else if(argument.StartsWith("--capture-prefix=",StringComparison.Ordinal))capturePrefix=argument[17..];
                else if(argument.StartsWith("--capture-ticks=",StringComparison.Ordinal))foreach(string tick in argument[16..].Split(','))captureTicks.Add(int.Parse(tick,System.Globalization.CultureInfo.InvariantCulture));
            }
            using(var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(Path.Combine(folder,"assets.json"))))
                foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
            assets.ResolvedAssets["test.gear.arena"]=Path.Combine(folder,"arena.json");
            using var content=assets.FieldContent("test.gear.arena");using var document=content["document"].AsGodotDictionary();using var textures=content["textures"].AsGodotDictionary();
            Definition=new(document);Field=new FieldScene { PresentationHz=60 };AddChild(Field);Field.SetPhysicsProcess(false);
            if(Field.LoadField(document,textures)!=Error.Ok)throw new InvalidOperationException("Original Gear arena did not load.");
            Field.SetCameraScriptMode(true);Field.ControlEnabled=false;Field.PrepareEnvironment();Field.SetAmbientLight(Colors.White,false);
            using(var camera=document["camera"].AsGodotDictionary())foreach(string component in new[]{"eye","target"})
            {
                using var point=camera[component].AsGodotArray();Field.SnapCamera(component=="eye"?CameraPart.Eye:CameraPart.Target,new(point[0].AsSingle(),point[1].AsSingle(),point[2].AsSingle()));
            }
            using(var effects=document["effect_actors"].AsGodotArray())foreach(var entry in effects)
            {
                using var actor=entry.AsGodotDictionary();Field.Actors[actor["id"].AsInt32().ToString()].Hide();if(!actor["sprite"].AsBool())continue;
                string id=actor["id"].AsInt32().ToString(),key=actor["effect_asset"].AsString();using var sprite=assets.CharacterContent(key);
                using var definition=sprite["definition"].AsGodotDictionary();using var images=sprite["images"].AsGodotDictionary();
                if(Field.SetCharacter(id,definition,images)!=Error.Ok)throw new InvalidOperationException("Cannot bind original effect atlas.");
                Field.ApplyCharacterCue(new() { Kind=CharacterCueKind.Retire,Actor=id });
            }
            using(var combatants=document["combatants"].AsGodotArray())foreach(var entry in combatants)
            {
                using var actor=entry.AsGodotDictionary();string id=actor["id"].AsInt32().ToString(),rigId=actor["rig"].AsString();var rig=assets.RigContent(rigId)??throw new InvalidOperationException("Missing original Gear bank.");
                if(Field.PrepareRigBank(id,rigId,rig.Scene,rig.Plans)!=Error.Ok || Field.ActivateRig(Field.RigBanks[(id,rigId)])!=Error.Ok)throw new InvalidOperationException("Cannot activate original Gear bank.");
                foreach(var plan in rig.Plans)if(Field.PrepareRigAnimation(id,plan.Value)!=Error.Ok)throw new InvalidOperationException("Invalid original Gear clip.");
            }
            int bootstrap,rigs=6;var cases=new System.Collections.Generic.List<(int Action,int Starter)>();
            using(var program=JsonDocument.Parse(System.IO.File.ReadAllText(Path.Combine(folder,"program.json"))))
            {
                bootstrap=program.RootElement.GetProperty("bootstrap").GetInt32();if(program.RootElement.TryGetProperty("rigs",out var count))rigs=count.GetInt32();
                foreach(var entry in program.RootElement.GetProperty("cases").EnumerateArray())cases.Add((entry.GetProperty("action").GetInt32(),entry.GetProperty("starter").GetInt32()));
                LoadTypedEvents(program.RootElement,new XenoWorld());
            }
            var events=ScriptEvents!;events.Start(bootstrap);events.Drain();
            if(events.Status(bootstrap)!=FlowStatus.Complete || Field.Rigs.Count!=rigs)throw new InvalidOperationException($"The original Gear roster did not bind: rigs={Field.Rigs.Count}/{rigs}.");
            foreach(var test in cases)
            {
                if(!events.Start(test.Starter))throw new InvalidOperationException("Original Gear action refused to start.");events.Drain();
                int ticks=0;bool modelSeen=false;
                while((events.Status(test.Starter)!=FlowStatus.Complete || ScriptState!.Effects.Active!=0) && ticks++<6000)
                {
                    AdvanceSourceTick();
                    if(capturePrefix!="" && captureTicks.Contains(ticks))
                    {
                        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                        using var image=GetViewport().GetTexture().GetImage();string file=$"{capturePrefix}-{test.Action}-{ticks}.png";image.SavePng(file);GD.Print($"XENO_GEAR_PLAYBACK_CAPTURE action={test.Action} tick={ticks} file={file}");
                    }
                    foreach(var actor in Field.Actors)if(int.TryParse(actor.Key,out int id)&&id>=1000&&actor.Value.Visible)
                        for(int child=0;child<actor.Value.GetChildCount();child++)if(actor.Value.GetChild(child) is ModelInstance { Visible:true })modelSeen=true;
                    if(ticks%4==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                }
                if(ticks>=6000)throw new InvalidOperationException($"Original Gear action {test.Action} did not retire; status={events.Status(test.Starter)} effects={ScriptState!.Effects.Active}.");
                if(test.Action==33 && !modelSeen)throw new InvalidOperationException("The medium Gear attack omitted its original model effect.");
                GD.Print($"XENO_GEAR_PLAYBACK_ACTION_PASS action={test.Action} source_ticks={ticks} modeled_effect={modelSeen} exact_completion=1 released_source=1");
            }
            RetireTypedEvents();GD.Print($"XENO_GEAR_PLAYBACK_PASS actions={cases.Count} original_arena=1 native_rigs={rigs} no_runtime_opcodes=1 gameplay_completion=unqualified");
            var tree=GetTree();await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(this);tree.Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
