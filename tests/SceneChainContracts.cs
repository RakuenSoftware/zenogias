using Godot;
using System;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>A chained battle (event OP24) replaces the finished battle scene while the field that launched the first
/// battle stays suspended beneath it, and the chained battle's return resumes that same field
/// (SceneManager.SceneChangeMode.ReplaceActive; mirrors the engine's SceneTransitionContracts).</summary>
public partial class SceneChainContracts : Node
{
    private const string Fixture="res://addons/wol_engine/scripts/scene_transition_fixture.tscn";
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene=null;
        try
        {
            var manager=GetNode<SceneManager>("/root/SceneManager");
            var field=new Node3D { Name="RetainedField",Position=new(1,2,3) };GetTree().Root.AddChild(field);GetTree().CurrentScene=field;field.SetMeta("script_pc",2563);
            await manager.ChangeScene(Fixture,0,mode:SceneManager.SceneChangeMode.Suspend);
            var first=GetTree().CurrentScene;
            if(first==field || field.IsInsideTree())throw new InvalidOperationException("The first battle did not suspend its field.");
            int chained=0;
            for(int battle=0;battle<2;battle++)
            {
                var finished=GetTree().CurrentScene;
                await manager.ChangeScene(Fixture,0,mode:SceneManager.SceneChangeMode.ReplaceActive);
                var following=GetTree().CurrentScene;
                for(int frame=0;frame<8 && IsInstanceValid(finished);frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                if(following==finished || IsInstanceValid(finished) || field.IsInsideTree() || !IsInstanceValid(field))throw new InvalidOperationException("A chained battle leaked the finished battle or disturbed the suspended field.");
                chained++;
            }
            var last=GetTree().CurrentScene;
            await manager.ChangeScene("",0,mode:SceneManager.SceneChangeMode.Resume);
            if(GetTree().CurrentScene!=field || !field.Position.IsEqualApprox(new(1,2,3)) || field.GetMeta("script_pc").AsInt32()!=2563 || IsInstanceValid(last))throw new InvalidOperationException("The chained battle's return lost the retained field.");
            await manager.ChangeScene(Fixture,0,mode:SceneManager.SceneChangeMode.Replace);
            for(int frame=0;frame<8 && IsInstanceValid(field);frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            bool rejected=false;GetTree().CurrentScene.QueueFree();GetTree().CurrentScene=null;
            await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            // With no active scene there is nothing to replace: the stack stays as it was.
            var before=GetTree().CurrentScene;await manager.ChangeScene(Fixture,0,mode:SceneManager.SceneChangeMode.ReplaceActive);rejected=GetTree().CurrentScene==before;
            if(!rejected)throw new InvalidOperationException("ReplaceActive without an active scene was accepted.");
            GD.Print($"XENO_SCENE_CHAIN_CONTRACT_PASS chained_battles={chained} field_retained=1 finished_battle_retired=1 resume_returns_field=1 empty_replace_rejected=1");
            GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
