using System;
using System.Collections.Generic;
using Godot;
using Wol.Engine.World;
using Xeno.Battling;
using Xeno.Disc;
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

    /// <summary>One bone's rotation: Rx * Ry * Rz of 4096ths of a turn on the
    /// mirrored axes.</summary>
    public static Quaternion Rotation(int x, int y, int z)
    {
        double hx=-x*Math.Tau/8192, hy=y*Math.Tau/8192, hz=-z*Math.Tau/8192;
        double sx=Math.Sin(hx), sy=Math.Sin(hy), sz=Math.Sin(hz), cx=Math.Cos(hx), cy=Math.Cos(hy), cz=Math.Cos(hz);
        return new((float)(sx*cy*cz+cx*sy*sz),(float)(cx*sy*cz-sx*cy*sz),(float)(cx*cy*sz+sx*sy*cz),(float)(cx*cy*cz-sx*sy*sz));
    }

    public const string GaugeKey="battling.gauges", AnnounceKey="battling.announce", MenuKey="battling.menu";
    readonly List<ScreenQuad> _menu=new(128);
    static readonly ImageTexture _white=ImageTexture.CreateFromImage(Image.CreateFromData(1,1,false,Image.Format.Rgba8,[255,255,255,255]));

    /// <summary>The program's menu as its printer left it this frame (8007ebe0 through the glyph table 80091230 / lookup
    /// 8007e8ac, each glyph (width | 3) x height at its point, advancing width + 2, in the printer's colour) over the
    /// record's box (800812bc's rectangle; the tile 80081ecc draws there is not traced and is shown as a half-dark
    /// rectangle). Null hides the menu.</summary>
    public void ShowMenu(IReadOnlyList<BattlingMenuGlyph>? glyphs, (int X, int Y, int Width, int Height)? box)
    {
        if (glyphs==null) { Field.HideScreenQuads(MenuKey); return; }
        _menu.Clear();
        if (box is { } b) _menu.Add(new(_white,new(b.X,b.Y),new(b.Width,b.Height),new Color(0,0,0,0.5f)));
        foreach (var glyph in glyphs)
            if (_glyphs.TryGetValue(glyph.Code,out var g) && g.Height>0) _menu.Add(new(g.Texture,new(glyph.X,glyph.Y),new(g.Width|3,g.Height),Color.Color8(glyph.Red,glyph.Green,glyph.Blue)));
        if (Field.ShowScreenQuads(MenuKey,_menu,Vector2.Zero)!=Error.Ok) throw new InvalidOperationException("Cannot show the Battling menu.");
        Field.ScreenQuads[MenuKey].Control.Scale=new(1,224f/BattlingInstallation.ScreenHeight);
    }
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

    Wol.Engine.Ui.ScreenPolygonCanvas? _overlayCanvas;
    MenuFramePresenter? _overlayPresenter;
    bool _overlayVramChanged=true;

    /// <summary>The program's 2-D layer as the GPU draws it (<see cref="BattlingOverlay.Drawn"/>) over the program's VRAM, on the
    /// 320 x 218 screen fitted like the HUD.</summary>
    public void ShowOverlay(BattlingOverlay overlay)
    {
        if (_overlayCanvas==null)
        {
            _overlayPresenter=new MenuFramePresenter { Vram=overlay.Vram };
            overlay.Vram.Written+=(_,_,_,_)=>_overlayVramChanged=true;
            _overlayCanvas=MenuFramePresenter.Canvas(); _overlayCanvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
            _overlayCanvas.Position=Vector2.Zero; _overlayCanvas.Size=new(320,BattlingInstallation.ScreenHeight);
            Field.DialogueLayer.AddChild(_overlayCanvas);
        }
        _overlayCanvas.Scale=new(1,224f/BattlingInstallation.ScreenHeight);
        if (_overlayVramChanged) { _overlayPresenter!.Invalidate(); _overlayVramChanged=false; }
        if (_overlayCanvas.Show(_overlayPresenter!.Polygons(overlay.Drawn()),new Vector2(320,BattlingInstallation.ScreenHeight))!=Error.Ok) throw new InvalidOperationException("The Battling 2-D layer did not draw.");
    }

    /// <summary>Whether the 3-D arena (sky, terrain, Gears) and the HUD draw: the program's own menu loop (80084a64) draws
    /// only the fire and the menu.</summary>
    bool _sceneShown=true;
    public void ShowScene(bool shown)
    {
        if (shown==_sceneShown) return;
        _sceneShown=shown;
        Sky.Visible=shown; Terrain.Visible=shown; _rigs[0].Visible=shown; _rigs[1].Visible=shown;
        if (shown) { if (Field.ShowScreenQuads(HudKey,_hud,Vector2.Zero)!=Error.Ok) throw new InvalidOperationException("Cannot show the Battling HUD."); }
        else { Field.HideScreenQuads(HudKey); Field.HideScreenQuads(GaugeKey); }
    }

    readonly System.Collections.Generic.HashSet<string> _windows=new();

    /// <summary>A kernel text window of the program (the script machine's message window 800a868c, the lesson list
    /// 80092954) as the renderer 80034888 left its lines: shown through the engine's dialogue presenter at the window's
    /// text origin (record +4 / +6), as wide as its columns (+0xa * 4) and as tall as its lines (14 each), with the
    /// highlighted line drawn raw; null closes it. The window's background box (80071724) is not drawn.</summary>
    public void ShowText(string channel, Xeno.Field.FieldTextWindow? text)
    {
        if (text==null || text.Lines<=0) { if (_windows.Remove(channel)) Field.CloseDialogue(channel); return; }
        var rect=new Rect2(text.X-8,text.Y-8,text.Width*4+16,text.Lines*14+16);
        if (_windows.Add(channel))
        {
            var style=new DialogueStyle(rect.Position,rect.Size,new(8,8),Frameless:false,ShowPortrait:false,PortraitRight:false,DismissOnConfirm:false,Wrap:false);
            if (Field.OpenDialogue(channel,new DialogueMessage(" "),style)!=Error.Ok) throw new InvalidOperationException($"Cannot open the Battling text window {channel}.");
        }
        var tint=text.LineColour is { } c?new Color(Math.Min(1f,c.R/128f),Math.Min(1f,c.G/128f),Math.Min(1f,c.B/128f)):Colors.White;
        if (Field.SetDialogueView(channel,new DialogueView(text.Shown(),rect,tint,text.Highlight==0xff?-1:text.Highlight,Colors.White,null))!=Error.Ok) throw new InvalidOperationException($"The Battling text window {channel} was refused.");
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
        Field=new FieldScene { Name="Arena",MirrorView=XenoHandedness.MirrorView }; AddChild(Field);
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
        _sky=new ShaderMaterial { RenderPriority=-128,Shader=new Shader { Code=Wol.Engine.Display.DisplaySpace.WithFunctions("shader_type spatial;render_mode unshaded,depth_draw_never,cull_disabled,fog_disabled;uniform sampler2D rows:source_color,filter_nearest,repeat_disable;uniform vec2 frame=vec2(0.0,1.0);uniform float lines=218.0;void vertex(){POSITION=vec4(VERTEX.xy,CLIP_SPACE_FAR,1.0);}void fragment(){float line=clamp(floor((SCREEN_UV.y-frame.x)/frame.y*lines),0.0,lines-1.0);ALBEDO=wol_in(texture(rows,vec2(0.5,(line+0.5)/lines)).rgb);}") } };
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

    // The terrain as the renderer 80072d18 draws it (BattlingPictures.Terrain): unlit, unfiltered, no fog.
    void BuildTerrain()
    {
        var (positions,uv,indices,picture)=Installation.Pictures.Terrain(Installation.Terrain);
        var palette=Palette;
        byte[] pixels=(byte[])picture.Pixels.Clone();
        if (palette.TerrainRed!=0x80 || palette.TerrainGreen!=0x80 || palette.TerrainBlue!=0x80)
            for (int offset=0;offset<pixels.Length;offset+=4) { pixels[offset]=Modulate(pixels[offset],palette.TerrainRed); pixels[offset+1]=Modulate(pixels[offset+1],palette.TerrainGreen); pixels[offset+2]=Modulate(pixels[offset+2],palette.TerrainBlue); }
        using var atlas=Image.CreateFromData(picture.Width,picture.Height,false,Image.Format.Rgba8,pixels);
        var vertices=new Vector3[positions.Length/3]; var texels=new Vector2[vertices.Length];
        for (int index=0;index<vertices.Length;index++) { vertices[index]=new(positions[index*3],positions[index*3+1],positions[index*3+2]); texels[index]=new(uv[index*2],uv[index*2+1]); }
        using var arrays=new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex]=vertices; arrays[(int)Mesh.ArrayType.TexUV]=texels; arrays[(int)Mesh.ArrayType.Index]=indices;
        var mesh=new ArrayMesh(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);
        var material=new StandardMaterial3D { ResourceName="battling_terrain",ShadingMode=BaseMaterial3D.ShadingModeEnum.Unshaded,AlbedoTexture=ImageTexture.CreateFromImage(atlas),TextureFilter=BaseMaterial3D.TextureFilterEnum.Nearest,
            Transparency=BaseMaterial3D.TransparencyEnum.AlphaScissor,AlphaScissorThreshold=.5f,DisableFog=true,CullMode=BaseMaterial3D.CullModeEnum.Disabled };
        Terrain=new MeshInstance3D { Name="Terrain",Mesh=mesh,MaterialOverride=material };
        Field.Geometry.AddChild(Terrain);
    }

    void BuildGear(int player, BattlingGearAsset gear)
    {
        string actor=player==0?"0":"1", bank="gear-"+gear.Id;
        var (root,geometry,textures)=Installation.Rig(gear,Field);
        try { BindEnvironment(root,geometry,textures,gear.File); }
        catch { root.Free(); throw; }
        if (Field.PrepareRigBank(actor,bank,root)!=Error.Ok) { if (root.GetParent()==null) root.Free(); throw new ArgumentException("Cannot install the rig of Battling Gear "+gear.Id+"."); }
        var rig=Field.RigBanks[(actor,bank)];
        if (Field.ActivateRig(rig)!=Error.Ok) throw new InvalidOperationException("Cannot activate the rig of Battling Gear "+gear.Id+".");
        _rigs[player]=rig;
        int count=gear.File.Bones.Length;
        _bones[player]=new Node3D[count]; _parts[player]=new Node3D?[count];
        for (int index=0;index<count;index++)
        {
            _bones[player][index]=rig.FindChild("Bone"+index,true,false) as Node3D ?? throw new ArgumentException($"The rig of Battling Gear {gear.Id} has no Bone{index}.");
            _parts[player][index]=rig.FindChild("Part"+index,true,false) as Node3D;
        }
    }

    /// <summary>
    /// Environment-mapped groups (kernel mesh type 0x10). The kernel drawer 80030750 rotates each vertex normal by the
    /// composed screen matrix and writes texel = offset + (MAC >> shift) per vertex (<see cref="BattlingInstallation.EnvironmentMapping"/>).
    /// Here the unnormalised source normal travels in a custom vertex channel, the node transforms and the view rotation
    /// stand for the bone, root and look-at matrices, and the texel is computed per vertex and floored as the integer
    /// shift does. Unlit and opaque. A texel outside the 128-texel map is held at its edge; retail's byte would read the
    /// neighbouring page there. The model builder makes one surface per non-empty group in order, with its vertices.
    /// </summary>
    void BindEnvironment(Node3D root, MeshModel geometry, VramPictureSet textures, BattlingGearFile file)
    {
        var (texels,offset)=BattlingInstallation.EnvironmentMapping();
        Shader? shader=null;
        var rebuilt=new Dictionary<Mesh,ArrayMesh>();
        foreach (var node in root.FindChildren("Part*","MeshInstance3D",true,false))
        {
            var instance=(MeshInstance3D)node; int bone=int.Parse(instance.Name.ToString()[4..]);
            // A part draws its bone's model block (GearRigScene.Build); bones sharing a block share its mesh.
            if (rebuilt.TryGetValue(instance.Mesh,out var done)) { instance.Mesh=done; continue; }
            int block=file.BoneModels[bone];
            var groups=geometry.Blocks[block].Groups;
            bool mapped=false; foreach (var group in groups) if (group.EnvironmentNormals!=null && group.VertexCount>0) mapped=true;
            if (!mapped) continue;
            var source=(ArrayMesh)instance.Mesh; var mesh=new ArrayMesh { ResourceName=source.ResourceName }; int surface=0;
            foreach (var group in groups)
            {
                if (group.VertexCount==0) continue;
                using var arrays=source.SurfaceGetArrays(surface); Material? material=source.SurfaceGetMaterial(surface); Mesh.ArrayFormat format=0;
                if (group.EnvironmentNormals is { } normals)
                {
                    int count=arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
                    if (normals.Count!=count*3) throw new ArgumentException("A Battling environment group lost its vertex order.");
                    var custom=new float[count*3]; for (int index=0;index<custom.Length;index++) custom[index]=(float)normals[index];
                    arrays[(int)Mesh.ArrayType.Custom0]=custom; format=(Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbFloat<<(int)Mesh.ArrayFormat.FormatCustom0Shift);
                    if (!textures.Pictures.ContainsKey(group.Texture)) throw new ArgumentException("A Battling environment group has no map.");
                    shader??=new Shader { Code=Wol.Engine.Display.DisplaySpace.WithFunctions("shader_type spatial;render_mode unshaded,cull_disabled;uniform sampler2D map:source_color,filter_nearest,repeat_disable;uniform vec2 origin;uniform vec2 size;uniform vec2 map_texels;uniform vec2 texels_per_unit;uniform vec2 zero_texel;varying vec2 texel;void vertex(){vec3 normal=mat3(VIEW_MATRIX)*(mat3(MODEL_MATRIX)*CUSTOM0.xyz);texel=zero_texel+floor(vec2(normal.x,-normal.y)*texels_per_unit);}void fragment(){vec2 inside=clamp(floor(texel),vec2(0.0),map_texels-vec2(1.0));ALBEDO=wol_in(texture(map,origin+(inside+vec2(0.5))/map_texels*size).rgb);}") };
                    var environment=new ShaderMaterial { Shader=shader,ResourceName="battling_environment" };
                    environment.SetShaderParameter("map",BattlingInstallation.Texture(textures.Pictures[group.Texture]));
                    environment.SetShaderParameter("origin",new Vector2((float)group.EnvironmentOrigin[0],(float)group.EnvironmentOrigin[1])); environment.SetShaderParameter("size",new Vector2((float)group.EnvironmentSize[0],(float)group.EnvironmentSize[1]));
                    environment.SetShaderParameter("map_texels",new Vector2(128,128)); environment.SetShaderParameter("texels_per_unit",texels); environment.SetShaderParameter("zero_texel",offset);
                    material=environment;
                }
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays,null,null,format);
                mesh.SurfaceSetMaterial(surface,material);
                surface++;
            }
            if (surface!=source.GetSurfaceCount()) throw new ArgumentException("A Battling environment mesh does not match its groups.");
            rebuilt[instance.Mesh]=mesh; instance.Mesh=mesh;
        }
    }

    // Static part of the fight HUD (init 800868e0, draw 80087068). HP, ETHER, win markers and the warning marker
    // read simulation state and are not drawn. Player 1's icon rows are stored reversed (80084f10..80084f60).
    // The name plate of player 2 ends on the first column of its gauge frame; the order of those two primitives
    // in the ordering table was not traced, and the plate is drawn over the frame here.
    void BuildHud(BattlingGearAsset first, BattlingGearAsset second)
    {
        static Vector2 Size(Texture2D texture)=>new(texture.GetWidth(),texture.GetHeight());
        var pictures=Installation.Pictures;
        var frame=BattlingInstallation.Texture(pictures.Tim(BattlingPictures.GaugeFrameTim)); var frameSize=Size(frame);
        _ether=BattlingInstallation.Texture(pictures.Tim(BattlingPictures.EtherGaugeTim));
        var atlas=BattlingInstallation.Texture(pictures.Tim(BattlingPictures.FontTim)); var glyphs=Installation.Program.Glyphs();
        foreach (var (character,index) in Installation.Program.GlyphLookup())
        {
            var glyph=glyphs[index];
            if (glyph.U+glyph.Width>atlas.GetWidth() || glyph.V+glyph.Height>atlas.GetHeight()) throw new ArgumentException("A Battling glyph lies outside the font texture.");
            var region=new AtlasTexture { Atlas=atlas,Region=new Rect2(glyph.U,glyph.V,glyph.Width|3,Math.Max((int)glyph.Height,1)) };
            _glyphs[character]=(region,glyph.Width,glyph.Height);
        }
        var (firstIconPicture,firstPlatePicture)=pictures.Hud(first.File); var (secondIconPicture,secondPlatePicture)=pictures.Hud(second.File);
        var firstIcon=BattlingInstallation.Texture(firstIconPicture); var secondIcon=BattlingInstallation.Texture(secondIconPicture);
        var firstPlate=BattlingInstallation.Texture(firstPlatePicture); var secondPlate=BattlingInstallation.Texture(secondPlatePicture);
        _hud.Add(new(frame,FirstFrame,frameSize,Colors.White));
        _hud.Add(new(frame,new(SecondFrameRight-frameSize.X,FirstFrame.Y),frameSize,Colors.White,FlipX:true));
        _hud.Add(new(firstIcon,FirstIcon,Size(firstIcon),Colors.White,FlipX:true));
        _hud.Add(new(secondIcon,SecondIcon,Size(secondIcon),Colors.White));
        _hud.Add(new(firstPlate,FirstPlate,Size(firstPlate),Colors.White));
        _hud.Add(new(secondPlate,SecondPlate,Size(secondPlate),Colors.White));
        if (Field.ShowScreenQuads(HudKey,_hud,Vector2.Zero)!=Error.Ok) throw new InvalidOperationException("Cannot show the Battling HUD.");
    }
}
