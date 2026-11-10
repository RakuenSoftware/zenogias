using System;
using System.Globalization;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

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
        var scene=_scene; var field=Field; var body=field.Entities[index]; scene.EventControlledInput=true;
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt __)=>
        {
            if (scene.PlayerId!=actor)
            {
                body.FollowPlayer=true;
                for(int slot=1;slot<world.Roster.Active.Count;slot++)if(body.Character==world.Roster.Active[slot]){body.FollowSpacing=slot*10;break;}
                return Error.Ok;
            }
            // 8009f694: the controlled body's update marks the frame as the player's (800adb68) unless a dialogue
            // window is open or 800b2176 is set; the menu button is only read on such a frame (80078a84).
            // The same test decides whether the pad moves the body at all (8009f9a8 stores "no direction"): the word
            // 800b2176 is -1 after 15, fe 54 and every field change and 0 after 14, fe 53 and field entry.
            field.ControlledEntity=index;field.PlayerControlTick=MainMenuState.OwnsFrame(scene.Dialogues.Count!=0,!field.EncountersEnabled);
            int buttons=field.Input.Buttons;
            bool blocked=field.MenuOpen || (body.Flags4&0x38)!=0 || !field.EncountersEnabled;
            var axis=blocked?Vector2.Zero:new Vector2(((buttons>>13)&1)-((buttons>>15)&1),((buttons>>14)&1)-((buttons>>12)&1));
            bool running=!blocked && (buttons&0x40)!=0;
            // fe 39: 8007b614 multiplies the pad-walk speed by the 12-bit scale 800b218c. A zero
            // scale stops the body and a negative one walks it backwards.
            float scale=field.PlayerSpeedScale/4096f;
            if (scale==0) { axis=Vector2.Zero; scale=1; } else if (scale<0) { axis=-axis; scale=-scale; }
            return scene.SetActorControlInput(actor,axis,!blocked && (field.Input.Pressed&0x80)!=0,(running?2:1)*scale,running?"run":null);
        });
        return _=>prepared;
    }
}
