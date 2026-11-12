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
    /// <summary>The spawn of an entry id beyond <see cref="Entries"/>, where the document names one ("missing_entry").</summary>
    public FieldSpawn? MissingEntry { get; }
    /// <summary>Party drawing banks by identity: the eleven roster characters and the field guest (11).</summary>
    public string[] CharacterAssets { get; }=new string[12];
    public System.Collections.Generic.Dictionary<int,string> GearAssets { get; }=new();
    public string[] EffectActors { get; }
    public string[] EffectSpriteActors { get; }
    public string[] TargetMarkerActors { get; }
    public int EnvironmentModelCount { get; }
    public string BattleInterface { get; }
    public string ResultInterface { get; }

    public FieldDefinition(GDictionary source)
    {
        EnvironmentModelCount=source.GetValueOrDefault("environment_model_count",0).AsInt32();
        using var entries=source.GetValueOrDefault("entries",new GArray()).AsGodotArray();Entries=new FieldSpawn[entries.Count];
        for (int index=0;index<Entries.Length;index++)
        {
            using var entry=entries[index].AsGodotDictionary();using var point=entry["position"].AsGodotArray();
            var position=new Vector3(point[0].AsSingle(),point[1].AsSingle(),point[2].AsSingle());int layer=entry["layer"].AsInt32();
            if (!position.IsFinite() || layer<0) throw new ArgumentException("Invalid original field spawn.");Entries[index]=new(position,layer);
        }
        if (source.TryGetValue("missing_entry",out var missing))
        {
            using var entry=missing.AsGodotDictionary();using var point=entry["position"].AsGodotArray();
            var position=new Vector3(point[0].AsSingle(),point[1].AsSingle(),point[2].AsSingle());int layer=entry["layer"].AsInt32();
            if (!position.IsFinite() || layer<0) throw new ArgumentException("Invalid original field spawn.");MissingEntry=new(position,layer);
        }
        using var library=source.GetValueOrDefault("character_assets",new GDictionary()).AsGodotDictionary();
        // A document decoded from the disc names its own banks (disc:...); a character it does not name has no bank, rather
        // than falling back to the converted install's party-N banks, which the disc path does not load.
        bool fromDisc=false;foreach(var entry in library)if(entry.Value.AsString().StartsWith(XenogearsAssets.DiscBankPrefix,StringComparison.Ordinal))fromDisc=true;
        for (int id=0;id<CharacterAssets.Length;id++) CharacterAssets[id]=fromDisc?"":id switch { 0=>"fei",2=>"citan",_=>"party-"+id.ToString(CultureInfo.InvariantCulture) };
        foreach (var entry in library)
        {
            int id=int.Parse(entry.Key.AsString(),CultureInfo.InvariantCulture);string asset=entry.Value.AsString();
            if ((uint)id>=(uint)CharacterAssets.Length || asset.Length==0) throw new ArgumentException("Invalid original party drawing bank.");CharacterAssets[id]=asset;
        }
        using var gears=source.GetValueOrDefault("gear_assets",new GDictionary()).AsGodotDictionary();
        foreach(var entry in gears)
        {
            int id=int.Parse(entry.Key.AsString(),CultureInfo.InvariantCulture);string asset=entry.Value.AsString();
            if(id<0 || asset.Length==0)throw new ArgumentException("Invalid original Gear drawing bank.");GearAssets.Add(id,asset);
        }
        using var effects=source.GetValueOrDefault("effect_actors",new GArray()).AsGodotArray();var sprites=new System.Collections.Generic.List<string>();var actors=new System.Collections.Generic.List<string>();
        foreach(var entry in effects) {using var effect=entry.AsGodotDictionary();string id=effect["id"].AsInt32().ToString(CultureInfo.InvariantCulture);actors.Add(id);if(effect.ContainsKey("effect_asset"))sprites.Add(id);}
        EffectActors=actors.ToArray();EffectSpriteActors=sprites.ToArray();
        using var markers=source.GetValueOrDefault("target_markers",new GArray()).AsGodotArray();TargetMarkerActors=new string[markers.Count];
        for (int index=0;index<TargetMarkerActors.Length;index++) { using var marker=markers[index].AsGodotDictionary();TargetMarkerActors[index]=marker["actor"].AsString(); }
        BattleInterface=source.GetValueOrDefault("interface","battle.interface").AsString();ResultInterface=source.GetValueOrDefault("result_interface","battle.result_interface").AsString();
    }
}
