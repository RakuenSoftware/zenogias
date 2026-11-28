// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Xeno.Tests;

/// <summary>Explicit isolated new-kernel UNIT assumptions; never campaign/card qualification.</summary>
public partial class NativeEscapePathContracts : Node
{
    private TitleLoop _loop=null!;
    private string _output="";
    private int _tick;
    private readonly List<object> _visits=new();
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene=null;
        int result=1;
        try
        {
            _output=OS.GetCmdlineUserArgs().First(a=>a.StartsWith("--output="))[9..];
            Directory.CreateDirectory(_output);
            _loop=GetNode<TitleLoop>("/root/TitleLoop"); _loop.Paused=true; _loop.SetPhysicsProcess(false);
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets();
            if(assets.Failure!="")throw new Exception(assets.Failure);
            var world=XenoNewGame.Create(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            world.Roster.Get(3).Available=true; world.Roster.Get(0).Available=true;
            world.Roster.SetActive([0,3]); world.RestoreGuest(true,2);
            world.Variables.Write(0,72);
            _loop.Campaign=world;
            GD.Print("ESCAPE_PATH_UNIT_ASSUMPTIONS new_native_kernel=true GP=72 initial=171.1 party=[0,3,11] party_order_source=original167_INIT0011_remove3_0014_remove11_0017_join3_001c_join11 all_other_globals=new_kernel_defaults unproven_context=true cards=false campaign=false no_battle_outcomes_granted=true");
            // The sole explicit field admission. All subsequent changes must come from original scripts.
            _loop.ChangeField(171,1);
            int[] expectedFields=[171,165,164,165,164,168,169,168]; int[] expectedEntries=[1,0,2,0,0,0,0,0]; int[] expectedProgress=[72,72,72,73,73,73,73,75];
            int next=0; ulong lastView=0; int lastEnteredTick=0;
            for(_tick=0;_tick<40000;_tick++)
            {
                if(_loop.Failure!="")throw new Exception(_loop.Failure);
                if(GodotObject.IsInstanceValid(_loop.DiscField) && _loop.DiscField!.State!=null)
                {
                    var view=_loop.DiscField; ulong serial=view.GetInstanceId();
                    if(serial!=lastView)
                    {
                        lastView=serial;lastEnteredTick=_tick;
                        int progress=view.Interpreter.Get(0);
                        GD.Print($"ESCAPE_PATH_VISIT ordinal={next} tick={_tick} field={view.FieldId} entry={_loop.FieldEntry} GP={progress} view={serial} executed={view.Interpreter.Executed}");
                        _visits.Add(new{ordinal=next,tick=_tick,field=view.FieldId,entry=_loop.FieldEntry,progress,view=serial});
                        if(next>=expectedFields.Length || view.FieldId!=expectedFields[next] || _loop.FieldEntry!=expectedEntries[next] || progress!=expectedProgress[next])throw new Exception("Original script path differed from declared source expectation at ordinal "+next);
                        next++;
                        await Capture($"visit-{next}-field{view.FieldId}");
                    }
                    if(_tick%300==0)GD.Print($"ESCAPE_PATH_TICK tick={_tick} field={view.FieldId} entry={_loop.FieldEntry} GP={view.Interpreter.Get(0)} actor={view.Host.ControlledActor} hold={view.State.Control.PlayerHold} executed={view.Interpreter.Executed} sixflags={(view.Interpreter.Entities.Length>8?view.Interpreter.Entities[6].Flags4:0):x8} pcs={string.Join(',',view.Interpreter.Entities.Select(e=>e.Pc.ToString("x4")))}");
                    if(view.FieldId==169 && _tick-lastEnteredTick>0 && (_tick-lastEnteredTick)%300==0) await Capture($"movie169-t{_tick}");
                    if(next==expectedFields.Length && _tick-lastEnteredTick>=60)
                    {
                        await Capture("final168-GP75");result=0;break;
                    }
                }
                // Ordinary confirm only: no directional path assistance, scripted requests, or forced transitions.
                if(_tick%16<8)Input.ActionPress("ui_accept");else Input.ActionRelease("ui_accept");
                _loop._PhysicsProcess(1.0/60);
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if(result!=0)throw new Exception("Bounded native path did not reach168 within40000 host ticks.");
            GD.Print("ESCAPE_PATH_UNIT_PASS original_transitions=171.1->165.0->164.2->165.0->164.0->168.0->169.0->168.0 GP75 cards=false campaign=false");
        }
        catch(Exception error){GD.PrintErr("ESCAPE_PATH_UNIT_FAIL "+error);}
        finally
        {
            Input.ActionRelease("ui_accept");
            if(_output!="")File.WriteAllText(Path.Combine(_output,"receipt.json"),JsonSerializer.Serialize(new{kind="ISOLATED_NATIVE_ESCAPE_PATH_UNIT",campaign=false,cards=false,result,ticks=_tick,assumptions="new native kernel;GP72;party[0,3,11] source-derived-original167-reorder;initial171entry1;all other globals unproven kernel defaults",visits=_visits},new JsonSerializerOptions{WriteIndented=true}));
        }
        GetTree().Quit(result);
    }
    private async System.Threading.Tasks.Task Capture(string name)
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_output,name+".png"));
    }
}
