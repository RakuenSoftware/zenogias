using System;
using System.Globalization;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private bool _nativeBattleDrawing;
    private Action<XenoWorld>?[,,,]? _battleReactions;
    private void RegisterBattleDrawingState(JsonElement program,XenoWorld? campaign)
    {
        if (!program.GetProperty("source").TryGetProperty("native_combat",out var native) || !native.GetBoolean()) return;
        _nativeBattleDrawing=true;_battleReactions=new Action<XenoWorld>?[11,2,32,11];
        if (program.TryGetProperty("battle_reactions",out var reactions)) foreach (var reaction in reactions.EnumerateArray())
        {
            int actor=reaction.GetProperty("actor").GetInt32(),animation=reaction.GetProperty("animation").GetInt32(),origin=reaction.TryGetProperty("origin",out var sourceOrigin)?sourceOrigin.GetInt32():0;
            if(campaign?.Battle is not { } battle || !Combat.BattleDrawings.MatchesProfile(reaction,battle,includeMountForms:true))continue;
            if ((uint)actor>=11 || (uint)animation>=32 || origin is <-1 or >10) throw new ArgumentException("Invalid native battle reaction binding.");
            using var instruction=JsonDocument.Parse("{\"op\":\"add\",\"path\":"+reaction.GetProperty("request").GetRawText()+",\"value\":1}");
            var request=BindEffect(instruction.RootElement);
            Action<XenoWorld> invoke=request;
            if(reaction.TryGetProperty("generation",out var generation))
            {
                using var replacement=JsonDocument.Parse("{\"op\":\"add\",\"path\":"+generation.GetRawText()+",\"value\":1}");
                var replace=BindEffect(replacement.RootElement);invoke=world=> {replace(world);request(world);};
            }
            bool generic=!reaction.TryGetProperty("character",out var profile) || profile.GetInt32()<0;
            int form=reaction.TryGetProperty("gear",out var gear) && gear.GetInt32()>=0?1:0;
            for(int body=generic?0:form;body<(generic?2:form+1);body++)for (int selected=origin<0?0:origin;selected<(origin<0?11:origin+1);selected++)
            {
                if (_battleReactions[actor,body,animation,selected]!=null) throw new ArgumentException("Duplicate native battle reaction.");
                _battleReactions[actor,body,animation,selected]=invoke;
            }
        }
        var scene=_scene;var movement=Field.Effects;
        if(program.GetProperty("world").TryGetProperty("battle_effects",out var effects))
        {
            int invocation=0;
            foreach(var definition in effects.EnumerateObject())
            {
                if(!definition.Value.TryGetProperty("requested",out _) && !definition.Value.TryGetProperty("completed",out _) && !definition.Value.TryGetProperty("running",out _))continue;
                var effect=movement.Invocations[invocation++];if(!definition.Value.TryGetProperty("target_slot",out _))continue;
                string prefix="battle_effects/"+definition.Name+"/";
                ReadOnlyText(prefix+"target_actor",world=>world.Battle![effect.TargetSlot].ActorId);
                ReadOnlyInteger(prefix+"target_camera",_=>1<<effect.TargetSlot);
                ReadOnlyInteger(prefix+"target_extent",world=>world.Battle![effect.TargetSlot].Mounted?(int)(scene.GetRigDrawingHeight(world.Battle[effect.TargetSlot].ActorId)*64)>>1:scene.GetPresentedActorDrawing(world.Battle[effect.TargetSlot].ActorId) is { } drawing?world.Battle[effect.TargetSlot].ScaleFrameBound(drawing.SourceExtent??0):0);
                ReadOnlyInteger(prefix+"target_height",world=>world.Battle![effect.TargetSlot].Mounted?(int)(scene.GetRigDrawingHeight(world.Battle[effect.TargetSlot].ActorId)*64):scene.GetPresentedActorDrawing(world.Battle[effect.TargetSlot].ActorId) is { } drawing?world.Battle[effect.TargetSlot].ScaleFrameBound(drawing.SourceHeight??0):0);
                ReadDependency(prefix+"target_extent","_event_clock");ReadDependency(prefix+"target_height","_event_clock");
            }
        }
        for (int index=0;index<3;index++)
        {
            int axis=index;Number("battle/movement_goal/"+"xyz"[axis],_=>movement.Destination[axis],(_,value)=>{ var point=movement.Destination;point[axis]=(float)value;movement.Destination=point; });
        }
        Record("battle/movement_goal",_=>movement.Destination,(_,value)=>movement.Destination=value,static value=>new System.Numerics.Vector3(value.GetProperty("x").GetSingle(),value.GetProperty("y").GetSingle(),value.GetProperty("z").GetSingle()),"battle/movement_goal/x","battle/movement_goal/y","battle/movement_goal/z");
        for(int index=0;index<3;index++)
        {
            int axis=index;string address="battle/attack_target_center/"+"xyz"[axis];
            Number(address,world=>
            {
                int mask=world.Battle!.Queue.Playback.Current.TargetMask,sum=0,count=0;double scale=axis==1?-64:64;
                for(int slot=0;slot<Combat.BattleState.SlotCount;slot++)if((mask&(1<<slot))!=0)
                {
                    if(!scene.Actors.TryGetValue(world.Battle[slot].ActorId,out var actor))throw new InvalidOperationException("An action target has no installed drawing origin.");
                    sum=unchecked(sum+(int)(actor.Position[axis]*scale*65536));count++;
                }
                if(count==0)throw new InvalidOperationException("An effect target center requires the action's target list.");
                return unchecked((short)((sum/count)>>16))/scale;
            },(_,_)=>throw new InvalidOperationException("An effect target center is a read-only drawing address."));ReadDependency(address,"_event_clock");
        }
        Integer("battle/display/requested",static world=>world.Battle!.Displays.Requested,static (world,value)=>world.Battle!.Displays.Requested=value);
        ReadOnlyInteger("battle/action_defeated_mask",static world=>world.Battle!.Queue.Playback.Current.DefeatedMask);
        ReadOnlyInteger("battle/action_camera_mask",static world=>world.Battle!.Queue.Playback.AwaitingPlayback?world.Battle.Queue.Playback.Current.TargetMask:world.Battle.Controls.CameraMask);
        ReadOnlyInteger("battle/living_camera_mask",static world=>
        {
            int mask=0;for(int slot=0;slot<Combat.BattleState.SlotCount;slot++)
            {var actor=world.Battle![slot];if(actor.Filled && !actor.Hidden && actor.Hp>0)mask|=1<<slot;}
            return mask;
        });
        ReadOnlyInteger("battle/attack_origin_slot",static world=>world.Battle!.Queue.Actor!.Slot);
        ReadOnlyInteger("battle/attack_initial_target",static world=>world.Battle!.Queue.Playback.Current.Target);
        ReadOnlyInteger("battle/attack_next_target",static world=>world.Battle!.NextDrawingRecipient);
        Integer("battle/attack_drawing_target",static world=>world.Battle!.CurrentDrawingRecipient,static (world,value)=>
        {if(value is <0 or >=Combat.BattleState.SlotCount)throw new ArgumentOutOfRangeException(nameof(value));world.Battle!.DrawingRecipient=(int)value;});
        ReadOnlyInteger("battle/attack_camera_actors",static world=>1<<world.Battle!.CurrentDrawingRecipient);
        ReadOnlyInteger("battle/attack_group_camera_mask",static world=>(1<<world.Battle!.Queue.Actor!.Slot)|world.Battle.Queue.Playback.Current.TargetMask);
        // Effect c3 65 (800b4e38) frames the queued action's recipients alone (800d3634), without the caster.
        ReadOnlyInteger("battle/attack_target_camera_mask",static world=>world.Battle!.Queue.Playback.Current.TargetMask);
        ReadOnlyInteger("battle/attack_pair_camera_actors",static world=>(1<<world.Battle!.Queue.Actor!.Slot)|(1<<world.Battle.CurrentDrawingRecipient));
        ReadOnlyInteger("battle/attack_origin_camera_actors",static world=>1<<world.Battle!.Queue.Actor!.Slot);
        ReadOnlyText("battle/attack_origin_actor",static world=>world.Battle!.Queue.Actor!.ActorId);
        ReadOnlyText("battle/attack_target_actor",static world=>world.Battle![world.Battle.CurrentDrawingRecipient].ActorId);
        // The ability resource the last queued context 13 loaded (800d39e4); a Gear drawing whose OP73 plays it selects its variant by it.
        ReadOnlyInteger("battle/prepared_ability",static world=>world.Battle!.PreparedAbility);
        ReadDependency("battle/prepared_ability","_event_clock");
        foreach (var entry in program.GetProperty("world").GetProperty("battle_drawing").EnumerateArray())
        {
            int slot=entry.GetInt32();if ((uint)slot>=11) throw new ArgumentException("Invalid battle drawing slot.");
            string actorId=slot.ToString(CultureInfo.InvariantCulture),prefix="battle_slots/"+actorId+"/";
            if (!scene.Actors.ContainsKey(actorId)) throw new ArgumentException("The battle drawing has no installed actor.");
            Integer(prefix+"source_scale",world=>world.Battle![slot].SourceScale,(world,value)=>world.Battle![slot].SourceScale=checked((int)value));
            ReadOnlyInteger(prefix+"character_id",world=>world.Battle![slot].Filled?world.Battle[slot].Character.Id:255);
            // The Gear a mounted party slot holds: a slot the player fills links one variant per Gear and resolves it
            // here when an action names the slot (retail 800aefd4 reads the live entity, 800d3368).
            ReadOnlyInteger(prefix+"gear_id",world=>world.Battle![slot].Filled && world.Battle[slot].Mounted?world.Battle[slot].Character.Gear.Id:255);
            // Event OP4B (801e7684) sets bit 0 of the participant's combat record word +0x36.
            Integer(prefix+"status36",world=>world.Battle![slot].Character.Status36&0xffff,(world,value)=>world.Battle![slot].Character.Status36=unchecked((int)value)&0xffff);
            ReadOnlyBoolean(prefix+"mounted",world=>world.Battle![slot].Mounted);
            // Effect ec 61 (800b4070) compares its target's X with the formation home (800c3eb0 +0e).
            Number(prefix+"home/x",world=>world.Battle![slot].Home.X,static (_,_)=>throw new InvalidOperationException("A battle home is owned by the formation."));
            ReadDependency(prefix+"mounted","_event_clock");
            int gearHeight=0;var bankHeights=new Dictionary<string,int>();
            // [slot, height] or, for a slot with one body per Gear, [slot, height, Gear, rig bank].
            if(program.TryGetProperty("battle_heights",out var heights))foreach(var height in heights.EnumerateArray())if(height[0].GetInt32()==slot)
            {if(height.GetArrayLength()>3)bankHeights[height[3].GetString()!]=height[1].GetInt32();else gearHeight=height[1].GetInt32();}
            foreach(var installed in scene.RigBanks)if(installed.Key.Actor==actorId)
            {
                installed.Value.DrawingHeight=bankHeights.GetValueOrDefault(installed.Key.Bank,gearHeight)/64f;
                installed.Value.DrawingScale=installed.Value.FindChild("Bone0",true,false) as Node3D;
            }
            ReadOnlyInteger("battle_frames/"+actorId+"/camera_height",world=>world.Battle![slot].Mounted?(int)(scene.GetRigDrawingHeight(actorId)*64):64);
            ReadDependency("battle_frames/"+actorId+"/camera_height","_event_clock");
            Boolean(prefix+"source_mirror",world=>world.Battle![slot].SourceMirror,(world,value)=>world.Battle![slot].SourceMirror=value);
            ReadOnlyInteger("battle_frames/"+actorId+"/frame_extent",world=>world.Battle![slot].Mounted?(int)(scene.GetRigDrawingHeight(actorId)*64)>>1:scene.GetPresentedActorDrawing(actorId) is { } drawing?world.Battle[slot].ScaleFrameBound(drawing.SourceExtent??0):0);
            ReadOnlyInteger("battle_frames/"+actorId+"/frame_height",world=>world.Battle![slot].Mounted?(int)(scene.GetRigDrawingHeight(actorId)*64):scene.GetPresentedActorDrawing(actorId) is { } drawing?world.Battle[slot].ScaleFrameBound(drawing.SourceHeight??0):0);
            ReadDependency("battle_frames/"+actorId+"/frame_extent","_event_clock");ReadDependency("battle_frames/"+actorId+"/frame_height","_event_clock");
        }
        ReadOnlyInteger("battle/attack_target_extent",world=>
        {
            var target=world.Battle![world.Battle.CurrentDrawingRecipient];
            return target.Mounted?(int)(scene.GetRigDrawingHeight(target.ActorId)*64)>>1:scene.GetPresentedActorDrawing(target.ActorId) is { } drawing?target.ScaleFrameBound(drawing.SourceExtent??0):0;
        });
        ReadDependency("battle/attack_target_extent","_event_clock");
        ReadOnlyInteger("battle/attack_origin_extent",world=>
        {
            var origin=world.Battle!.Queue.Actor!;
            return origin.Mounted?(int)(scene.GetRigDrawingHeight(origin.ActorId)*64)>>1:scene.GetPresentedActorDrawing(origin.ActorId) is { } drawing?origin.ScaleFrameBound(drawing.SourceExtent??0):0;
        });
        ReadDependency("battle/attack_origin_extent","_event_clock");
        ReadOnlyInteger("battle/attack_target_height",world=>
        {
            var target=world.Battle![world.Battle.CurrentDrawingRecipient];
            return target.Mounted?(int)(scene.GetRigDrawingHeight(target.ActorId)*64):scene.GetPresentedActorDrawing(target.ActorId) is { } drawing?target.ScaleFrameBound(drawing.SourceHeight??0):0;
        });
        ReadDependency("battle/attack_target_height","_event_clock");
        ReadOnlyInteger("battle/attack_origin_height",world=>
        {
            var origin=world.Battle!.Queue.Actor!;
            return origin.Mounted?(int)(scene.GetRigDrawingHeight(origin.ActorId)*64):scene.GetPresentedActorDrawing(origin.ActorId) is { } drawing?origin.ScaleFrameBound(drawing.SourceHeight??0):0;
        });
        ReadDependency("battle/attack_origin_height","_event_clock");
    }
    private Func<XenoWorld,XenoPresentation> BindBattleReaction(JsonElement command)
    {
        var args=command.GetProperty("args");int animation=args.GetProperty("animation").GetInt32();
        Func<XenoWorld,string> actor;
        if (command.TryGetProperty("args_from",out var operands))
        {
            foreach (var property in operands.EnumerateObject()) if (property.Name!="actor") throw new ArgumentException("Unbound original reaction operand.");
            actor=TextPath(operands.GetProperty("actor"));
        }
        else { string identity=args.GetProperty("actor").GetString()!;actor=_=>identity; }
        var reactions=_battleReactions!;
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt _) =>
        {
            if (!int.TryParse(actor(world),NumberStyles.None,CultureInfo.InvariantCulture,out int slot) || (uint)slot>=11)return Error.DoesNotExist;
            // Retail 800245f4: a mounted body's sprite has no default bank;
            // this sprite-animation request clears its cursor and returns.
            // Its mecha controller receives the separate rig-action requests.
            if(world.Battle![slot].Mounted)return Error.Ok;
            if(reactions[slot,0,animation,world.Battle.Queue.Actor!.Slot] is not { } request)return Error.DoesNotExist;
            request(world);return Error.Ok;
        });
        return _=>prepared;
    }

}
