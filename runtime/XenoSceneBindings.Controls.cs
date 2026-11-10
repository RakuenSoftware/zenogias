using System;
using System.Globalization;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindActorControl(JsonElement command)
    {
        var args=command.GetProperty("args");
        foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "continuous")) throw new ArgumentException("Unbound actor controller argument: "+property.Name);
        if (command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Actor controllers must identify their installed actor.");
        if (command.TryGetProperty("await",out var wait) && wait.GetBoolean()) throw new ArgumentException("Actor control is one source update, not a presentation wait.");
        string actor=args.GetProperty("actor").GetString()!; int index=int.Parse(actor,CultureInfo.InvariantCulture);
        if ((uint)index>=Field.Entities.Length || !_scene.Actors.ContainsKey(actor)) throw new ArgumentException("Missing source actor controller: "+actor);
        if (args.TryGetProperty("continuous",out var continuous)) continuous.GetBoolean();
        var scene=_scene; var field=Field; var body=field.Entities[index]; var walkLayers=WalkLayers; scene.EventControlledInput=true;
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt __)=>
        {
            if (scene.PlayerId!=actor)
            {
                body.FollowPlayer=true;
                for(int slot=1;slot<world.PartyCount;slot++)if(body.PartyIdentity==world.PartyIdentity(slot)){body.FollowSpacing=slot*10;break;}
                return Error.Ok;
            }
            // 8009f694: the controlled body's update marks the frame as the player's (800adb68) unless a dialogue
            // window is open or 800b2176 is set; the menu button is only read on such a frame (80078a84).
            // The same test decides whether the pad moves the body at all (8009f9a8 stores "no direction"): the word
            // 800b2176 is -1 after 15, fe 54 and every field change and 0 after 14, fe 53 and field entry.
            // 80084b88: the move just made selects the walkmesh layer the body stands on next (XenoWalkLayers).
            walkLayers?.Select(scene,actor,scene.PlayerJump.Active || (body.Flags0&0x1800)!=0);
            field.ControlledEntity=index;field.PlayerControlTick=MainMenuState.OwnsFrame(scene.Dialogues.Count!=0,!field.EncountersEnabled);
            int buttons=field.Input.Buttons;
            bool blocked=field.MenuOpen || (body.Flags4&0x38)!=0 || !field.EncountersEnabled;
            var axis=blocked?Vector2.Zero:new Vector2(((buttons>>13)&1)-((buttons>>15)&1),((buttons>>14)&1)-((buttons>>12)&1));
            bool running=!blocked && (buttons&0x40)!=0;
            // fe d9: 8009f950 reads the d-pad heading from the table turned by half a turn.
            if (field.ControlsReversed!=0) axis=-axis;
            bool jump=!blocked && (field.Input.Pressed&0x80)!=0;
            // fe ae: while enabled the pad controller (8009f848) launches instead of jumping.
            if (field.Launch.Enabled!=0) return Launch(scene,field,actor,axis,jump,running);
            field.Launch.Flight=null;
            return scene.SetActorControlInput(actor,axis,jump,running?2:1,running?"run":null);
        });
        return _=>prepared;
    }

    /// <summary>The fe ae pad controller (8009f848..8009f90c) and the launch it starts. A press of 0x80 with the counter
    /// at zero, no menu request (800adb64) and a surface that does not block the body's class (80081f5c) sets flags0
    /// 0x800 and entity+e8 = 0xff, so the launch animation restarts even in mid-air (no flags0 0x1800 test), and loads
    /// the counter with the register's frames; the counter then drops by one every frame. The mover (80083034) leaves
    /// the forward speed to the animation's a0/a5 and keeps it only while a direction is held (80082f70 clears the
    /// sprite velocity otherwise). A restarted animation clears the velocity (80023658), so a mid-air launch falls under
    /// the launch gravity through its takeoff frames before the animation's a1 sets the upward velocity again.</summary>
    private static Error Launch(FieldScene scene,XenoFieldState field,string actor,Vector2 axis,bool pressed,bool running)
    {
        var launch=field.Launch; ref var jump=ref scene.PlayerJump; var body=scene.Actors[actor];
        if (launch.Flight is { } inFlight)
        {
            if (!jump.Active || jump.Animation!=inFlight.Animation) launch.Flight=null;
            else if (launch.Restarted && jump.Elapsed>=inFlight.TakeoffTicks)
            {
                jump=new() { Active=true, Origin=body.Position.Y, Animation=inFlight.Animation, Hz=inFlight.Hz, VelocityPerTick=inFlight.VelocityPerTick, GravityPerTick=inFlight.GravityPerTick };
                launch.Restarted=false;
            }
        }
        if (pressed && launch.Counter==0 && scene.WalkLayer is { } layer && (uint)scene.PlayerTriangle<(uint)layer.Triangles.Length)
        {
            int movementClass=scene.ActorPhysics.GetValueOrDefault(actor)?.MovementClass ?? scene.MovementClasses.Player;
            if ((layer.Triangles[scene.PlayerTriangle].JumpBlockedClasses&(movementClass>>1))==0)
            {
                string animation="animation."+launch.Animation.ToString(CultureInfo.InvariantCulture);
                var flight=CharacterLaunches.Find(scene.CharacterDefinitions[actor],animation);
                if (flight==null) return Error.Unavailable;
                bool airborne=jump.Active;
                jump=new() { Active=true, Origin=body.Position.Y, Animation=animation, Hz=flight.Hz, TakeoffTicks=airborne?0:flight.TakeoffTicks,
                    VelocityPerTick=airborne?0:flight.VelocityPerTick, GravityPerTick=flight.GravityPerTick };
                scene.ActorForcedAnimations[actor]=animation; scene.AnimationStates.Remove(actor);
                launch.Flight=flight; launch.Elapsed=0; launch.Restarted=airborne; launch.Counter=unchecked((short)launch.Ticks);
            }
        }
        if (launch.Counter!=0) launch.Counter--;
        float speed=launch.Flight is { } current ? current.Speed(launch.Elapsed++) : running?2:1;
        return scene.SetActorControlInput(actor,axis,false,speed,launch.Flight==null && running?"run":null);
    }
}
