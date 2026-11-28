// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xeno.Battle;

namespace Xeno.Tests;

/// <summary>Isolated resource-owner/render lifecycle on an immutable earned party. No battle win or campaign transition.</summary>
public partial class AbilityPartyViewContracts : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code=1;
        try
        {
            string[] args=OS.GetCmdlineUserArgs();string card=args.Single(a=>a.StartsWith("--world-card="))[13..];string output=args.Single(a=>a.StartsWith("--output="))[9..];byte[] before=File.ReadAllBytes(card);
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Campaign=TitleLoop.ReadCard(before,DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            loop.StartDiscBattle(new BattleHandoff(55,1,false,null,BattleEntryMode.Scripted));
            for(int f=0;f<1800&&loop.DiscBattle==null&&loop.Failure=="";f++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            var view=loop.DiscBattle??throw new Exception("Missing battle: "+loop.Failure);var p=view.Playback;var g=p.Gears??throw new Exception("Need an earned mounted party");
            var slots=Enumerable.Range(0,3).Where(s=>view.Encounter.State[s].Filled&&view.Encounter.State[s].Mounted).ToArray();if(slots.Length!=2)throw new Exception("Expected the immutable earned two-Gear party");
            var present=typeof(DiscBattleView).GetMethod("PresentFrame",BindingFlags.Instance|BindingFlags.NonPublic)!;
            var bodyField=typeof(DiscBattleView).GetField("_gearBodies",BindingFlags.Instance|BindingFlags.NonPublic)!;
            var load=typeof(BattlePlayback).GetMethod("LoadAbility",BindingFlags.Instance|BindingFlags.NonPublic)!;
            var resources=slots.Select(s=>view.Encounter.State[s].Character).Select(c=>(c.Hp,c.Ep,c.Gear.Hp,c.Gear.Fuel)).ToArray();var enemy=g.Controllers[3];
            void Frame(){p.Frame();present.Invoke(view,null);if(view.Pictures.Flush()!=Error.Ok)throw new Exception("VRAM refresh failed");}
            Frame();
            foreach(int resource in new[]{13,36,41,138})
            {
                var bodies=(Node3D?[])bodyField.GetValue(view)!;var old=slots.Select(s=>bodies[s]).ToArray();if(old.Any(b=>b==null))throw new Exception("Missing initial rendered rig");
                p.Vm.Actor=p.Bodies[3];int ready=0;load.Invoke(p,new object[]{resource,(Action)(()=>ready++)});
                int f=0;for(;f<500&&ready==0;f++){Frame();await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
                bodies=(Node3D?[])bodyField.GetValue(view)!;
                if(ready!=1||slots.Any(s=>g.Controllers[s]!=null||bodies[s]!=null)||old.Any(b=>b!.IsVisibleInTree()))throw new Exception("Released Gear retained a visible rendered body");
                GetViewport().GetTexture().GetImage().SavePng($"{output}-{resource}-released.png");
                p.Vm.SignalRaised=true;for(int k=0;k<3;k++){Frame();await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
                bodies=(Node3D?[])bodyField.GetValue(view)!;
                for(int k=0;k<slots.Length;k++){int s=slots[k];if(g.Controllers[s]==null||bodies[s]==null||!bodies[s]!.IsVisibleInTree()||ReferenceEquals(old[k],bodies[s]))throw new Exception("Reload did not create a fresh visible rig");}
                if(p.AbilityPartyKind!=0||!ReferenceEquals(enemy,g.Controllers[3]))throw new Exception("Changed unrelated enemy controller");
                // Animation 0 is the original Gear arrival program, not an instantaneous pose at home.
                for(int settle=0;settle<60;settle++){Frame();await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
                var after=slots.Select(s=>view.Encounter.State[s].Character).Select(c=>(c.Hp,c.Ep,c.Gear.Hp,c.Gear.Fuel)).ToArray();if(!resources.SequenceEqual(after))throw new Exception("Presentation changed canonical resources");
                GetViewport().GetTexture().GetImage().SavePng($"{output}-{resource}-reloaded.png");
                GD.Print($"ABILITY_PARTY_VIEW resource={resource} exit_frames={f} released_hidden=1 fresh_visible=1 enemy_unchanged=1 canonical_resources_unchanged=1");
                // Each method-contract case starts the next original ability with its action-start signal cleared.
                p.Vm.SignalRaised=false;
            }
            if(!before.AsSpan().SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Earned card changed");
            GD.Print("ABILITY_PARTY_VIEW_PASS banks=4 earned_card_unchanged=1 analysis_only=1");code=0;
        }
        catch(Exception e){GD.PrintErr("ABILITY_PARTY_VIEW_ERROR "+e);}
        GetTree().Quit(code);
    }
}
