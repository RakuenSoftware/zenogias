using System;
using System.Globalization;
using Godot;
using GDictionary=Godot.Collections.Dictionary;
using GArray=Godot.Collections.Array;

namespace Xeno;

public readonly record struct FieldSpawn(Vector3 Position,int Layer);

/// <summary>Installed field metadata. Parsed containers end at this import boundary.</summary>
public sealed class FieldDefinition
{
    public FieldSpawn[] Entries { get; }
    public string[] CharacterAssets { get; }=new string[11];
    public string[] EffectActors { get; }
    public string[] TargetMarkerActors { get; }
    public string BattleInterface { get; }
    public string ResultInterface { get; }

    public FieldDefinition(GDictionary source)
    {
        using var entries=source.GetValueOrDefault("entries",new GArray()).AsGodotArray();Entries=new FieldSpawn[entries.Count];
        for (int index=0;index<Entries.Length;index++)
        {
            using var entry=entries[index].AsGodotDictionary();using var point=entry["position"].AsGodotArray();
            var position=new Vector3(point[0].AsSingle(),point[1].AsSingle(),point[2].AsSingle());int layer=entry["layer"].AsInt32();
            if (!position.IsFinite() || layer<0) throw new ArgumentException("Invalid original field spawn.");Entries[index]=new(position,layer);
        }
        for (int id=0;id<11;id++) CharacterAssets[id]=id switch { 0=>"fei",2=>"citan",_=>"party-"+id.ToString(CultureInfo.InvariantCulture) };
        using var library=source.GetValueOrDefault("character_assets",new GDictionary()).AsGodotDictionary();
        foreach (var entry in library)
        {
            int id=int.Parse(entry.Key.AsString(),CultureInfo.InvariantCulture);string asset=entry.Value.AsString();
            if ((uint)id>=11 || asset.Length==0) throw new ArgumentException("Invalid original party drawing bank.");CharacterAssets[id]=asset;
        }
        using var effects=source.GetValueOrDefault("effect_actors",new GArray()).AsGodotArray();EffectActors=new string[effects.Count];
        for (int index=0;index<EffectActors.Length;index++) { using var effect=effects[index].AsGodotDictionary();EffectActors[index]=effect["id"].AsInt32().ToString(CultureInfo.InvariantCulture); }
        using var markers=source.GetValueOrDefault("target_markers",new GArray()).AsGodotArray();TargetMarkerActors=new string[markers.Count];
        for (int index=0;index<TargetMarkerActors.Length;index++) { using var marker=markers[index].AsGodotDictionary();TargetMarkerActors[index]=marker["actor"].AsString(); }
        BattleInterface=source.GetValueOrDefault("interface","battle.interface").AsString();ResultInterface=source.GetValueOrDefault("result_interface","battle.result_interface").AsString();
    }
}
