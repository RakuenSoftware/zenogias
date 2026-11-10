using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    /// <summary>
    /// Battle drawing ribbons (sprite opcode EC 01, 800b572c): the installed command names the owner, its drawing
    /// anchors, the spline weights and the captured texture; the width byte (0 draws 4 pixels wide, 800b57a8) and
    /// the front/back bytes are the drawing's live shared bytes, read when the command runs.
    /// </summary>
    private Func<XenoWorld,XenoPresentation> BindSpriteRibbon(JsonElement command)
    {
        string type=command.GetProperty("type").GetString()!;var args=command.GetProperty("args");var scene=_scene;
        string id=args.GetProperty("id").GetString()!;
        JsonElement operands=command.TryGetProperty("args_from",out var bound)?bound:default;
        if(type=="sprite.ribbon.clear")
        {
            foreach(var property in args.EnumerateObject())if(property.Name!="id")throw new ArgumentException("Unbound ribbon release argument: "+property.Name);
            var cleared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>scene.ClearSpriteRibbon(id));return _=>cleared;
        }
        if(type=="sprite.ribbon.layer")
        {
            foreach(var property in args.EnumerateObject())if(property.Name is not ("id" or "layer" or "behind"))throw new ArgumentException("Unbound ribbon layer argument: "+property.Name);
            int layer=args.GetProperty("layer").GetInt32();
            Func<XenoWorld,bool> behind;
            if(args.TryGetProperty("behind",out var literal)){bool value=literal.GetBoolean();behind=_=>value;}
            else if(operands.ValueKind==JsonValueKind.Object && operands.TryGetProperty("behind",out var path)){var read=IntegerPath(path);behind=world=>read(world)!=0;}
            else throw new ArgumentException("A ribbon layer needs its flag.");
            var flagged=new XenoPresentation((XenoWorld world,in PresentationReceipt __)=>{var result=scene.SetSpriteRibbonLayer(id,layer,behind(world));return result==Error.DoesNotExist?Error.Ok:result;});return _=>flagged;
        }
        foreach(var property in args.EnumerateObject())
            if(property.Name is not ("id" or "actor" or "anchors" or "samples" or "reference_height" or "texture" or "columns" or "row_span" or "color" or "blend" or "snapped" or "follow" or "quantum" or "segments_per_layer" or "layer_depth"))throw new ArgumentException("Unbound ribbon argument: "+property.Name);
        if(operands.ValueKind!=JsonValueKind.Object)throw new ArgumentException("A ribbon reads its width and layer bytes.");
        int layerCount=0;
        foreach(var property in operands.EnumerateObject())
        {
            if(property.Name=="width_byte")continue;
            if(!property.Name.StartsWith("layer_",StringComparison.Ordinal) || !int.TryParse(property.Name.AsSpan(6),out int number) || number<0)throw new ArgumentException("Unbound ribbon operand: "+property.Name);
            layerCount=Math.Max(layerCount,number+1);
        }
        string actor=args.GetProperty("actor").GetString()!;
        var anchors=new int[args.GetProperty("anchors").GetArrayLength()];int index=0;foreach(var value in args.GetProperty("anchors").EnumerateArray())anchors[index++]=value.GetInt32();
        var samples=new float[args.GetProperty("samples").GetArrayLength()];index=0;foreach(var value in args.GetProperty("samples").EnumerateArray())samples[index++]=value.GetSingle();
        var texture=args.GetProperty("texture");int width=texture.GetProperty("width").GetInt32(),height=texture.GetProperty("height").GetInt32();
        var rgba=Convert.FromHexString(texture.GetProperty("rgba").GetString()!);
        if(width<1 || height<1 || rgba.Length!=width*height*4)throw new ArgumentException("Invalid ribbon texture.");
        var image=Image.CreateFromData(width,height,false,Image.Format.Rgba8,rgba);
        var color=args.GetProperty("color");if(color.GetArrayLength()!=4)throw new ArgumentException("Invalid ribbon color.");
        var tint=new Color(color[0].GetSingle(),color[1].GetSingle(),color[2].GetSingle(),color[3].GetSingle());
        var widthByte=IntegerPath(operands.GetProperty("width_byte"));
        var layers=new Func<XenoWorld,long>[layerCount];
        for(index=0;index<layerCount;index++)layers[index]=IntegerPath(operands.GetProperty("layer_"+index));
        float referenceHeight=args.GetProperty("reference_height").GetSingle(),rowSpan=args.GetProperty("row_span").GetSingle(),follow=args.GetProperty("follow").GetSingle(),quantum=args.GetProperty("quantum").GetSingle(),layerDepth=args.GetProperty("layer_depth").GetSingle();
        int columns=args.GetProperty("columns").GetInt32(),snapped=args.GetProperty("snapped").GetInt32(),segmentsPerLayer=args.GetProperty("segments_per_layer").GetInt32();
        string blend=args.GetProperty("blend").GetString()!;
        var probe=new SpriteRibbonSpec{Anchors=anchors,Samples=samples,Width=4,ReferenceHeight=referenceHeight,Texture=image,Columns=columns,RowSpan=rowSpan,Color=tint,Blend=blend,Snapped=snapped,Follow=follow,Quantum=quantum,SegmentsPerLayer=segmentsPerLayer,Behind=new bool[layers.Length],LayerDepth=layerDepth};
        if(!probe.IsValid())throw new ArgumentException("Invalid installed ribbon.");
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt __)=>
        {
            long thickness=widthByte(world)&255;var behind=new bool[layers.Length];
            for(int layer=0;layer<layers.Length;layer++)behind[layer]=(layers[layer](world)&255)!=0;
            var spec=new SpriteRibbonSpec{Anchors=anchors,Samples=samples,Width=thickness==0?4:thickness,ReferenceHeight=referenceHeight,Texture=image,Columns=columns,RowSpan=rowSpan,Color=tint,Blend=blend,Snapped=snapped,Follow=follow,Quantum=quantum,SegmentsPerLayer=segmentsPerLayer,Behind=behind,LayerDepth=layerDepth};
            return scene.SetSpriteRibbon(id,actor,spec);
        });
        return _=>prepared;
    }
}
