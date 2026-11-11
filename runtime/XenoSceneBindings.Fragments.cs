using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    /// <summary>
    /// model.fragments: a battle model task's primitives fly apart (effect op f9 1d, battle module 801fc4c4; the converter
    /// derives every value in asset_pipeline/model_fragments.py). The burst is prepared at installation; only the random
    /// seed is read when it runs (args_from seed).
    /// </summary>
    private Func<XenoWorld,XenoPresentation> BindModelFragments(JsonElement command)
    {
        var args=command.GetProperty("args");var scene=_scene;string actor=args.GetProperty("actor").GetString()!;
        foreach(var property in args.EnumerateObject())
            if(property.Name is not ("actor" or "surfaces" or "centres" or "directions" or "unit" or "angle_scale" or "gravity" or "lifetime" or "speeds" or "spins"))throw new ArgumentException("Unbound model fragment argument: "+property.Name);
        if(!command.TryGetProperty("args_from",out var operands) || !operands.TryGetProperty("seed",out var seedPath))throw new ArgumentException("Model fragments need a live random seed.");
        foreach(var property in operands.EnumerateObject())if(property.Name!="seed")throw new ArgumentException("Unbound model fragment operand: "+property.Name);
        if(command.TryGetProperty("await",out var awaited) && awaited.GetBoolean())throw new ArgumentException("Model fragments run on their own lifetime, not an awaited receipt.");
        static Vector3I Integers(JsonElement value)=>value.GetArrayLength()==3?new(value[0].GetInt32(),value[1].GetInt32(),value[2].GetInt32()):throw new ArgumentException("A fragment vector needs three values.");
        static Vector3 Numbers(JsonElement value)=>value.GetArrayLength()==3?new(value[0].GetSingle(),value[1].GetSingle(),value[2].GetSingle()):throw new ArgumentException("A fragment scale needs three values.");
        static int[] List(JsonElement value){var items=new int[value.GetArrayLength()];int index=0;foreach(var item in value.EnumerateArray())items[index++]=item.GetInt32();return items;}
        var surfaces=new int[args.GetProperty("surfaces").GetArrayLength()][];int surface=0;
        foreach(var item in args.GetProperty("surfaces").EnumerateArray())surfaces[surface++]=List(item);
        var centres=new Vector3I[args.GetProperty("centres").GetArrayLength()];int next=0;
        foreach(var item in args.GetProperty("centres").EnumerateArray())centres[next++]=Integers(item);
        var directions=new Vector3I[args.GetProperty("directions").GetArrayLength()];next=0;
        foreach(var item in args.GetProperty("directions").EnumerateArray())directions[next++]=Integers(item);
        var burst=new ModelFragmentBurst{Surfaces=surfaces,Centres=centres,Directions=directions,Unit=Numbers(args.GetProperty("unit")),AngleScale=Numbers(args.GetProperty("angle_scale")),
            Gravity=args.GetProperty("gravity").GetInt32(),Lifetime=args.GetProperty("lifetime").GetInt32(),Speeds=List(args.GetProperty("speeds")),Spins=List(args.GetProperty("spins"))};
        if(!burst.IsValid)throw new ArgumentException("Invalid installed model fragments.");
        if(!scene.Actors.ContainsKey(actor))throw new ArgumentException("Model fragments name no installed actor.");
        var seed=NumberPath(seedPath);
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt _)=>scene.ReleaseModelFragments(actor,burst,(int)seed(world)));return _=>prepared;
    }
}
