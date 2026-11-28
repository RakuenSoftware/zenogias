// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Wol.Engine;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Original OP24 closing program and production scene-return method. Victory is a callback input,
/// not a played fight: no enemies are killed, rewards finalized, or campaign checkpoint produced.</summary>
public partial class ChainedBattleViewContracts : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene=null;
        int code=1;
        try
        {
            string card=OS.GetCmdlineUserArgs().Single(a=>a.StartsWith("--world-card="))[13..];byte[] before=File.ReadAllBytes(card);
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);
            var scenes=GetNode<SceneManager>("/root/SceneManager");
            loop.Campaign=TitleLoop.ReadCard(before,DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            var world=loop.Campaign;
            string Resources()=>string.Join(";",Enumerable.Range(0,11).Select(i=>world.Roster.Get(i)).Select(c=>$"{c.Id}:{c.Hp}:{c.Ep}:{c.Gear.Hp}:{c.Gear.Fuel}"))+"/"+world.Gold;
            string resources=Resources();
            var members=Enumerable.Range(0,11).Select(i=>world.Roster.Get(i)).ToArray();
            int[] party=world.Roster.Active.Select(c=>c.Id).ToArray();
            bool SameRoster()=>ReferenceEquals(loop.Campaign,world)&&members.Select((c,i)=>ReferenceEquals(c,world.Roster.Get(i))).All(v=>v)&&party.SequenceEqual(world.Roster.Active.Select(c=>c.Id));
            async Task Wait(Func<bool> done,string label)
            {
                int frame=0;for(;frame<2400&&!done()&&loop.Failure=="";frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                if(!done()||loop.Failure!="")throw new Exception(label+": "+loop.Failure);
            }
            loop.ChangeField(147,2);
            await Wait(()=>GodotObject.IsInstanceValid(loop.DiscField)&&!scenes.IsTransitioning,"field startup");
            var retained=loop.DiscField!;int resumed=0;retained.TreeEntered+=()=>resumed++;
            var sound=(Xeno.Sound.XenoSound)retained.Host.Sound;int music=sound.RequestedMusic;
            var request=new BattleHandoff(174,14,true,null,BattleEntryMode.Scripted);
            if(!retained.State.BattleHandoff.Request(request))throw new Exception("Owner refused initial request");
            loop.StartDiscBattle(request);
            await Wait(()=>GodotObject.IsInstanceValid(loop.DiscBattle)&&!scenes.IsTransitioning&&!loop.Paused,"first battle");
            var first=loop.DiscBattle!;var firstState=first.Encounter.State;
            async Task Closing(DiscBattleView view,int formation)
            {
                int f=0;
                for(;f<1800&&view.Encounter.EventOpening;f++){view.Tick(0);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
                if(view.Encounter.EventOpening)throw new Exception("Opening did not finish "+formation);
                view.Encounter.State.Script!.BeginClosingRun();
                for(f=0;f<1800;f++)
                {
                    view.Tick(0);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if(!view.Encounter.Event!.Calling&&view.Encounter.State.Script.CombatActive)break;
                }
                if(f==1800)throw new Exception("Closing did not return "+formation);
                GD.Print($"CHAIN_VIEW_CLOSING formation={formation} chain={view.Encounter.State.Script.Chain} frames={f}");
            }
            await Closing(first,14);
            if(first.Encounter.State.Script!.Chain is not { Formation:13,Entry:BattleEntryMode.Encounter })throw new Exception("Original event46 did not queue13/0");
            if(retained.IsInsideTree()||resumed!=0)throw new Exception("Field resumed before chain");
            loop.DiscBattleReturned(BattleExit.Victory);
            await Wait(()=>GodotObject.IsInstanceValid(loop.DiscBattle)&&!ReferenceEquals(loop.DiscBattle,first)&&!scenes.IsTransitioning&&!loop.Paused,"queued battle");
            var second=loop.DiscBattle!;
            if(GodotObject.IsInstanceValid(first)||ReferenceEquals(firstState,world.Battle)||!ReferenceEquals(world.Battle,second.Encounter.State))throw new Exception("Old battle was not freed before new world owner");
            if(loop.DiscBattleRequest is not { Formation:13,Entry:BattleEntryMode.Encounter,Resume:true }||second.Encounter.State.Script!.Chain!=null||second.Playback.EntryMode!=BattleEntryMode.Encounter||!loop.DiscBattleMusicContinues)throw new Exception("Queued request/entry/one-shot mismatch");
            if(retained.IsInsideTree()||resumed!=0||retained.State.BattleHandoff.Active!=request)throw new Exception("Retained field changed during chain");
            if(sound.FieldMusicBeforeBattle!=music||Resources()!=resources||!SameRoster())throw new Exception("Chain changed held music or canonical resources");
            GD.Print("CHAIN_VIEW_REPLACED old_freed=1 same_world=1 field_still_suspended=1 queued_entry=0 held_music_unchanged=1");
            await Closing(second,13);
            if(second.Encounter.State.Script!.Chain!=null)throw new Exception("Original event45 unexpectedly queues");
            loop.DiscBattleReturned(BattleExit.Victory);
            await Wait(()=>ReferenceEquals(loop.DiscField,retained)&&!scenes.IsTransitioning&&!loop.Paused,"final field return");
            if(GodotObject.IsInstanceValid(second)||world.Battle!=null||loop.DiscBattle!=null||loop.DiscBattleRequest!=null||loop.DiscBattleMusicContinues||resumed!=1||retained.State.BattleHandoff.Active!=null)throw new Exception("Final owner/field resume count mismatch");
            if(Resources()!=resources||!SameRoster()||sound.RequestedMusic!=music||!before.AsSpan().SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Resources/music/card changed");
            GD.Print("CHAIN_VIEW_PASS original_events=46,45 old_battles_freed=2 field_resumes=1 canonical_resources_unchanged=1 card_unchanged=1 callback_method_only=1");code=0;
        }
        catch(Exception e){GD.PrintErr("CHAIN_VIEW_ERROR "+e);}
        GetTree().Quit(code);
    }
}
