using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public partial class FieldView
{
    private void PrepareRigAssets(JsonElement program)
    {
        var batches=new List<JsonElement>();
        foreach (var flow in program.GetProperty("catalog").EnumerateArray())
        {
            if (flow.TryGetProperty("enter_commands",out var entry)) batches.Add(entry);
            if (flow.TryGetProperty("end_commands",out var end)) batches.Add(end);
            foreach (var node in flow.GetProperty("nodes").EnumerateObject())
            foreach (var edge in node.Value.GetProperty("transitions").EnumerateArray())
                if (edge.TryGetProperty("commands",out var commands)) batches.Add(commands);
        }
        foreach (var batch in batches) foreach (var command in batch.EnumerateArray())
        {
            if (command.GetProperty("type").GetString()!="actor.rig") continue;
            var args=command.GetProperty("args"); string actor=args.GetProperty("actor").GetString()!;
            var source=args.GetProperty("asset"); string id=source.ValueKind==JsonValueKind.String?source.GetString()!:source.GetInt32().ToString(CultureInfo.InvariantCulture);
            if (Field.RigBanks.ContainsKey((actor,id))) continue;
            var asset=_assets.RigContent(id)??throw new ArgumentException("Missing installed rig: "+id);
            var loaded=Field.PrepareRigBank(actor,id,asset.Scene,asset.Plans);
            if (loaded!=Error.Ok)
            {
                if (asset.Scene.GetParent()==null) asset.Scene.Free();
                throw new ArgumentException("Cannot install rig "+id+": "+loaded);
            }
        }
    }

    private XenoPresentation BindRig(JsonElement command)
    {
        string type=command.GetProperty("type").GetString()!; var args=command.GetProperty("args"); string actor=args.GetProperty("actor").GetString()!;
        foreach (var property in args.EnumerateObject())
            if (!(property.Name=="actor" || property.Name==(type=="actor.rig"?"asset":"animation"))) throw new ArgumentException("Unbound installed rig argument: "+property.Name);
        if (command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A rig program must identify an installed animation resource.");
        var scene=Field; bool show=type=="actor.rig",awaited=!show && command.TryGetProperty("await",out var wait) && wait.GetBoolean();
        RigCompletion? completed=awaited?(in PresentationReceipt receipt,RigAnimationEnd _)=>ScriptEvents?.Complete(receipt):null;
        if (show)
        {
            var source=args.GetProperty("asset"); string id=source.ValueKind==JsonValueKind.String?source.GetString()!:source.GetInt32().ToString(CultureInfo.InvariantCulture);
            if (!scene.RigBanks.TryGetValue((actor,id),out var bank) || !bank.Programs.TryGetValue("0",out var initial)) throw new ArgumentException("No installed initial rig program for "+actor+":"+id);
            return new((XenoWorld _,in PresentationReceipt receipt)=>
            {
                var selected=scene.ActivateRig(bank); return selected==Error.Ok?scene.PlayRigAnimation(actor,initial):selected;
            });
        }
        var animation=args.GetProperty("animation"); string name=animation.ValueKind==JsonValueKind.String?animation.GetString()!:animation.GetInt32().ToString(CultureInfo.InvariantCulture);
        bool installed=false;
        foreach (var bank in scene.RigBanks) if (bank.Key.Actor==actor && bank.Value.Programs.ContainsKey(name)) { installed=true; break; }
        if (!installed) throw new ArgumentException("No installed rig program for "+actor+":"+name);
        return new((XenoWorld _,in PresentationReceipt receipt)=>
        {
            if (!scene.Rigs.TryGetValue(actor,out var bank) || !bank.Programs.TryGetValue(name,out var request)) return Error.FileMissingDependencies;
            return scene.PlayRigAnimation(actor,request,receipt,completed);
        },OwnsCompletion:awaited);
    }
}
