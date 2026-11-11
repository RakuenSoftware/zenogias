using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Wol.Engine.World;
using Xeno.Battling;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;
using ScreenQuad = Wol.Engine.World.FieldScene.ScreenQuad;

namespace Xeno;

/// <summary>
/// Presentation of the Battling fight scene on the shared renderer. It holds no rules: fighter positions, facings and
/// the camera are read from the typed <see cref="BattlingScene"/> and converted; everything drawn comes from the
/// installed Battling content.
/// <para>Units: an engine unit is 64 retail units and retail Y (down) is negated, as the exporters write the
/// meshes. Angles are 4096 a turn; the root's Y rotation word keeps its sign under that mirror.</para>
/// <para>Screen: the program's screen is 320 x 218 (8008976c(0x140, 0xda) at 800853a4) with projection distance
/// 0xc0 in the fight states (8004a14c at 80085bdc, 80085c20, 80085d20). As in the field and battle views, the 218
/// lines fill the height of the 4:3 frame the interface is fitted to and the 3-D view keeps square geometry, so
/// the vertical half angle is atan(109 / 192); the horizontal half angle is atan(160 / 192) when the window has
/// the screen's own 320:218 shape and follows the window otherwise.</para>
/// </summary>
public sealed partial class BattlingView : Node3D
{
    /// <summary>Retail units per engine unit.</summary>
    public const float UnitScale=64;
    /// <summary>GTE projection distance of the fight states (80085bdc).</summary>
    public const int ProjectionDistance=0xc0;
    const float Near=.05f, Far=4000;
    public const string HudKey="battling.hud";
    // HUD init 800868e0: gauge frame 800864b4(tim, 6, 7) and its mirror 800866d4 at 0x13a - width (80086974);
    // icon sprites at (7, 9) and x 0x123 (80086b08); name plates at (0x1e, 0xb) (80086cb8) and (0xe3, 0x15)
    // (80086d20).
    public static readonly Vector2I FirstFrame=new(6,7), FirstIcon=new(7,9), SecondIcon=new(0x123,9), FirstPlate=new(0x1e,0xb), SecondPlate=new(0xe3,0x15);
    public const int SecondFrameRight=0x13a;

    public FieldScene Field { get; private set; } = null!;
    public BattlingInstallation Installation { get; private set; } = null!;
    public BattlingScene Scene { get; private set; } = null!;
    public MeshInstance3D Terrain { get; private set; } = null!;
    public MeshInstance3D Sky { get; private set; } = null!;
    public BattlingArenaPalette Palette { get; private set; }
    readonly RigInstance[] _rigs=new RigInstance[2];
    readonly List<ScreenQuad> _hud=new(6);
    ShaderMaterial _sky=null!;
    Vector2 _fitted=new(-1,-1);

    public static Vector3 ToEngine(in BattlingVector point)=>new(point.X/UnitScale,-point.Y/UnitScale,point.Z/UnitScale);
    /// <summary>The root node's Y rotation word (node +0x46) as the exporter's mirrored rotation: 4096 a turn.</summary>
    public static float ToHeading(int angle)=>(short)angle*Mathf.Tau/4096;
    public RigInstance Gear(int player)=>_rigs[player];
    readonly Node3D[][] _bones=new Node3D[2][];
    readonly Node3D?[][] _parts=new Node3D?[2][];

    /// <summary>Shows a fighter's model in the pose its node words hold (the simulation's, blending included): each
    /// bone node takes the exporter's mapping of its rotation (RotMatrix order, mirrored axes) and translation, and a
    /// part is drawn unless its hidden bit is set (8008aa18).</summary>
    public void ApplyPose(int player, BattlingBody body)
    {
        var bones=_bones[player]; var parts=_parts[player];
        var words=body.Pose.Bones;
        for (int index=0;index<bones.Length;index++)
        {
            ref readonly var bone=ref words[index];
            bones[index].Quaternion=Rotation(bone.RotationX,bone.RotationY,bone.RotationZ);
            bones[index].Position=new(bone.TranslationX/UnitScale,-bone.TranslationY/UnitScale,bone.TranslationZ/UnitScale);
            if (parts[index] is { } part) part.Visible=!body.Hidden[index];
        }
    }

    /// <summary>asset_pipeline.battling_export.quaternions for one bone: Rx * Ry * Rz of 4096ths of a turn on the
    /// mirrored axes.</summary>
    public static Quaternion Rotation(int x, int y, int z)
    {
        double hx=-x*Math.Tau/8192, hy=y*Math.Tau/8192, hz=-z*Math.Tau/8192;
        double sx=Math.Sin(hx), sy=Math.Sin(hy), sz=Math.Sin(hz), cx=Math.Cos(hx), cy=Math.Cos(hy), cz=Math.Cos(hz);
        return new((float)(sx*cy*cz+cx*sy*sz),(float)(cx*sy*cz-sx*cy*sz),(float)(cx*cy*sz+sx*sy*cz),(float)(cx*cy*cz-sx*sy*sz));
    }

    public const string GaugeKey="battling.gauges", AnnounceKey="battling.announce";
    Texture2D _ether=null!;
    readonly Dictionary<char,(AtlasTexture Texture,int Width,int Height)> _glyphs=new();
    readonly List<ScreenQuad> _gauges=new(2), _announce=new(16);

    /// <summary>
    /// The ETHER gauges of 80087068 (800873b0..80087494): TIM 22 (12 x 64) at (6, 0x20) and (0x13a - 12, 0x20), its top
    /// edge at 0x60 - e with the texture following it, e = heat (fighter +0xb6) >> 6. The quad's colour words are
    /// not traced (the red byte is 0xff, flashing above 0x38); the texture is drawn unmodulated. The HP bars (three
    /// untextured quads per side, 80086e70) are not drawn: their template vertices (800868e0) are not traced.
    /// </summary>
    public void ShowGauges(BattlingFighter first, BattlingFighter second)
    {
        _gauges.Clear();
        for (int player=0;player<2;player++)
        {
            int e=(player==0?first:second).Heat>>6; if (e<=0) continue; if (e>0x40) e=0x40;
            var region=new AtlasTexture { Atlas=_ether,Region=new Rect2(0,64-e,12,e) };
            _gauges.Add(new(region,new(player==0?6:SecondFrameRight-12,0x60-e),new(12,e),Colors.White));
        }
        if (_gauges.Count==0) { Field.HideScreenQuads(GaugeKey); return; }
        if (Field.ShowScreenQuads(GaugeKey,_gauges,Vector2.Zero)!=Error.Ok) throw new InvalidOperationException("Cannot show the Battling gauges.");
        Field.ScreenQuads[GaugeKey].Control.Scale=new(1,224f/BattlingInstallation.ScreenHeight);
    }

    /// <summary>The announcer line (8007ec54): centred on x 0xa0 by its width (8007eb6c: each glyph's width + 2) at y 0x64;
    /// each glyph a quad (width | 3) x height of the font (TIM 14, glyph table 80091230), advancing width + 2. The colour
    /// bytes 800926f0.. are not traced; the font is drawn unmodulated.</summary>
    public void ShowAnnouncement(string? text)
    {
        if (text==null) { Field.HideScreenQuads(AnnounceKey); return; }
        _announce.Clear(); int width=0;
        foreach (char character in text) if (_glyphs.TryGetValue(character,out var glyph)) width+=glyph.Width+2;
        int x=0xa0-width/2;
        foreach (char character in text)
        {
            if (!_glyphs.TryGetValue(character,out var glyph)) continue;
            if (glyph.Height>0) _announce.Add(new(glyph.Texture,new(x,0x64),new(glyph.Width|3,glyph.Height),Colors.White));
            x+=glyph.Width+2;
        }
        if (Field.ShowScreenQuads(AnnounceKey,_announce,Vector2.Zero)!=Error.Ok) throw new InvalidOperationException("Cannot show the Battling announcer.");
        Field.ScreenQuads[AnnounceKey].Control.Scale=new(1,224f/BattlingInstallation.ScreenHeight);
    }

    /// <summary>Builds the scene for two Gears over the typed scene state, which the caller has started.</summary>
    public void Open(BattlingInstallation installation, BattlingScene scene, int firstGear, int secondGear, int palette)
    {
        if (Field!=null) throw new InvalidOperationException("The Battling view is already open.");
        if ((uint)firstGear>=(uint)installation.Gears.Length || (uint)secondGear>=(uint)installation.Gears.Length || (uint)palette>=(uint)installation.Palettes.Length) throw new ArgumentOutOfRangeException(nameof(firstGear));
        Installation=installation; Scene=scene; Palette=installation.Palettes[palette];
        var objects=new GArray();
        for (int player=0;player<2;player++)
        {
            var position=ToEngine(player==0?scene.First:scene.Second);
            objects.Add(new GDictionary { ["id"]=player,["position"]=new GArray { position.X,position.Y,position.Z },["model"]=-1 });
        }
        using var document=new GDictionary { ["schema"]=1,["presentation_hz"]=30,["models"]=new GArray(),["objects"]=objects,["walkmeshes"]=new GArray() };
        using var textures=new GDictionary();
        Field=new FieldScene { Name="Arena" }; AddChild(Field);
        if (Field.LoadField(document,textures)!=Error.Ok) throw new InvalidOperationException("The shared renderer refused the Battling scene.");
        Field.PrepareEnvironment();
        // The Gears' three scene lights (8008a3e0) are not drawn yet; their textures show unshaded.
        if (Field.SetAmbientLight(Colors.White)!=Error.Ok) throw new InvalidOperationException("Cannot light the Battling scene.");
        Field.SetCameraScriptMode(true);
        BuildSky(); BuildTerrain();
        BuildGear(0,installation.Gears[firstGear]); BuildGear(1,installation.Gears[secondGear]);
        BuildHud(installation.Gears[firstGear],installation.Gears[secondGear]);
        Fit(); Present(true);
    }

    /// <summary>Publishes the typed scene state: fighter positions and facings and the camera eye and reference.
    /// Call once per retail frame after the state changed.</summary>
    public void Present(bool cut=false)
    {
        for (int player=0;player<2;player++)
        {
            string actor=player==0?"0":"1"; var position=ToEngine(player==0?Scene.First:Scene.Second);
            if (Field.Actors[actor].Position!=position && Field.SetActorPosition(actor,position)!=Error.Ok) throw new InvalidOperationException("Cannot place a Battling fighter.");
            // 80078e94 copies fighter +0x54 to the model root's Y rotation word; the root has no other rotation.
            float heading=ToHeading(player==0?Scene.FirstFacing:Scene.SecondFacing);
            Field.ActorHeadings[actor]=heading; _rigs[player].Rotation=new(0,heading,0);
        }
        // View 80089a98(scene, eye, reference) with up (0, 0x1000, 0) at 800898bc: retail Y is down, so the
        // engine's up is +Y.
        var eye=ToEngine(Scene.Camera.Eye); var reference=ToEngine(Scene.Camera.Reference);
        if (cut)
        {
            if (Field.SnapCamera(CameraPart.Eye,eye)!=Error.Ok || Field.SnapCamera(CameraPart.Target,reference)!=Error.Ok) throw new InvalidOperationException("Cannot place the Battling camera.");
            Field.CommitPresentationFrame(); return;
        }
        Field.CameraEye=eye; Field.CameraTarget=reference;
        Field.AdvancePresentation(); Field.CommitPresentationFrame();
    }

    public override void _Process(double delta) { if (Field!=null) Fit(); }

    // The interface frame is the shared 4:3 fit; its height is the program's 218 lines.
    void Fit()
    {
        var viewport=GetViewport().GetVisibleRect().Size; var layer=Field.DialogueLayer;
        var fitted=new Vector2(320,224)*layer.Scale;
        if (viewport.Y<=0 || fitted.Y<=0 || fitted==_fitted && Field.Camera.Projection==Camera3D.ProjectionType.Frustum) return;
        _fitted=fitted;
        Field.Camera.SetFrustum(BattlingInstallation.ScreenHeight*Near/ProjectionDistance*viewport.Y/fitted.Y,Vector2.Zero,Near,Far);
        _sky.SetShaderParameter("frame",new Vector2(layer.Position.Y/viewport.Y,fitted.Y/viewport.Y));
        Field.ScreenQuads[HudKey].Control.Scale=new(1,224f/BattlingInstallation.ScreenHeight);
    }

    /// <summary>
    /// The sky of 80081ecc / 80081e00 as one colour per screen line: a Gouraud quad over lines 0..horizon whose two
    /// top vertices have the record's top colour and whose two bottom vertices its bottom colour, and the clear
    /// colour (the same bottom colour) from the horizon line down. A line's colour is top + (bottom - top) * line /
    /// horizon with truncation; the GPU's own per-line rounding and dither were not read from the program.
    /// </summary>
    void BuildSky()
    {
        int lines=BattlingInstallation.ScreenHeight, horizon=Installation.Horizon;
        using var rows=Image.CreateEmpty(1,lines,false,Image.Format.Rgb8);
        for (int line=0;line<lines;line++) rows.SetPixel(0,line,SkyLine(Palette,horizon,line));
        _sky=new ShaderMaterial { RenderPriority=-128,Shader=new Shader { Code="shader_type spatial;render_mode unshaded,depth_draw_never,cull_disabled,fog_disabled;uniform sampler2D rows:source_color,filter_nearest,repeat_disable;uniform vec2 frame=vec2(0.0,1.0);uniform float lines=218.0;void vertex(){POSITION=vec4(VERTEX.xy,CLIP_SPACE_FAR,1.0);}void fragment(){float line=clamp(floor((SCREEN_UV.y-frame.x)/frame.y*lines),0.0,lines-1.0);ALBEDO=texture(rows,vec2(0.5,(line+0.5)/lines)).rgb;}" } };
        _sky.SetShaderParameter("rows",ImageTexture.CreateFromImage(rows)); _sky.SetShaderParameter("lines",(float)lines);
        Sky=new MeshInstance3D { Name="Sky",Mesh=new QuadMesh { Size=new(2,2) },CustomAabb=new Aabb(new(-100000,-100000,-100000),new(200000,200000,200000)),MaterialOverride=_sky };
        Field.Camera.AddChild(Sky);
    }

    public static Color SkyLine(in BattlingArenaPalette palette, int horizon, int line)
    {
        if (line>=horizon) return palette.SkyBottom;
        int Channel(int top, int bottom)=>top+(bottom-top)*line/horizon;
        return Color.Color8((byte)Channel(palette.SkyTop.R8,palette.SkyBottom.R8),(byte)Channel(palette.SkyTop.G8,palette.SkyBottom.G8),(byte)Channel(palette.SkyTop.B8,palette.SkyBottom.B8));
    }

    /// <summary>A terrain texel under the arena colour word: the renderer 80072d18 draws every triangle as a
    /// textured, colour-modulated primitive (code 0x24 with colour word 80059598, 800877c4..800877e8), for which
    /// the GPU scales each 5-bit channel by colour / 0x80 and clamps. 0x80 is the unscaled texel.</summary>
    public static byte Modulate(byte texel, byte colour)=>(byte)(Math.Min(31,((texel*31+127)/255*colour)>>7)*255/31);

    // The terrain as the renderer 80072d18 draws it: the installed mesh and tile atlas, unlit, unfiltered, no fog.
    void BuildTerrain()
    {
        var scene=BattlingInstallation.Scene(Installation.TerrainMesh);
        MeshInstance3D? found=null;
        foreach (var node in scene.FindChildren("*","MeshInstance3D",true,false)) { if (found!=null) throw new ArgumentException("The Battling terrain is one mesh."); found=(MeshInstance3D)node; }
        if (found==null || found.Mesh.GetSurfaceCount()!=1) throw new ArgumentException("The Battling terrain is one mesh.");
        using var atlas=BattlingInstallation.Picture(Installation.TerrainAtlas);
        var palette=Palette;
        if (palette.TerrainRed!=0x80 || palette.TerrainGreen!=0x80 || palette.TerrainBlue!=0x80)
        {
            byte[] pixels=atlas.GetData();
            for (int offset=0;offset<pixels.Length;offset+=4) { pixels[offset]=Modulate(pixels[offset],palette.TerrainRed); pixels[offset+1]=Modulate(pixels[offset+1],palette.TerrainGreen); pixels[offset+2]=Modulate(pixels[offset+2],palette.TerrainBlue); }
            atlas.SetData(atlas.GetWidth(),atlas.GetHeight(),false,Image.Format.Rgba8,pixels);
        }
        var material=new StandardMaterial3D { ResourceName="battling_terrain",ShadingMode=BaseMaterial3D.ShadingModeEnum.Unshaded,AlbedoTexture=ImageTexture.CreateFromImage(atlas),TextureFilter=BaseMaterial3D.TextureFilterEnum.Nearest,
            Transparency=BaseMaterial3D.TransparencyEnum.AlphaScissor,AlphaScissorThreshold=.5f,DisableFog=true };
        Terrain=found; Terrain.MaterialOverride=material; Terrain.Name="Terrain";
        Field.Geometry.AddChild(scene);
    }

    void BuildGear(int player, BattlingGearAsset gear)
    {
        string actor=player==0?"0":"1", bank="gear-"+gear.Id;
        var asset=Installation.Rig(gear);
        try
        {
            foreach (int bone in gear.StandHidden)
                if (asset.Scene.FindChild("Part"+bone,true,false) is Node3D part) part.Visible=false;
            if (gear.EnvironmentTexels is { } texels) BindEnvironment(asset.Scene,gear,texels,gear.EnvironmentOffset!.Value);
        }
        catch { asset.Scene.Free(); throw; }
        if (Field.PrepareRigBank(actor,bank,asset.Scene,asset.Plans)!=Error.Ok) { if (asset.Scene.GetParent()==null) asset.Scene.Free(); throw new ArgumentException("Cannot install the rig of Battling Gear "+gear.Id+"."); }
        var rig=Field.RigBanks[(actor,bank)];
        if (Field.ActivateRig(rig)!=Error.Ok) throw new InvalidOperationException("Cannot activate the rig of Battling Gear "+gear.Id+".");
        _rigs[player]=rig;
        Pose(player,gear.StandMotion,0);
        int count=Installation.Content.Gears[gear.Id].Rest.Length;
        _bones[player]=new Node3D[count]; _parts[player]=new Node3D?[count];
        for (int index=0;index<count;index++)
        {
            _bones[player][index]=rig.FindChild("Bone"+index,true,false) as Node3D ?? throw new ArgumentException($"The rig of Battling Gear {gear.Id} has no Bone{index}.");
            _parts[player][index]=rig.FindChild("Part"+index,true,false) as Node3D;
        }
    }

    /// <summary>Shows one retail frame of a distinct motion. The clip has one key per retail frame at 30 a second;
    /// the animation clock is the simulation's, so the player is sought and never advanced.</summary>
    public void Pose(int player, int motion, float frame)
    {
        var rig=_rigs[player]; var plan=rig.Programs[motion.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        if (plan.Clips.Length!=1 || !float.IsFinite(frame) || frame<0) throw new ArgumentException("A Battling motion is one clip.");
        rig.Player.Play(plan.Clips[0]); rig.Player.Seek(frame/30,true); rig.Player.Advance(0); rig.Player.Pause();
    }

    /// <summary>
    /// Environment-mapped groups (kernel mesh type 0x10, Gears 21 and 22). The kernel drawer 80030750 rotates each
    /// vertex normal by the composed screen matrix and writes texel = offset + (MAC >> shift) per vertex. Here the
    /// unnormalised source normal travels in a custom vertex channel, the node transforms and the view rotation
    /// stand for the bone, root and look-at matrices, and the texel is computed per vertex and floored as the
    /// integer shift does. Unlit and opaque. A texel outside the 128-texel map is held at its edge; retail's byte
    /// would read the neighbouring page there.
    /// </summary>
    void BindEnvironment(Node3D scene, BattlingGearAsset gear, Vector2 texels, Vector2 offset)
    {
        string sidecarPath=gear.Directory+"/rig.environment.json", modelPath=gear.Directory+"/rig.gltf";
        using var sidecar=JsonDocument.Parse(FileAccess.GetFileAsBytes(sidecarPath)); using var model=JsonDocument.Parse(FileAccess.GetFileAsBytes(modelPath));
        if (sidecar.RootElement.GetProperty("schema").GetInt32()!=1) throw new ArgumentException("Unsupported Battling environment map.");
        var users=new Dictionary<int,List<string>>();
        foreach (var node in model.RootElement.GetProperty("nodes").EnumerateArray())
            if (node.TryGetProperty("mesh",out var index)) { if (!users.TryGetValue(index.GetInt32(),out var names)) users.Add(index.GetInt32(),names=new()); names.Add(node.GetProperty("name").GetString()!); }
        var groups=new Dictionary<int,Dictionary<int,JsonElement>>();
        foreach (var group in sidecar.RootElement.GetProperty("groups").EnumerateArray())
        {
            int mesh=group.GetProperty("mesh").GetInt32(); if (!groups.TryGetValue(mesh,out var primitives)) groups.Add(mesh,primitives=new());
            primitives.Add(group.GetProperty("primitive").GetInt32(),group);
        }
        var shader=new Shader { Code="shader_type spatial;render_mode unshaded,cull_disabled;uniform sampler2D map:source_color,filter_nearest,repeat_disable;uniform vec2 origin;uniform vec2 size;uniform vec2 map_texels;uniform vec2 texels_per_unit;uniform vec2 zero_texel;varying vec2 texel;void vertex(){vec3 normal=mat3(VIEW_MATRIX)*(mat3(MODEL_MATRIX)*CUSTOM0.xyz);texel=zero_texel+floor(vec2(normal.x,-normal.y)*texels_per_unit);}void fragment(){vec2 inside=clamp(floor(texel),vec2(0.0),map_texels-vec2(1.0));ALBEDO=texture(map,origin+(inside+vec2(0.5))/map_texels*size).rgb;}" };
        foreach (var entry in groups)
        {
            if (!users.TryGetValue(entry.Key,out var names)) throw new ArgumentException("A Battling environment group names an unused mesh.");
            ArrayMesh? source=null, rebuilt=null;
            foreach (string name in names)
            {
                if (scene.FindChild(name,true,false) is not MeshInstance3D instance || instance.Mesh is not ArrayMesh mesh) throw new ArgumentException("A Battling environment group has no mesh instance.");
                if (rebuilt==null)
                {
                    source=mesh; rebuilt=new ArrayMesh { ResourceName=mesh.ResourceName };
                    for (int surface=0;surface<mesh.GetSurfaceCount();surface++)
                    {
                        using var arrays=mesh.SurfaceGetArrays(surface); Material? material=mesh.SurfaceGetMaterial(surface); Mesh.ArrayFormat format=0;
                        if (entry.Value.TryGetValue(surface,out var group))
                        {
                            var normals=group.GetProperty("normals"); var shown=arrays[(int)Mesh.ArrayType.Normal].AsVector3Array(); int count=arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
                            if (normals.GetArrayLength()!=count || shown.Length!=count) throw new ArgumentException("A Battling environment group lost its vertex order.");
                            var custom=new float[count*3];
                            for (int vertex=0;vertex<count;vertex++)
                            {
                                var normal=new Vector3(normals[vertex][0].GetSingle(),normals[vertex][1].GetSingle(),normals[vertex][2].GetSingle());
                                // The exported shading normal is this normal's direction; a mismatch means the importer reordered vertices.
                                if (normal.LengthSquared()>1e-6f && normal.Normalized().Dot(shown[vertex])<.98f) throw new ArgumentException("A Battling environment group lost its vertex order.");
                                custom[vertex*3]=normal.X; custom[vertex*3+1]=normal.Y; custom[vertex*3+2]=normal.Z;
                            }
                            arrays[(int)Mesh.ArrayType.Custom0]=custom; format=(Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbFloat<<(int)Mesh.ArrayFormat.FormatCustom0Shift);
                            if (material is not BaseMaterial3D { AlbedoTexture: { } map }) throw new ArgumentException("A Battling environment group has no map.");
                            var origin=group.GetProperty("origin"); var size=group.GetProperty("size"); var mapTexels=group.GetProperty("texels");
                            var mapped=new ShaderMaterial { Shader=shader,ResourceName="battling_environment" };
                            mapped.SetShaderParameter("map",map); mapped.SetShaderParameter("origin",new Vector2(origin[0].GetSingle(),origin[1].GetSingle())); mapped.SetShaderParameter("size",new Vector2(size[0].GetSingle(),size[1].GetSingle()));
                            mapped.SetShaderParameter("map_texels",new Vector2(mapTexels[0].GetSingle(),mapTexels[1].GetSingle())); mapped.SetShaderParameter("texels_per_unit",texels); mapped.SetShaderParameter("zero_texel",offset);
                            material=mapped;
                        }
                        rebuilt.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays,null,null,format);
                        rebuilt.SurfaceSetMaterial(surface,material);
                    }
                }
                else if (mesh!=source) throw new ArgumentException("A Battling environment mesh was split by the importer.");
                instance.Mesh=rebuilt;
            }
        }
    }

    // Static part of the fight HUD (init 800868e0, draw 80087068). HP, ETHER, win markers and the warning marker
    // read simulation state and are not drawn. Player 1's icon rows are stored reversed (80084f10..80084f60).
    // The name plate of player 2 ends on the first column of its gauge frame; the order of those two primitives
    // in the ordering table was not traced, and the plate is drawn over the frame here.
    void BuildHud(BattlingGearAsset first, BattlingGearAsset second)
    {
        static ImageTexture Texture(string path) { using var image=BattlingInstallation.Picture(path); return ImageTexture.CreateFromImage(image); }
        static Vector2 Size(Texture2D texture)=>new(texture.GetWidth(),texture.GetHeight());
        using var index=JsonDocument.Parse(FileAccess.GetFileAsBytes(Installation.Directory+"/ui/index.json")); string? frameFile=null;
        // Common TIM 21 (800868e0 passes it to 800864b4).
        foreach (var texture in index.RootElement.GetProperty("textures").EnumerateArray()) if (texture.GetProperty("tim").GetInt32()==21) frameFile=texture.GetProperty("file").GetString();
        if (frameFile==null) throw new ArgumentException("The installed Battling interface has no gauge frame.");
        var frame=Texture(Installation.Directory+"/ui/"+frameFile); var frameSize=Size(frame);
        _ether=Texture(Installation.Directory+"/ui/ether-gauge.png");
        using (var font=JsonDocument.Parse(FileAccess.GetFileAsBytes(Installation.Directory+"/ui/font.json")))
        {
            var atlas=Texture(Installation.Directory+"/ui/"+font.RootElement.GetProperty("texture").GetString());
            var glyphs=font.RootElement.GetProperty("glyphs");
            foreach (var entry in font.RootElement.GetProperty("characters").EnumerateArray())
            {
                var glyph=glyphs[entry.GetProperty("glyph").GetInt32()];
                int w=glyph.GetProperty("width").GetInt32(), h=glyph.GetProperty("height").GetInt32();
                var region=new AtlasTexture { Atlas=atlas,Region=new Rect2(glyph.GetProperty("u").GetInt32(),glyph.GetProperty("v").GetInt32(),w|3,Math.Max(h,1)) };
                _glyphs[entry.GetProperty("character").GetString()![0]]=(region,w,h);
            }
        }
        var firstIcon=Texture(first.Directory+"/icon.png"); var secondIcon=Texture(second.Directory+"/icon.png");
        var firstPlate=Texture(first.Directory+"/nameplate.png"); var secondPlate=Texture(second.Directory+"/nameplate.png");
        _hud.Add(new(frame,FirstFrame,frameSize,Colors.White));
        _hud.Add(new(frame,new(SecondFrameRight-frameSize.X,FirstFrame.Y),frameSize,Colors.White,FlipX:true));
        _hud.Add(new(firstIcon,FirstIcon,Size(firstIcon),Colors.White,FlipX:true));
        _hud.Add(new(secondIcon,SecondIcon,Size(secondIcon),Colors.White));
        _hud.Add(new(firstPlate,FirstPlate,Size(firstPlate),Colors.White));
        _hud.Add(new(secondPlate,SecondPlate,Size(secondPlate),Colors.White));
        if (Field.ShowScreenQuads(HudKey,_hud,Vector2.Zero)!=Error.Ok) throw new InvalidOperationException("Cannot show the Battling HUD.");
    }
}
