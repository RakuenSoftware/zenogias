using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindScreenDistortion(JsonElement command)
    {
        string type=command.GetProperty("type").GetString()!; var args=command.GetProperty("args"); var scene=_scene; var field=Field;
        bool bound=command.TryGetProperty("args_from",out var operands),awaited=command.TryGetProperty("await",out var wait) && wait.GetBoolean();
        foreach (var property in args.EnumerateObject())
        {
            bool accepted=type switch { "screen.distortion"=>property.Name is "amplitude" or "frequency" or "speed" or "grid" or "ticks", "screen.distortion_stop"=>property.Name is "ticks" or "release",_=>false };
            if (!accepted) throw new ArgumentException("Unbound screen distortion argument: "+property.Name);
        }
        if (bound) foreach (var property in operands.EnumerateObject())
            if (type=="screen.distortion_wait" || property.Name!="ticks") throw new ArgumentException("Unbound distortion operand: "+property.Name);
        XenoPresentationAction apply;
        if (type=="screen.distortion_wait")
        {
            if (!awaited) throw new ArgumentException("A distortion wait requires an owned receipt.");
            scene.PrepareScreenDistortionWaits(32);
            ScreenDistortionCompletion completed=(in PresentationReceipt receipt)=>field.Events?.Complete(receipt);
            apply=(XenoWorld _,in PresentationReceipt receipt)=>scene.WaitForScreenDistortion(receipt,completed);
        }
        else
        {
            if (awaited) throw new ArgumentException("Screen distortion uses its explicit source wait.");
            Func<XenoWorld,long> ticks=args.TryGetProperty("ticks",out var duration)?IntegerLiteral(duration):static _=>0;
            if (bound && operands.TryGetProperty("ticks",out var path)) ticks=IntegerPath(path);
            if (type=="screen.distortion_stop")
            {
                bool release=args.TryGetProperty("release",out var value) && value.GetBoolean();
                apply=(XenoWorld world,in PresentationReceipt _)=>scene.StopScreenDistortion(checked((int)ticks(world)),release);
            }
            else
            {
                var gridSource=args.GetProperty("grid"); if (gridSource.GetArrayLength()!=2) throw new ArgumentException("A distortion grid needs two dimensions.");
                var grid=new Vector2I(gridSource[0].GetInt32(),gridSource[1].GetInt32());
                var amplitudeSource=args.GetProperty("amplitude"); var frequencySource=args.GetProperty("frequency"); var speedSource=args.GetProperty("speed");
                if (amplitudeSource.GetArrayLength()!=2 || frequencySource.GetArrayLength()!=2 || speedSource.GetArrayLength()!=2) throw new ArgumentException("Distortion parameters need two coordinates.");
                var amplitude=new Vector2(amplitudeSource[0].GetSingle(),amplitudeSource[1].GetSingle()); var frequency=new Vector2(frequencySource[0].GetSingle(),frequencySource[1].GetSingle()); var speed=new Vector2(speedSource[0].GetSingle(),speedSource[1].GetSingle());
                if (!amplitude.IsFinite() || !frequency.IsFinite() || !speed.IsFinite() || scene.PrepareScreenDistortion(grid)!=Error.Ok) throw new ArgumentException("Invalid installed screen distortion.");
                apply=(XenoWorld world,in PresentationReceipt _)=>scene.SetScreenDistortion(grid,amplitude,frequency,speed,checked((int)ticks(world)));
            }
        }
        var prepared=new XenoPresentation(apply,OwnsCompletion:awaited); return _=>prepared;
    }
}
