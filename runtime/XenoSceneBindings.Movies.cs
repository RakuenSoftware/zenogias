using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindMovie(JsonElement command)
    {
        if (!command.TryGetProperty("await",out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("An installed movie requires an owned completion receipt.");
        if (command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Movie resources and frame ranges must bind at import.");
        var args=command.GetProperty("args");
        foreach (var property in args.EnumerateObject()) if (property.Name is not ("asset" or "first_frame" or "frames" or "skippable" or "mode" or "file_number" or "sector_offset" or "cues" or "cue_volume")) throw new ArgumentException("Unbound movie argument: "+property.Name);
        string asset=args.GetProperty("asset").GetString()!;
        int first=args.TryGetProperty("first_frame",out var value)?value.GetInt32():1,
            final=args.TryGetProperty("frames",out value)?value.GetInt32():0,
            mode=args.TryGetProperty("mode",out value)?value.GetInt32():0,
            file=args.TryGetProperty("file_number",out value)?value.GetInt32():-1,
            sector=args.TryGetProperty("sector_offset",out value)?value.GetInt32():0;
        bool skippable=args.TryGetProperty("skippable",out value) && value.GetBoolean();
        if (string.IsNullOrEmpty(asset) || first<1 || final!=0 && final<first || mode<0 || file< -1 || sector<0) throw new ArgumentException("Invalid installed movie resource or frame range.");
        MovieCue[]? cues=null;
        if (args.TryGetProperty("cues",out var list))
        {
            float volume=args.GetProperty("cue_volume").GetSingle(); if (!float.IsFinite(volume) || volume is <= 0 or > 1) throw new ArgumentException("Invalid movie cue volume.");
            cues=new MovieCue[list.GetArrayLength()]; int index=0, previous=0;
            foreach (var entry in list.EnumerateArray())
            {
                int frame=entry[0].GetInt32(), channel=entry[2].GetInt32(); string sound=entry[1].GetString()!;
                if (frame<previous || frame>0xfffe || channel is < 0 or > 7) throw new ArgumentException("Invalid movie cue.");
                if (!_streams.TryGetValue(("sound",sound),out var stream)) { stream=_loadAudio("sound",sound)??throw new ArgumentException("Missing installed movie cue sound "+sound); _streams.Add(("sound",sound),stream); }
                cues[index++]=new(frame,stream,channel,volume); previous=frame;
            }
        }
        else if (args.TryGetProperty("cue_volume",out _)) throw new ArgumentException("A movie cue volume needs its cue list.");
        var plan=new FieldMoviePlan(asset,first,final,skippable,mode,file,sector,cues); var movie=Field.Movie;
        var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt receipt)=>movie.Request(plan,receipt)?Error.Ok:Error.Busy,OwnsCompletion:true);
        return _=>prepared;
    }
}
