using Godot;
using System;
using System.Text.Json;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>The Yggdrasil's scripted departure from the bridge (field 290 calls worldmap.enter with mode 3, position 0
/// after Sigurd's line). Field 290 is not installed yet, so the check makes that one handoff itself from an earned
/// campaign at progress 54 (travel flags 0x6001 and the saved position written by field 73's own script), then lets the
/// map play: the configuration-2 map, the typed Yggdrasil matching tests/validate_worldmap_yggdrasil.py frame by frame
/// (the campaign's saved cells), and the field it names (80 entry 1). Arguments: --assets-root=, --assets=&lt;overlay
/// manifest&gt;, --world=&lt;save&gt;, --cases=&lt;yggdrasil.json&gt;, --capture=&lt;png prefix&gt;.</summary>
public partial class ValidateYggdrasilDeparture : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets"); string world="",cases="",capture="";
            foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--assets-root=")) { assets.RootPath=argument[14..].TrimEnd('/')+"/"; assets.ReloadAssets(); }
            if (assets.Failure!="") throw new InvalidOperationException(assets.Failure);
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var asset in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
                else if (argument.StartsWith("--world=")) world=argument[8..];
                else if (argument.StartsWith("--cases=")) cases=argument[8..];
                else if (argument.StartsWith("--capture=")) capture=argument[10..];
            }
            using (var source=JsonDocument.Parse(System.IO.File.ReadAllText(world))) loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var campaign=loop.Campaign; var travel=campaign.WorldMap;
            if (campaign.Variables.Read(0,false)!=54 || travel.Flags!=0x6001) throw new InvalidOperationException("The departure needs the earned progress-54 campaign with field 73's travel flags.");
            using var expected=JsonDocument.Parse(System.IO.File.ReadAllText(cases)); var frames=expected.RootElement.GetProperty("frames"); var start=expected.RootElement.GetProperty("start");
            if (travel.YggdrasilX!=start[0].GetInt32() || travel.YggdrasilZ!=start[1].GetInt32() || travel.YggdrasilHeading!=start[2].GetInt32()) throw new InvalidOperationException("The oracle started from another saved position.");
            var scenes=GetNode<SceneManager>("/root/SceneManager");
            async System.Threading.Tasks.Task Capture(string name)
            {
                if (capture=="" || DisplayServer.GetName()=="headless") return;
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng(capture+name+".png");
            }
            // Field 290's handoff: worldmap.enter return 1024, position 0, the bridge camera heading, mode 3.
            loop.ChangeField(1024,0,new WorldMapArrival(0,3));
            for (int tick=0;tick<600 && (loop.Paused || scenes.IsTransitioning || !IsInstanceValid(loop.FieldView));tick++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            if (loop.FieldId!=1024 || loop.WorldMapConfiguration!=2 || !IsInstanceValid(loop.FieldView)) throw new InvalidOperationException("The bridge handoff did not reach the configuration-2 map.");
            var map=loop.FieldView!; var owner=map.ScriptState!.WorldMap??throw new InvalidOperationException("The map has no owner.");
            int seen=0; bool left=false;
            for (int tick=0;tick<3000;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.Paused || scenes.IsTransitioning) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); if (loop.FieldId==80) { left=true; break; } continue; }
                if (loop.FieldId==80) { left=true; break; }
                loop._PhysicsProcess(1d/30);
                // Each map frame stores the ship in the campaign's saved Yggdrasil cells (800905e8).
                if (owner.DepartureFrames>seen && owner.DepartureFrames<=frames.GetArrayLength())
                {
                    if (owner.DepartureFrames!=seen+1) throw new InvalidOperationException("One scene tick ran several map frames.");
                    var frame=frames[seen];
                    if (travel.YggdrasilX!=frame[0].GetInt32() || travel.YggdrasilZ!=frame[1].GetInt32() || travel.YggdrasilHeading!=frame[2].GetInt32()) throw new InvalidOperationException($"Departure frame {seen} differs from retail: {travel.YggdrasilX},{travel.YggdrasilZ} heading {travel.YggdrasilHeading}.");
                    seen++;
                    if (seen==30) await Capture("flight");
                    if (seen==frames.GetArrayLength()-30) await Capture("bart");
                }
                if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            for (int tick=0;tick<1200 && !(loop.FieldId==80 && !loop.Paused && !scenes.IsTransitioning && IsInstanceValid(loop.FieldView));tick++) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); if (!loop.Paused) loop._PhysicsProcess(1d/30); }
            if (seen!=frames.GetArrayLength()) throw new InvalidOperationException($"Only {seen} of {frames.GetArrayLength()} departure frames were compared.");
            if (!left || loop.FieldId!=80 || loop.FieldEntry!=1) throw new InvalidOperationException($"The departure did not name field 80 entry 1: field={loop.FieldId} entry={loop.FieldEntry} frames={seen}.");
            var end=frames[frames.GetArrayLength()-1];
            if (travel.YggdrasilX!=end[0].GetInt32() || travel.YggdrasilZ!=end[1].GetInt32() || travel.YggdrasilHeading!=end[2].GetInt32() || travel.ArrivesAtSavedPosition || !ReferenceEquals(loop.Campaign,campaign)) throw new InvalidOperationException("The campaign's saved Yggdrasil cells differ from retail at the end of the departure.");
            // Field 80 is the arrival at Bart's Lair: its own script plays and changes to the hideout (79:4 or 76:1).
            int settled=0; bool reached=false;
            if (Array.IndexOf(OS.GetCmdlineUserArgs(),"--continue")>=0)
            {
                for (int tick=0;tick<6000;tick++)
                {
                    if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                    if (loop.FieldMovie is {Active:not null} movie) loop.FieldMovieFinished(movie.Receipt);
                    // Field 80 hands over to the dock (79:4) whose arrival scene then runs; that scene is the S02 lanes' business.
                    if (loop.FieldId is 79 or 76 && !loop.Paused && !scenes.IsTransitioning && IsInstanceValid(loop.FieldView) && loop.PresentationPrepared && ++settled>=600) { reached=true; break; }
                    if (loop.Paused || scenes.IsTransitioning || !IsInstanceValid(loop.FieldView) || !loop.PresentationPrepared) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); continue; }
                    var field=loop.FieldView!.Field; field.SetPhysicsProcess(false); field.AdvanceDialogue();
                    loop._PhysicsProcess(1d/loop.SceneTickHz);
                    if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if (tick%900==0) GD.Print($"YGGDRASIL_ARRIVAL tick={tick} field={loop.FieldId} entry={loop.FieldEntry} progress={campaign.Variables.Read(0,false)} control={field.ControlEnabled} dialogues={field.Dialogues.Count}");
                }
                if (!reached) { await Capture("stuck"); GD.Print($"YGGDRASIL_ARRIVAL_STATE battle={loop.NativeBattle?.Field}.{loop.NativeBattle?.Formation} transition={loop.FieldView?.ScriptState?.Transition.Phase} movie={loop.FieldMovie?.Active?.Asset} programs={string.Join(',',loop.FieldView?.ScriptProgramNames??[])}"); }
                if (!reached) throw new InvalidOperationException($"Field 80 did not hand over to the hideout: field={loop.FieldId} progress={campaign.Variables.Read(0,false)}.");
                await Capture("hideout");
                GD.Print($"XENO_BART_LAIR_ARRIVAL_PASS from=80 field={loop.FieldId} entry={loop.FieldEntry} progress={campaign.Variables.Read(0,false)} control={loop.FieldView!.Field.ControlEnabled} same_campaign={(ReferenceEquals(loop.Campaign,campaign)?1:0)}");
                foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--world-out="))
                { using var output=System.IO.File.Create(argument[12..]); using var writer=new Utf8JsonWriter(output); campaign.WriteSave(writer); }
            }
            GD.Print($"XENO_YGGDRASIL_DEPARTURE_PASS configuration=2 mode=3 frames={frames.GetArrayLength()} saved_position={travel.YggdrasilX},{travel.YggdrasilZ} heading={travel.YggdrasilHeading} flag_2000_cleared=1 field=80 entry=1 rendered={(DisplayServer.GetName()=="headless"?0:1)}");
            loop.Paused=true; GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
