// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using Xeno.Combat;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>Analysis only: unchanged earned24, initial135.1 and original actor16 continuation0508. No campaign proof.</summary>
public partial class FootEtherViewContracts : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1; string? held = null;
        string[] args = OS.GetCmdlineUserArgs();
        string card = args.First(a => a.StartsWith("--world-card="))[13..];
        byte[] before = File.ReadAllBytes(card);
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            loop.Campaign = TitleLoop.ReadCard(before, DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            loop.Paused = false; loop.ChangeField(135,1);
            for (int tick = 0; tick < 600; tick++)
            {
                loop._PhysicsProcess(1.0/60); await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            var field = loop.DiscField ?? throw new Exception("Original135 missing.");
            // Explicit method invocation, NOT an earned original caller: AE1 from24 otherwise skips this continuation.
            var slot = field.Interpreter.Entities[16].Slots[1];
            slot.Pc = 0x508; slot.Script = 2; slot.Priority = 0; slot.State = 0xffff;
            GD.Print("FOOT_ETHER_METHOD original24=1 initial135entry1=1 explicit_original_actor16_continuation0508=1 roster_resource_ae_writes=0");
            for (int tick = 0; tick < 2400 && loop.DiscBattle == null; tick++)
            {
                loop._PhysicsProcess(1.0/60); await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                if(loop.Failure!="")throw new Exception(loop.Failure);
            }
            var view = loop.DiscBattle ?? throw new Exception("Original FE84 did not launch battle.");
            var encounter = view.Encounter; var state = encounter.State;
            var player = new RouteBattlePlayer(message => GD.Print("FOOT_ETHER " + message));
            long[] serial = new long[BattleState.SlotCount];
            long[] previousEp = new long[3]; for(int slotIndex=0;slotIndex<3;slotIndex++)previousEp[slotIndex]=state[slotIndex].Filled?state[slotIndex].Character.Ep:0;
            long castRequest = -1, successfulRequest = -1, paidRequest = -1; int castMask = 0; bool positive = false;
            for (int tick = 0; tick < 18000; tick++)
            {
                if(loop.Failure!="")throw new Exception(loop.Failure);
                var queue = state.Queue;
                for(int slotIndex=0;slotIndex<3;slotIndex++)
                {
                    if(!state[slotIndex].Filled)continue;
                    long ep=state[slotIndex].Character.Ep;
                    if(ep!=previousEp[slotIndex])
                    {
                        GD.Print($"FOOT_ETHER_EP tick={tick} slot={slotIndex} before={previousEp[slotIndex]} after={ep} requested={queue.Requested} selection={state.Selection.Kind}/{state.Selection.Technique}");
                        if(state.Selection.Kind==BattleSelectionKind.Techniques && state.Selection.Technique==0 && previousEp[slotIndex]-ep==2)paidRequest=queue.Requested;
                        previousEp[slotIndex]=ep;
                    }
                }
                bool guided=queue.Actor is {Slot:<3} && queue.Program==BattleProgram.PlayerTechnique && queue.Playback.Phase==Wol.Engine.Combat.SequencePhase.Playing && queue.Playback.Current.Kind==BattleActionKind.Attack && queue.Playback.Current.DamageRecord==22;
                if(guided && castRequest!=queue.Running)
                {
                    castRequest=queue.Running; castMask=queue.Playback.Current.TargetMask;
                    GD.Print($"FOOT_ETHER_CAST tick={tick} request={castRequest} actor={queue.Actor!.Slot} character={queue.Actor.Character.Id} record=22 ep={queue.Actor.Character.Ep}/{queue.Actor.Character.MaxEp} targetmask={queue.Playback.Current.TargetMask:x}");
                }
                // Observe EVERY popup serial even outside the technique: an old physical total is never proof of Ether.
                for(int target=0;target<BattleState.SlotCount;target++)
                {
                    ref readonly var popup=ref state.Displays[target];
                    if(popup.Serial<=serial[target])continue;
                    serial[target]=popup.Serial;
                    string action=queue.Playback.Phase==Wol.Engine.Combat.SequencePhase.Playing?$"{queue.Playback.Current.Kind}/{queue.Playback.Current.DamageRecord}":queue.Playback.Phase.ToString();
                    GD.Print($"FOOT_ETHER_POPUP tick={tick} target={target} serial={popup.Serial} kind={popup.Kind} amount={popup.Amount} program={queue.Program} request={queue.Running} action={action} guided={guided}");
                    if(castRequest==queue.Running && queue.Program==BattleProgram.PlayerTechnique && target>=3 && (castMask&(1<<target))!=0 && (popup.Kind is 0 or 5) && popup.Amount>0){positive=true;successfulRequest=queue.Running;}
                }
                if(positive && paidRequest==successfulRequest && queue.Completed>=successfulRequest)
                {
                    if(held!=null){RouteBattlePlayer.PressInput(held,false);held=null;}
                    string capture=args.FirstOrDefault(a=>a.StartsWith("--capture="))?[10..]??"";
                    if(capture!="" && GetViewport().GetTexture().GetImage().SavePng(capture)!=Error.Ok)throw new Exception("Capture failed.");
                    GD.Print($"FOOT_ETHER_VIEW_PASS ordinary_pad=1 positive_record22_damage=1 cost2_paid=1 completed_request={successfulRequest} campaign=0"); code=0;break;
                }
                string? want=loop.Paused?null:player.Step(encounter,view.PresentedAction);
                if(want!=held){if(held!=null)RouteBattlePlayer.PressInput(held,false);if(want!=null)RouteBattlePlayer.PressInput(want,true);held=want;}
                loop._PhysicsProcess(1.0/60); await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                if(tick%600==0)GD.Print($"FOOT_ETHER_STATE tick={tick} turn={state.Cycle.Requested}/{state.Cycle.Completed} slot={state.Cycle.Slot} phase={state.Phase} ap={state.RemainingAp} queue={queue.Requested}/{queue.Completed} cast={castRequest} playback={view.Playback.Describe()}");
            }
            if(code!=0)throw new Exception("No positive Ether before method budget.");
            if(!before.AsSpan().SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Immutable24 changed.");
        }
        catch(Exception error){GD.PrintErr("FOOT_ETHER_VIEW_ERROR "+error);code=1;}
        if(!before.AsSpan().SequenceEqual(File.ReadAllBytes(card))){GD.PrintErr("FOOT_ETHER_CARD_CHANGED");code=1;}else GD.Print("FOOT_ETHER_CARD_UNCHANGED");
        if(held!=null)RouteBattlePlayer.PressInput(held,false);
        GetTree().Quit(code);
    }
}
