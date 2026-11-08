using System;
using System.Globalization;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private bool _nativeBattleDrawing;
    private Action<XenoWorld>?[,,]? _battleReactions;
    private void RegisterBattleDrawingState(JsonElement program,XenoWorld? campaign)
    {
        if (!program.GetProperty("source").TryGetProperty("native_combat",out var native) || !native.GetBoolean()) return;
        _nativeBattleDrawing=true;_battleReactions=new Action<XenoWorld>?[11,32,11];
        if (program.TryGetProperty("battle_reactions",out var reactions)) foreach (var reaction in reactions.EnumerateArray())
        {
            int actor=reaction.GetProperty("actor").GetInt32(),animation=reaction.GetProperty("animation").GetInt32(),origin=reaction.TryGetProperty("origin",out var sourceOrigin)?sourceOrigin.GetInt32():0;
            if (reaction.TryGetProperty("character",out var profile) && profile.GetInt32()>=0)
            {
                // A slot is an address into the active roster, never a second character record.
                int character=profile.GetInt32();
                if (actor>=3) throw new ArgumentException("An enemy reaction cannot select a party profile.");
                if (campaign==null || actor>=campaign.Roster.Active.Count || campaign.Roster.Active[actor].Id!=character) continue;
            }
            if ((uint)actor>=11 || (uint)animation>=32 || origin is <-1 or >10) throw new ArgumentException("Invalid native battle reaction binding.");
            using var instruction=JsonDocument.Parse("{\"op\":\"add\",\"path\":"+reaction.GetProperty("request").GetRawText()+",\"value\":1}");
            var request=BindEffect(instruction.RootElement);
            using var replacement=JsonDocument.Parse("{\"op\":\"add\",\"path\":[\"battle_effects\",\"_pool\",\"reaction."+actor.ToString(CultureInfo.InvariantCulture)+"\",\"generation\"],\"value\":1}");
            var replace=BindEffect(replacement.RootElement);
            Action<XenoWorld> invoke=world=> { replace(world);request(world); };
            for (int selected=origin<0?0:origin;selected<(origin<0?11:origin+1);selected++)
            {
                if (_battleReactions[actor,animation,selected]!=null) throw new ArgumentException("Duplicate native battle reaction.");
                _battleReactions[actor,animation,selected]=invoke;
            }
        }
        var scene=_scene;var movement=Field.Effects;
        for (int index=0;index<3;index++)
        {
            int axis=index;Number("battle/movement_goal/"+"xyz"[axis],_=>movement.Destination[axis],(_,value)=>{ var point=movement.Destination;point[axis]=(float)value;movement.Destination=point; });
        }
        Record("battle/movement_goal",_=>movement.Destination,(_,value)=>movement.Destination=value,static value=>new System.Numerics.Vector3(value.GetProperty("x").GetSingle(),value.GetProperty("y").GetSingle(),value.GetProperty("z").GetSingle()),"battle/movement_goal/x","battle/movement_goal/y","battle/movement_goal/z");
        Integer("battle/display/requested",static world=>world.Battle!.Displays.Requested,static (world,value)=>world.Battle!.Displays.Requested=value);
        ReadOnlyInteger("battle/action_defeated_mask",static world=>world.Battle!.Queue.Playback.Current.DefeatedMask);
        ReadOnlyInteger("battle/action_camera_mask",static world=>world.Battle!.Queue.Playback.Current.TargetMask);
        ReadOnlyInteger("battle/attack_camera_actors",static world=>1<<world.Battle!.Queue.Playback.Current.Target);
        ReadOnlyInteger("battle/attack_origin_camera_actors",static world=>1<<world.Battle!.Queue.Actor!.Slot);
        ReadOnlyText("battle/attack_origin_actor",static world=>world.Battle!.Queue.Actor!.ActorId);
        ReadOnlyText("battle/attack_target_actor",static world=>world.Battle![world.Battle.Queue.Playback.Current.Target].ActorId);
        foreach (var entry in program.GetProperty("world").GetProperty("battle_drawing").EnumerateArray())
        {
            int slot=entry.GetInt32();if ((uint)slot>=11) throw new ArgumentException("Invalid battle drawing slot.");
            string actorId=slot.ToString(CultureInfo.InvariantCulture),prefix="battle_slots/"+actorId+"/";
            if (!scene.Actors.ContainsKey(actorId)) throw new ArgumentException("The battle drawing has no installed actor.");
            Integer(prefix+"source_scale",world=>world.Battle![slot].SourceScale,(world,value)=>world.Battle![slot].SourceScale=checked((int)value));
            Boolean(prefix+"source_mirror",world=>world.Battle![slot].SourceMirror,(world,value)=>world.Battle![slot].SourceMirror=value);
            ReadOnlyInteger("battle_frames/"+actorId+"/frame_extent",world=>scene.GetPresentedActorDrawing(actorId) is { } drawing?world.Battle![slot].ScaleFrameBound(drawing.SourceExtent??0):0);
            ReadOnlyInteger("battle_frames/"+actorId+"/frame_height",world=>scene.GetPresentedActorDrawing(actorId) is { } drawing?world.Battle![slot].ScaleFrameBound(drawing.SourceHeight??0):0);
            ReadDependency("battle_frames/"+actorId+"/frame_extent","_event_clock");ReadDependency("battle_frames/"+actorId+"/frame_height","_event_clock");
        }
        ReadOnlyInteger("battle/attack_target_extent",world=>
        {
            var target=world.Battle![world.Battle.Queue.Playback.Current.Target];
            return scene.GetPresentedActorDrawing(target.ActorId) is { } drawing?target.ScaleFrameBound(drawing.SourceExtent??0):0;
        });
        ReadDependency("battle/attack_target_extent","_event_clock");
        ReadOnlyInteger("battle/attack_origin_extent",world=>
        {
            var origin=world.Battle!.Queue.Actor!;
            return scene.GetPresentedActorDrawing(origin.ActorId) is { } drawing?origin.ScaleFrameBound(drawing.SourceExtent??0):0;
        });
        ReadDependency("battle/attack_origin_extent","_event_clock");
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
            if (!int.TryParse(actor(world),NumberStyles.None,CultureInfo.InvariantCulture,out int slot) || (uint)slot>=11 || reactions[slot,animation,world.Battle!.Queue.Actor!.Slot] is not { } request) return Error.DoesNotExist;
            request(world);return Error.Ok;
        });
        return _=>prepared;
    }

}
