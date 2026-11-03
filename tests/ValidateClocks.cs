using Godot;
using System;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Game clock adaptation without disc data or a renderer.</summary>
public partial class ValidateClocks : Node
{
    public override void _Ready()
    {
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.BackgroundEvents=false;loop.FieldId=-1;loop.FieldView=null;loop.Paused=false;
            var catalog=Json.ParseString("""
            [{"id":"clock","start_action":"begin","entry":"delay","nodes":{
              "delay":{"transitions":[{"automatic":true,"commands":[{"type":"wait","args":{"ticks":1},"await":true}],"to":"waiting"}]},
              "waiting":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","clock"]},"effects":[{"op":"add","path":["count"],"value":1}],"to":"delay"}]}}}]
            """).AsGodotArray();
            foreach(int source in new[]{30,60})foreach(int callback in new[]{30,60,120,240})
            {
                loop.Runtime=new WorldEventRuntime(catalog);loop.State=loop.Runtime.Dispatch(loop.Runtime.InitialState(new(){["input"]=new GDictionary{["buttons"]=0},["count"]=0}),"begin")["state"].AsGodotDictionary();loop.SceneTickHz=source;loop.SceneTickAccumulator=0;
                // A low callback cadence may carry multiple source ticks. A game
                // normally receives fixed 60 Hz physics; drain due work explicitly.
                for(int frame=0;frame<callback;frame++) { loop._PhysicsProcess(1d/callback); while(loop.SceneTickAccumulator>=1-.000001)loop._PhysicsProcess(0); }
                var world=loop.State["world"].AsGodotDictionary();
                if(loop.Failure!=""||world["_event_clock"].AsInt32()!=source||world["count"].AsInt32()!=source)throw new InvalidOperationException($"Source {source} clock changed at {callback} callbacks: {Json.Stringify(world)}");
            }
            loop.Runtime!.AdvanceTicks(loop.State,background:true);
            GD.Print("XENO_CSHARP_CLOCKS_PASS source_hz=30,60 callback_hz=30,60,120,240 seconds=1 receipts_exact=1");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
