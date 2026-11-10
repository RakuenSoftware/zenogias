using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindPartyTravel(JsonElement command)
    {
        var args=command.GetProperty("args"); int slot=args.GetProperty("slot").GetInt32();
        if(command.GetProperty("type").GetString()=="party.face")
        {
            foreach(var property in args.EnumerateObject())if(property.Name is not ("slot" or "actor" or "away"))throw new ArgumentException("Unbound party-facing argument: "+property.Name);
            if((uint)slot>=3)throw new ArgumentException("Invalid party-facing slot.");
            string actor=args.GetProperty("actor").GetString()!;bool away=args.GetProperty("away").GetBoolean();var facingScene=_scene;
            var facingActors=_partyActors??throw new ArgumentException("Party facing needs the character actor index.");
            for(int index=0;index<Field.Entities.Length;index++)
                if(facingScene.PrepareActorAim(index.ToString(System.Globalization.CultureInfo.InvariantCulture))!=Error.Ok)throw new ArgumentException("A party-facing body is missing.");
            var facingPresentation=new XenoPresentation((XenoWorld world,in PresentationReceipt __)=>slot<world.Roster.Active.Count && facingActors.TryGetValue(world.Roster.Active[slot].Id,out var target)?facingScene.AimActor(actor,new(ActorAimKind.Actor,default,target),new(null,1,0,0,0,away)):Error.Ok);
            return _=>facingPresentation;
        }
        if ((uint)slot>=3 || !command.TryGetProperty("await",out var wait) || !wait.GetBoolean()) throw new ArgumentException("Party travel needs a valid slot and an owned completion.");
        foreach (var property in args.EnumerateObject()) if (property.Name is not ("slot" or "gather" or "x" or "z" or "angle" or "coordinate_scale")) throw new ArgumentException("Unbound party travel argument: "+property.Name);
        bool gather=args.TryGetProperty("gather",out var value) && value.GetBoolean();
        Func<XenoWorld,double>? x=args.TryGetProperty("x",out value)?NumberLiteral(value):null,z=args.TryGetProperty("z",out value)?NumberLiteral(value):null;
        Func<XenoWorld,long> angle=args.TryGetProperty("angle",out value)?IntegerLiteral(value):static _=>255;
        double scale=args.TryGetProperty("coordinate_scale",out value)?value.GetDouble():1;
        if (!double.IsFinite(scale)) throw new ArgumentException("Party travel has an invalid coordinate scale.");
        if (command.TryGetProperty("args_from",out var operands)) foreach (var property in operands.EnumerateObject())
            switch (property.Name)
            {
                case "x":x=NumberPath(property.Value);break;
                case "z":z=NumberPath(property.Value);break;
                case "angle":angle=IntegerPath(property.Value);break;
                default:throw new ArgumentException("Unbound party travel operand: "+property.Name);
            }
        if (!gather && (x==null || z==null)) throw new ArgumentException("Party formation needs both source coordinates.");
        var actors=_partyActors??throw new ArgumentException("Party travel needs the actual installed character-to-actor index.");
        var scene=_scene; var state=Field;
        foreach (string actor in actors.Values) if (scene.PrepareActorTravel(actor)!=Error.Ok) throw new ArgumentException("A party travel actor is missing.");
        // Character bindings fill this same resource index during source initialization.
        // Reserve every installed source body, including dormant party members.
        for (int index=0;index<state.Entities.Length;index++)
            if (scene.PrepareActorTravel(index.ToString(System.Globalization.CultureInfo.InvariantCulture))!=Error.Ok) throw new ArgumentException("A party source body is missing.");
        ActorTravelCompletion completed=(in PresentationReceipt receipt,ActorTravelEnd _) => state.Events?.Complete(receipt);
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt receipt)=>
        {
            var party=world.Roster.Active;
            if (slot>=party.Count) return state.Events?.Complete(receipt)==true?Error.Ok:Error.InvalidData;
            if (!actors.TryGetValue(party[slot].Id,out string? actor)) return Error.DoesNotExist;
            Vector3 target;
            if (gather)
            {
                if (party.Count==0 || !actors.TryGetValue(party[0].Id,out string? leader) || !scene.Actors.TryGetValue(leader,out var body)) return Error.DoesNotExist;
                target=body.Position;
            }
            else target=new((float)(x!(world)*scale),0,(float)(z!(world)*scale));
            long direction=angle(world);
            if (state.PartyMoveInstant!=0)
            {
                // fe b5: 8009aee0 skips the walk and places the member on its destination's ground
                // (8009e574) before the same arrival facing; the request completes this frame.
                if (!scene.Actors.TryGetValue(actor,out var member)) return Error.DoesNotExist;
                var placed=scene.SetActorPosition(actor,new(target.X,member.Position.Y,target.Z)); if (placed!=Error.Ok) return placed;
                scene.GroundActor(actor);
                if (direction!=255) { var faced=scene.SetActorFacing(actor,(float)(direction*Math.PI/4)); if (faced!=Error.Ok) return faced; }
                member.Visible=!gather;
                return state.Events?.Complete(receipt)==true?Error.Ok:Error.InvalidData;
            }
            return scene.TravelActor(actor,new(target,HasHeight:false,FollowSurface:true,ArrivalFacing:direction==255?null:(float)(direction*Math.PI/4),ShowOnStart:!gather,HideOnArrival:gather),receipt,completed);
        },OwnsCompletion:true);
        return _=>prepared;
    }

    private Func<XenoWorld, XenoPresentation> BindActorTravel(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args");
        string actor = args.GetProperty("actor").GetString()!; var scene = _scene; var field = Field;
        bool bound = command.TryGetProperty("args_from", out var operands);
        foreach (var property in args.EnumerateObject())
        {
            if (property.Name == "actor") continue;
            bool accepted = type switch
            {
                "actor.move" => property.Name is "destination" or "speed" or "ticks" or "ground_layer" or "max_ticks" or "follow_surface" or "has_height",
                "actor.jump" => property.Name is "destination" or "speed" or "ticks" or "ground_layer" or "max_ticks" or "gravity",
                "actor.follow" => property.Name is "target" or "ticks",
                "actor.walk_heading" => property.Name is "radians" or "ticks" or "angle_scale" or "heading_offset", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        if (bound) foreach (var property in operands.EnumerateObject())
        {
            bool accepted = type switch
            {
                "actor.move" => property.Name is "destination" or "speed" or "ticks" or "ground_layer" or "max_ticks",
                "actor.jump" => property.Name is "destination" or "speed" or "ticks" or "ground_layer" or "max_ticks" or "gravity",
                "actor.follow" => property.Name == "ticks",
                "actor.walk_heading" => property.Name is "radians" or "ticks" or "angle_scale" or "heading_offset", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
        }
        if (type == "actor.stop") { var stop = new XenoPresentation((XenoWorld _, in PresentationReceipt _) => scene.StopActor(actor)); return _ => stop; }
        if (scene.PrepareActorTravel(actor) != Error.Ok) throw new ArgumentException("Missing installed travel actor: " + actor);
        bool awaited = command.TryGetProperty("await", out var wait) && wait.GetBoolean();
        ActorTravelCompletion? completed = awaited ? (in PresentationReceipt receipt, ActorTravelEnd _) => field.Events?.Complete(receipt) : null;
        Func<XenoWorld, long>? ticks = args.TryGetProperty("ticks", out var duration) ? IntegerLiteral(duration) : null;
        if (bound && operands.TryGetProperty("ticks", out var durationPath)) ticks = IntegerPath(durationPath);
        XenoPresentationAction apply;
        if (type == "actor.follow")
        {
            string target = args.GetProperty("target").GetString()!;
            if (!scene.Actors.ContainsKey(target)) throw new ArgumentException("Missing installed follow target: " + target);
            apply = (XenoWorld world, in PresentationReceipt receipt) => scene.FollowActor(actor, target, ticks == null ? -1 : checked((int)ticks(world)), receipt, completed);
        }
        else if (type == "actor.walk_heading")
        {
            Func<XenoWorld, double>? radians = args.TryGetProperty("radians", out var angle) ? NumberLiteral(angle) : null;
            Func<XenoWorld, double> scale = args.TryGetProperty("angle_scale", out var factor) ? NumberLiteral(factor) : static _ => 1,
                offset = args.TryGetProperty("heading_offset", out var adjustment) ? NumberLiteral(adjustment) : static _ => 0;
            if (bound && operands.TryGetProperty("radians", out var path)) radians = NumberPath(path);
            if (bound && operands.TryGetProperty("angle_scale", out path)) scale = NumberPath(path);
            if (bound && operands.TryGetProperty("heading_offset", out path)) offset = NumberPath(path);
            if (radians == null || ticks == null) throw new ArgumentException("A heading walk needs an angle and duration.");
            apply = (XenoWorld world, in PresentationReceipt receipt) => scene.WalkActorHeading(actor, (float)(radians(world) * scale(world) + offset(world)), checked((int)ticks(world)), receipt, completed);
        }
        else
        {
            Func<XenoWorld, double>? x = null, z = null; Func<XenoWorld, double> y = static _ => 0; bool hasHeight = false;
            if (args.TryGetProperty("destination", out var destination))
            {
                foreach (var property in destination.EnumerateObject()) if (property.Name is not ("x" or "y" or "z")) throw new ArgumentException("Unbound travel destination component: " + property.Name);
                x = NumberLiteral(destination.GetProperty("x")); z = NumberLiteral(destination.GetProperty("z"));
                if (destination.TryGetProperty("y", out var height)) { y = NumberLiteral(height); hasHeight = true; }
            }
            if (bound && operands.TryGetProperty("destination", out var destinationPath))
            {
                x = NumberPath(destinationPath, component: "x"); z = NumberPath(destinationPath, component: "z");
                hasHeight = args.TryGetProperty("has_height",out var heightFlag)?heightFlag.GetBoolean():type == "actor.jump" || destinationPath[destinationPath.GetArrayLength() - 1].GetString() == "position";
                if (hasHeight) y = NumberPath(destinationPath, component: "y");
            }
            if(args.TryGetProperty("has_height",out var authoredHeight))hasHeight=authoredHeight.GetBoolean();
            if (x == null || z == null) throw new ArgumentException("A travel command needs a bound destination.");
            Func<XenoWorld, double>? speed = args.TryGetProperty("speed", out var value) ? NumberLiteral(value) : null,
                gravity = args.TryGetProperty("gravity", out value) ? NumberLiteral(value) : null;
            Func<XenoWorld, long>? layer = args.TryGetProperty("ground_layer", out value) ? IntegerLiteral(value) : null,
                maximum = args.TryGetProperty("max_ticks", out value) ? IntegerLiteral(value) : null;
            if (bound && operands.TryGetProperty("speed", out var path)) speed = NumberPath(path);
            if (bound && operands.TryGetProperty("gravity", out path)) gravity = NumberPath(path);
            if (bound && operands.TryGetProperty("ground_layer", out path)) layer = IntegerPath(path);
            if (bound && operands.TryGetProperty("max_ticks", out path)) maximum = IntegerPath(path);
            bool? surface = args.TryGetProperty("follow_surface", out var flag) ? flag.GetBoolean() : null; bool jump = type == "actor.jump";
            apply = (XenoWorld world, in PresentationReceipt receipt) => scene.TravelActor(actor,
                new(new((float)x(world), (float)y(world), (float)z(world)), hasHeight,
                    speed == null ? null : (float)speed(world), ticks == null ? null : checked((int)ticks(world)),
                    layer == null ? null : checked((int)layer(world)), maximum == null ? null : checked((int)maximum(world)),
                    surface, jump, gravity?.Invoke(world)), receipt, completed);
        }
        var prepared = new XenoPresentation(apply, OwnsCompletion: awaited); return _ => prepared;
    }
}
