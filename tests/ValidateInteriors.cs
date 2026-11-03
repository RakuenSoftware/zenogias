using Godot;
using System;
using System.Threading.Tasks;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Invokes original door and NPC events, separately from physical path coverage.</summary>
public partial class ValidateInteriors : Node
{
    private TitleLoop _loop=null!;
    private async Task Pump(int ticks)
    {
        for(int tick=0;tick<ticks;tick++)
        {
            if(GetTree().Paused){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
            if(_loop.Failure!="")throw new InvalidOperationException(_loop.Failure);
            if(IsInstanceValid(_loop.FieldView)){_loop.FieldView!.Field.SetPhysicsProcess(false);_loop.FieldView.Field._PhysicsProcess(1d/60);}
            _loop._PhysicsProcess(1d/60);if(tick%15==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        }
    }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            _loop=GetNode<TitleLoop>("/root/TitleLoop");_loop.Paused=true;_loop.SetPhysicsProcess(false);_loop.BackgroundEvents=false;
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);
            foreach(var route in new[]{(Door:57,Room:10,Exit:12,Entrance:5),(Door:51,Room:11,Exit:13,Entrance:6)})
            {
                _loop.State=new(){["world"]=Json.ParseString("""{"vars":{"0":7}}""")};_loop.ChangeField(1,7);await Pump(180);
                if(route.Room==11)
                {
                    _loop.FieldInteractionRequested("37",false);for(int tick=0;tick<240;tick++){if(IsInstanceValid(_loop.FieldView)&&tick%15==0)_loop.FieldView!.Field.AdvanceDialogue();await Pump(1);}
                    if(!_loop.State["world"].AsGodotDictionary()["entities"].AsGodotDictionary()["51"].AsGodotDictionary()["enabled"].AsBool())throw new InvalidOperationException("Original door prerequisite was skipped.");
                }
                _loop.FieldInteractionRequested(route.Door.ToString(),false);await Pump(180);
                if(_loop.FieldId!=route.Room)throw new InvalidOperationException("Original door did not enter room "+route.Room);var field=_loop.FieldView!.Field;if(!field.ControlEnabled||field.PlayerTriangle<0)throw new InvalidOperationException("Room did not restore control.");
                _loop.FieldInteractionRequested("9",false);bool dialogue=false;
                for(int tick=0;tick<300;tick++){if(field.Dialogues.Count>0){dialogue=true;if(tick%15==0)field.AdvanceDialogue();}await Pump(1);}
                var request=_loop.State["world"].AsGodotDictionary()["requests"].AsGodotDictionary()["9.2"].AsGodotDictionary();if(!dialogue||request["requested"].AsInt32()!=request["completed"].AsInt32())throw new InvalidOperationException("Original conversation failed.");
                _loop.FieldInteractionRequested(route.Room==10?"10":"11",false);await Pump(180);_loop.FieldInteractionRequested(route.Exit.ToString(),false);await Pump(240);
                if(_loop.FieldId!=1||_loop.FieldEntry!=route.Entrance||_loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["0"].AsInt32()!=7||!_loop.FieldView!.Field.ControlEnabled)throw new InvalidOperationException("Room exit lost the original village entrance.");
                GD.Print($"LAHAN_INTERIOR_PASS field={route.Room} entrance={route.Entrance}");
            }
            _loop.Paused=true;await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene);GD.Print("XENO_CSHARP_INTERIORS_PASS doors=2 conversations=2 secondary_interactions=2 returns=2");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
