// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Xeno.Battle;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests;

/// <summary>Isolated presentation fixture: the actual battle view's resident-picture loader and c3 37 restore binding.
/// Original effect bytes run through the owning VM; this does not qualify a played campaign or combat outcome.</summary>
public partial class ResidentPicturesViewContracts : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene=null;
        int result=1;
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            loop.Campaign=XenoNewGame.Create(disc);
            loop.StartDiscBattle(new BattleHandoff(2,2,false,null,BattleEntryMode.Scripted));
            for(int frame=0;frame<600 && loop.DiscBattle==null && loop.Failure=="";frame++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            if(loop.Failure!="")throw new Exception(loop.Failure);
            var view=loop.DiscBattle??throw new Exception("Presentation fixture did not load the battle.");
            ulong entryDeadline=Time.GetTicksMsec()+10000;
            while(loop.Paused && Time.GetTicksMsec()<entryDeadline) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            if(loop.Paused)throw new Exception("The original battle-entry presentation did not finish.");
            var playback=view.Playback;
            var expected=new PsxVram(); var rectangles=new List<(int X,int Y,int W,int H)>();
            expected.Written+=(x,y,w,h)=>rectangles.Add((x,y,w,h));
            BattleEffectBanks.UploadCommonPictures(disc,expected);
            void CheckPictures(string phase)
            {
                foreach(var (x,y,w,h) in rectangles)
                    for(int r=0;r<h;r++)for(int c=0;c<w;c++)
                        if(view.Vram[x+c,y+r]!=expected[x+c,y+r])throw new Exception($"{phase}: resident word differs at ({x+c},{y+r}).");
            }
            CheckPictures("initial loader");
            foreach(var (x,y,w,h) in rectangles)view.Vram.Fill(x,y,w,h,31,31,31);
            var bank=BattleEffectBanks.Ability(disc,13); int pc=-1;
            for(int animation=0;animation<bank.AnimationCount && pc<0;animation++)
                foreach(var (at,instruction) in BattleEffectDecoder.Reachable(bank.Data,[bank.AnimationHeader(animation)]))
                    if(instruction.Opcode==0xc3 && instruction.Sub==0x37){pc=at;break;}
            if(pc<0 || playback.ReloadResidentPictures==null)throw new Exception("The original effect request or production VRAM owner is missing.");
            var task=new BattleEffectTask {Name="resident-picture view contract",Code=bank.Data,Cursor=pc};
            playback.Vm.Execute(task);
            if(!playback.Vm.ResidentPicturesDue)throw new Exception("Original c3 37 did not request restoration.");
            var queue=view.Encounter.State.Queue; queue.Actor=view.Encounter.State[0];
            var plan=new List<BattleAction>{new(BattleActionKind.Delay,Delay:0)};queue.Playback.Begin(ref plan);queue.Playback.Advance();
            for(int frame=0;frame<20 && queue.Playback.AwaitingPlayback;frame++)playback.Frame();
            if(queue.Playback.AwaitingPlayback || playback.Vm.ResidentPicturesDue)throw new Exception("The production action-end callback did not complete.");
            CheckPictures("production reload");
            await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            foreach(string argument in OS.GetCmdlineUserArgs())
                if(argument.StartsWith("--capture=",StringComparison.Ordinal))GetViewport().GetTexture().GetImage().SavePng(argument[10..]);
            GD.Print($"RESIDENT_PICTURES_VIEW initial=1 ability=13 pc={pc:x} actual_callback=1 rectangles={rectangles.Count} exact_words=1 failed=0");
            result=0;
        }
        catch(Exception error){GD.PrintErr("RESIDENT_PICTURES_VIEW error "+error);}
        GetTree().Quit(result);
    }
}
