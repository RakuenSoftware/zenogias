using System;
using System.Globalization;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    /// <summary>Registers of the pad controller, the surface push and the follow camera's height, reset with the field.</summary>
    private void RegisterPlayerControlState()
    {
        var scene=_scene; var field=Field;
        // 800b21cd is zero on field entry: the follow target keeps its height while the camera layer stops it.
        if (!_battlePresentation) scene.CameraFollowHeightHold=true;
        Integer("presentation/surface_push/scale",_=>field.SurfacePushScale,(_,value)=>
        {
            field.SurfacePushScale=unchecked((short)value); scene.SurfacePushScale=field.SurfacePushScale/4096f;
        });
        Integer("presentation/surface_push/heading",_=>field.SurfacePushHeading,(_,value)=>
        {
            field.SurfacePushHeading=unchecked((ushort)value); scene.SurfacePushHeading=(field.SurfacePushHeading&0xfff)*Mathf.Tau/4096;
        });
        Integer("input/reversed",_=>field.ControlsReversed,(_,value)=>field.ControlsReversed=value is >=0 and <=255?(int)value:throw new ArgumentOutOfRangeException(nameof(value),"The reversed-controls register is one byte."));
        // fe ae (80096af4): the launch registers, read by the pad controller of actor.update.
        Integer("input/boost/enabled",_=>field.Launch.Enabled,(_,value)=>field.Launch.Enabled=unchecked((short)value));
        Integer("input/boost/animation",_=>field.Launch.Animation,(_,value)=>field.Launch.Animation=unchecked((ushort)value));
        Integer("input/boost/ticks",_=>field.Launch.Ticks,(_,value)=>field.Launch.Ticks=unchecked((ushort)value));
        Integer("input/boost/counter",_=>field.Launch.Counter,(_,value)=>field.Launch.Counter=unchecked((short)value));
        Integer("presentation/camera/follow/track_height",_=>field.Camera.TrackHeight,(_,value)=>
        {
            field.Camera.TrackHeight=value is >=0 and <=255?(int)value:throw new ArgumentOutOfRangeException(nameof(value),"The follow-height register is one byte.");
            scene.CameraFollowHeightHold=field.Camera.TrackHeight==0;
        });
    }

    /// <summary>fe b6 (80087e98): the selected actor becomes the pad-controlled body and the camera's followed actor.
    /// Every actor loses flags0 0x01004000 (controlled, following); the new body gains 0x4000.</summary>
    private Func<XenoWorld,XenoPresentation> BindControlTransfer(JsonElement command)
    {
        var args=command.GetProperty("args");
        foreach (var property in args.EnumerateObject()) if (property.Name!="actor") throw new ArgumentException("Unbound control transfer argument: "+property.Name);
        if (command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A control transfer must identify its installed actor.");
        if (command.TryGetProperty("await",out var wait) && wait.GetBoolean()) throw new ArgumentException("A control transfer is immediate.");
        string actor=args.GetProperty("actor").GetString()!; int index=int.Parse(actor,NumberStyles.None,CultureInfo.InvariantCulture);
        if ((uint)index>=Field.Entities.Length || !_scene.Actors.ContainsKey(actor)) throw new ArgumentException("Missing controlled actor: "+actor);
        var scene=_scene; var entities=Field.Entities; var body=entities[index];
        if (scene.PrepareActorMovement(actor)!=Error.Ok) throw new ArgumentException("Missing controlled actor: "+actor);
        var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>
        {
            foreach (var entity in entities) entity.Flags0&=~0x01004000u;
            body.Flags0|=0x4000u;
            int layer=scene.ActorWalkmeshes.GetValueOrDefault(actor);
            if ((uint)layer>=scene.WalkmeshLayers.Length) return Error.InvalidData;
            scene.CameraFollowId="";
            return scene.AttachPlayer(actor,scene.WalkmeshLayers[layer],layer,requireSurface:false);
        });
        return _=>prepared;
    }
}
