using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Wol.Engine.World;
using Xeno.Battling;

namespace Xeno;

/// <summary>One arena colour record of table 8009178c as the installer exports it (80082a70 applies the selected
/// record every frame): the sky quad's top and bottom vertex colours, the latter also the clear colour below the
/// horizon, and the colour word of every terrain triangle (0x80 leaves a texel unscaled).</summary>
public readonly record struct BattlingArenaPalette(Color SkyTop, Color SkyBottom, byte TerrainRed, byte TerrainGreen, byte TerrainBlue);

/// <summary>What the scene needs of one Gear's catalogue entry.</summary>
public sealed class BattlingGearAsset
{
    public required int Id;
    public required string Name, Directory;
    /// <summary>The distinct motion that animation slot 0 (stand) plays.</summary>
    public required int StandMotion;
    /// <summary>Bones whose model the drawer skips in animation slot 0 at frame 0.</summary>
    public required int[] StandHidden;
    /// <summary>Environment-mapped Gear (kernel mesh type 0x10): texels per unit of the view-space normal and the
    /// texel of a zero normal, or null.</summary>
    public Vector2? EnvironmentTexels, EnvironmentOffset;
}

/// <summary>The installed Battling content (`battling/` of the installation) bound to typed records. Files are the
/// install-time export of `asset_pipeline/battling_export.py`; nothing here reads the disc.</summary>
public sealed class BattlingInstallation
{
    /// <summary>The program's screen 8008976c(0x140, 0xda) at 800853a4.</summary>
    public const int ScreenWidth=0x140, ScreenHeight=0xda;
    public readonly string Directory;
    public readonly BattlingGearAsset[] Gears;
    public readonly BattlingArenaPalette[] Palettes;
    /// <summary>The screen line where the sky quad ends and the clear colour starts (80081e08).</summary>
    public readonly int Horizon;
    public readonly BattlingTerrain Terrain;
    public readonly BattlingArctangent Arctangent;
    public readonly string TerrainMesh, TerrainAtlas;
    readonly int _paletteRule, _paletteGear, _paletteIndex;
    BattlingContent? _content;
    /// <summary>The simulation's view of the catalogue (BattlingContent), loaded on first use.</summary>
    public BattlingContent Content=>_content??=BattlingMode.Content(Directory);

    static JsonDocument Read(string path)
    {
        if (!FileAccess.FileExists(path)) throw new ArgumentException("Missing installed Battling file: "+path);
        return JsonDocument.Parse(FileAccess.GetFileAsBytes(path));
    }

    static byte Channel(JsonElement value)
    {
        int channel=value.GetInt32(); if ((uint)channel>255) throw new ArgumentException("A Battling colour channel is a byte.");
        return (byte)channel;
    }

    static Color Rgb(JsonElement value)
    {
        if (value.GetArrayLength()!=3) throw new ArgumentException("A Battling colour has three channels.");
        return Color.Color8(Channel(value[0]),Channel(value[1]),Channel(value[2]));
    }

    public BattlingInstallation(string directory)
    {
        Directory=directory.TrimEnd('/');
        using var catalog=Read(Directory+"/catalog.json"); var root=catalog.RootElement;
        if (root.GetProperty("schema").GetInt32()!=1) throw new ArgumentException("Unsupported Battling catalogue schema.");
        var octant=root.GetProperty("arctangent_octant"); var table=new short[octant.GetArrayLength()];
        for (int index=0;index<table.Length;index++) table[index]=octant[index].GetInt16();
        Arctangent=new(table);
        var gears=root.GetProperty("gears"); Gears=new BattlingGearAsset[gears.GetArrayLength()];
        for (int index=0;index<Gears.Length;index++)
        {
            var gear=gears[index]; if (gear.GetProperty("id").GetInt32()!=index) throw new ArgumentException("The Battling catalogue is not in Gear order.");
            var stand=gear.GetProperty("animations")[0]; if (stand.GetProperty("slot").GetInt32()!=0) throw new ArgumentException("The Battling catalogue lost animation slot 0.");
            // The reset hides the Gear's hidden-part list; the event walker 80074678 then applies the animation's
            // records whose frame range holds the current frame: record 4 sets the bit the drawer skips
            // (8008aa18) and record 5 clears it.
            var hidden=new SortedSet<int>(); foreach (var part in gear.GetProperty("parameters").GetProperty("hidden_parts").EnumerateArray()) hidden.Add(part.GetInt32());
            foreach (var entry in stand.GetProperty("events").EnumerateArray())
            {
                if (entry.GetProperty("first").GetInt32()>0 || entry.GetProperty("last").GetInt32()<0) continue;
                var record=entry.GetProperty("record"); string kind=record.GetProperty("record").GetString()!;
                if (kind=="hide_part") hidden.Add(record.GetProperty("bone").GetInt32()); else if (kind=="show_part") hidden.Remove(record.GetProperty("bone").GetInt32());
            }
            var asset=new BattlingGearAsset { Id=index,Name=gear.GetProperty("name").GetString()!,Directory=Directory+"/"+gear.GetProperty("directory").GetString(),StandMotion=stand.GetProperty("motion").GetInt32(),StandHidden=[..hidden] };
            if (gear.GetProperty("environment_map") is { ValueKind: JsonValueKind.Object } map)
            {
                // Kernel drawer 80030750: texel = offset + (MAC >> shift) of the composed screen matrix applied
                // to the vertex normal (80030988(1, 1, 0x40, 0x40) at 800853b4). `aspect` is the screen matrix
                // 80096fe0 (4096 = 1); bone, root and view rotations and the root scale are the node transforms.
                var aspect=map.GetProperty("aspect"); var shift=map.GetProperty("shift"); var offset=map.GetProperty("offset");
                asset.EnvironmentTexels=new(aspect[0].GetSingle()/(1<<shift[0].GetInt32()),aspect[1].GetSingle()/(1<<shift[1].GetInt32()));
                asset.EnvironmentOffset=new(offset[0].GetSingle(),offset[1].GetSingle());
            }
            Gears[index]=asset;
        }
        using var arena=Read(Directory+"/"+root.GetProperty("arena").GetString()); var terrain=arena.RootElement; string folder=(Directory+"/"+root.GetProperty("arena").GetString()).GetBaseDir();
        if (terrain.GetProperty("schema").GetInt32()!=1 || terrain.GetProperty("cells").GetInt32()!=BattlingTerrain.Side) throw new ArgumentException("Unsupported Battling terrain.");
        // The loaded cell word (80081ecc): height / 12 in bits 0..15, orientation 16..17, tile page 18..19, tile U
        // 20..23, surface class 24..25, tile V 28..31; bits 26..27 have no reader and the installer refuses them.
        var heights=terrain.GetProperty("heights"); var classes=terrain.GetProperty("classes"); var orientations=terrain.GetProperty("orientations"); var pages=terrain.GetProperty("pages"); var tiles=terrain.GetProperty("tiles");
        var words=new uint[BattlingTerrain.CellCount];
        if (heights.GetArrayLength()!=words.Length || classes.GetArrayLength()!=words.Length || orientations.GetArrayLength()!=words.Length || pages.GetArrayLength()!=words.Length || tiles.GetArrayLength()!=words.Length) throw new ArgumentException("The Battling terrain has 128 x 128 cells.");
        for (int cell=0;cell<words.Length;cell++)
        {
            int height=heights[cell].GetInt32(); if (height%12!=0 || height/12 is <short.MinValue or >short.MaxValue) throw new ArgumentException("A Battling terrain height is twelve times a stored word.");
            uint orientation=orientations[cell].GetUInt32(), page=pages[cell].GetUInt32(), surface=classes[cell].GetUInt32(), u=tiles[cell][0].GetUInt32(), v=tiles[cell][1].GetUInt32();
            if (orientation>3 || page>3 || surface>3 || u>15 || v>15) throw new ArgumentException("A Battling terrain cell field is out of range.");
            words[cell]=(ushort)(short)(height/12)|orientation<<16|page<<18|u<<20|surface<<24|v<<28;
        }
        Terrain=new(words);
        Horizon=terrain.GetProperty("sky").GetProperty("horizon").GetInt32();
        if (Horizon<=0 || Horizon>=ScreenHeight) throw new ArgumentException("The Battling horizon lies outside the screen.");
        var palettes=terrain.GetProperty("palettes"); Palettes=new BattlingArenaPalette[palettes.GetArrayLength()];
        for (int index=0;index<Palettes.Length;index++)
        {
            var colour=palettes[index].GetProperty("terrain"); if (colour.GetArrayLength()!=3) throw new ArgumentException("A Battling colour has three channels.");
            Palettes[index]=new(Rgb(palettes[index].GetProperty("sky_top")),Rgb(palettes[index].GetProperty("sky_bottom")),Channel(colour[0]),Channel(colour[1]),Channel(colour[2]));
        }
        var selection=terrain.GetProperty("palette_by_opponent");
        _paletteRule=selection.GetProperty("rule").GetInt32(); _paletteGear=selection.GetProperty("gear").GetInt32(); _paletteIndex=selection.GetProperty("palette").GetInt32();
        if (Palettes.Length==0 || (uint)_paletteIndex>=(uint)Palettes.Length) throw new ArgumentException("The Battling arena colour selection names a missing record.");
        TerrainMesh=folder+"/"+terrain.GetProperty("mesh").GetString(); TerrainAtlas=folder+"/"+terrain.GetProperty("atlas").GetString();
    }

    /// <summary>The arena colour record of a bout launched from the field (byte 800928b4): 0 from program start
    /// (80085664); a launch with the exported rule byte whose opponent is the exported Gear stores the exported
    /// index (8008575c..80085770). The program's own menu cycles the index by its bout count (80079c7c..80079cf0);
    /// field launches clear the launch byte first (800856ac) and never reach that.</summary>
    public int ArenaPalette(int rule, int opponentGear)=>rule==_paletteRule && opponentGear==_paletteGear?_paletteIndex:0;

    /// <summary>A Gear's rig the way XenogearsAssets.RigContent loads an installed rig: the glTF scene with one
    /// node per bone and one clip per distinct motion, and the animation plans of its definition.</summary>
    public XenoRigAsset Rig(BattlingGearAsset gear)
    {
        using var definition=Read(gear.Directory+"/rig.json"); var source=definition.RootElement;
        if (source.GetProperty("schema").GetInt32()!=1) throw new ArgumentException("Unsupported Battling rig definition.");
        var plans=new Dictionary<string,RigAnimation>(StringComparer.Ordinal);
        foreach (var plan in source.GetProperty("plans").EnumerateObject()) plans.Add(plan.Name,RigAnimation.Load(plan.Value));
        return new(Scene(gear.Directory+"/rig.gltf"),plans);
    }

    /// <summary>A glTF with its external buffer and images beside it. Constant channels are kept, as RigContent
    /// keeps them.</summary>
    public static Node3D Scene(string path)
    {
        if (!FileAccess.FileExists(path)) throw new ArgumentException("Missing installed Battling file: "+path);
        using var document=new GltfDocument(); using var state=new GltfState();
        if (document.AppendFromBuffer(FileAccess.GetFileAsBytes(path),path.GetBaseDir()+"/",state)!=Error.Ok) throw new ArgumentException("Invalid installed Battling model: "+path);
        var generated=document.GenerateScene(state,30,false,false);
        if (generated is not Node3D scene) { generated?.Free(); throw new ArgumentException("Invalid installed Battling model: "+path); }
        return scene;
    }

    public static Image Picture(string path)
    {
        if (!FileAccess.FileExists(path)) throw new ArgumentException("Missing installed Battling file: "+path);
        var image=new Image();
        if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(path))!=Error.Ok || image.IsEmpty()) { image.Dispose(); throw new ArgumentException("Invalid installed Battling image: "+path); }
        image.Convert(Image.Format.Rgba8); return image;
    }
}
