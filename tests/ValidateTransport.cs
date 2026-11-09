using Godot;
using System;
using System.Text.Json;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Exercise the original transport scenes, conversations and chronological handoffs.</summary>
public partial class ValidateTransport:Node
{
    private enum Stage { Flyover,Dream,Cain,Observer }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? worldPath=null,capture=null,output=null;Stage stage=Stage.Flyover;bool skipMovies=false,trace=false;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument=="--dream")stage=Stage.Dream;
                else if(argument=="--cain")stage=Stage.Cain;
                else if(argument=="--observer")stage=Stage.Observer;
                else if(argument=="--skip-movies")skipMovies=true;
                else if(argument=="--trace")trace=true;
                else if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--world-out="))output=argument[12..];
                else if(argument.StartsWith("--capture="))capture=argument[10..];
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
            }
            if(worldPath==null)throw new ArgumentException("Supply the earned Grahf/Wyrm exit campaign.");
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var world=loop.Campaign;var fei=world.Roster.Get(0);var citan=world.Roster.Get(2);
            if(world.Variables.Read(0,false)!=42 || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=citan)throw new InvalidOperationException("The transport requires the original Wyrm victory handoff.");
            int initial=stage switch {Stage.Dream or Stage.Observer=>56,Stage.Cain=>515,_=>63};
            int destination=stage switch {Stage.Dream=>515,Stage.Cain=>56,Stage.Observer=>287,_=>56};
            loop.ChangeField(initial,0);bool observer=false,preparedOverlay=false,completed=false,captured=false;int ticks=0;ulong speakers=0;
            for(int tick=0;tick<18000;tick++)
            {
                if(skipMovies && loop.FieldMovie is {Active:not null} movie)loop.FieldMovieFinished(movie.Receipt);
                if(loop.FieldId==destination)
                {
                    if(stage==Stage.Flyover && (observer || !preparedOverlay) || stage==Stage.Observer && !observer || ticks<120 || !ReferenceEquals(loop.Campaign,world) || !ReferenceEquals(world.Roster.Get(0),fei) || !ReferenceEquals(world.Roster.Get(2),citan))throw new InvalidOperationException("The transport flyover skipped its drawing, showed the later observer view or replaced the campaign roster.");
                    if(stage==Stage.Cain && (speakers&((1UL<<17)|(1UL<<19)))!=((1UL<<17)|(1UL<<19)))throw new InvalidOperationException("The first Cain/Citan conversation was skipped.");
                    completed=true;break;
                }
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.PresentationPrepared || GetNode<SceneManager>("/root/SceneManager").IsTransitioning){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;}
                var view=loop.FieldView!;var field=view.Field;field.SetPhysicsProcess(false);field.AdvanceDialogue();
                foreach(string speaker in field.Dialogues.Keys)if(int.TryParse(speaker,out int actor) && (uint)actor<64)speakers|=1UL<<actor;
                foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right"})Input.ActionRelease(action);
                if(stage==Stage.Dream && loop.FieldId==56 && ticks>900 && field.ControlEnabled && field.Dialogues.Count==0 && view.ScriptState!.Variables.Read(1048,false)==1)
                {
                    var player=field.Actors[field.PlayerId];var aim=field.Actors["4"].Position+field.ActorInteractionOffsets.GetValueOrDefault("4")-player.Position;aim.Y=0;
                    var direction=aim.Normalized();Vector2 selected=default;float best=float.NegativeInfinity;
                    for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                    {
                        if(x==0 && y==0)continue;var travel=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;travel.Y=0;float score=travel.Normalized().Dot(direction);if(score>best){best=score;selected=new(x,y);}
                    }
                    if(selected.X!=0)Input.ActionPress(selected.X>0?"ui_right":"ui_left");if(selected.Y!=0)Input.ActionPress(selected.Y>0?"ui_down":"ui_up");
                    if(aim.Length()<1.6f){field._PhysicsProcess(0);if((tick&15)==0)field.RequestInteraction();}
                }
                preparedOverlay|=field.ScreenQuads.TryGetValue("observer",out var overlay) && overlay.Drawings.Count==109;observer|=overlay?.Active??false;
                if(capture!=null && !captured && (stage==Stage.Cain?ticks>30 && field.Dialogues.Count>0:ticks>(stage==Stage.Observer?120:360)) && (stage!=Stage.Observer || observer && loop.FieldId==63))
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var picture=GetViewport().GetTexture().GetImage();picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng(capture);captured=true;
                }
                if(ticks%600==0)GD.Print($"TRANSPORT_STEP field={loop.FieldId} tick={ticks} progress={world.Variables.Read(0,false)} stage={world.Variables.Read(320,false)} overlay={observer} control={field.ControlEnabled} dialogues={field.Dialogues.Count}");
                if(trace && ticks%1200==0 && view.ScriptEvents!=null)for(int slot=0;slot<view.ScriptEvents.ProgramCount;slot++)
                {var status=view.ScriptEvents.Status(slot);if(status is Wol.Engine.Flow.FlowStatus.Running or Wol.Engine.Flow.FlowStatus.Delayed or Wol.Engine.Flow.FlowStatus.AwaitingPresentation or Wol.Engine.Flow.FlowStatus.AwaitingSignal)GD.Print($"TRANSPORT_FLOW {view.ScriptProgramNames[slot]} {status} instruction={view.ScriptEvents.Instruction(slot)}");}
                loop._PhysicsProcess(1d/loop.SceneTickHz);ticks++;
                if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if(!completed)throw new InvalidOperationException("The original transport scene did not reach its next chronological field.");
            if(output!=null){using var stream=System.IO.File.Create(output);using var writer=new Utf8JsonWriter(stream);world.WriteSave(writer);}
            GD.Print($"XENO_TRANSPORT_{stage.ToString().ToUpperInvariant()}_PASS original_field={initial} original_next_field={destination} observer_visible={(observer?1:0)} speakers={speakers:x} source_progress={world.Variables.Read(0,false)} canonical_roster=1");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
