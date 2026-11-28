// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>
/// The field compass 80074108 draws through GTE offset (266,166) with H=128: a dial fixed to the world (north is +z),
/// N/E/S/W billboards, a pointer that turns toward the player's facing and four subtractive shadow quarters, all on a
/// plane 0x1080 in front of the eye and tilted by the field camera. Its geometry and artwork are installed data.
/// </summary>
public partial class FieldCompass : Control
{
    private FieldScene _field=null!;
    private Texture2D _dial=null!,_letters=null!,_pointer=null!,_shadow=null!;
    private Vector2 _center,_letterSize;
    private float _projection,_distance,_dialRadius,_letterRadius,_pointerHalfWidth,_pointerLength,_shadowRadius,_turnStep,_pointerAngle;
    private int _startupTicks,_firstTick;
    private bool _pointerSet;
    private Rid _shadowItem;
    private CanvasItemMaterial _subtract=null!;
    private readonly Vector2[] _points=new Vector2[4],_uvs=new Vector2[4];
    private static readonly Color[] White=[Colors.White,Colors.White,Colors.White,Colors.White];
    /// <summary>Screen position of the compass centre in the original 320x224 frame.</summary>
    public Vector2 Center => _center;
    /// <summary>World heading the pointer currently shows, after the original 0x40-per-tick turn limit.</summary>
    public float PointerHeading { get; private set; }
    /// <summary>The world heading (radians, the scene's rotation about y) the pointer turns to: 80074108 reads the facing +0x106
    /// of the actor 800b233e names (with the view heading 800af98e it takes the camera-relative angle), whether or not the
    /// player has control, so the pointer is drawn in events too. Null: the field player's scene heading.</summary>
    public float? PointerWorldHeading;

    public static FieldCompass? Install(FieldScene field,GDictionary document,GDictionary textures)
    {
        if(!document.TryGetValue("compass",out var value))return null;
        using var source=value.AsGodotDictionary();
        Texture2D Image(string name) => textures.TryGetValue(source[name].AsString(),out var texture) && texture.As<Texture2D>() is { } image?image:throw new ArgumentException("Missing installed compass artwork: "+name);
        using var center=source["center"].AsGodotArray();using var letter=source["letter_size"].AsGodotArray();
        var compass=new FieldCompass
        {
            Name="Compass",_field=field,_dial=Image("dial"),_letters=Image("letters"),_pointer=Image("pointer"),_shadow=Image("shadow"),
            _center=new(center[0].AsSingle(),center[1].AsSingle()),_letterSize=new(letter[0].AsSingle(),letter[1].AsSingle()),
            _projection=source["projection"].AsSingle(),_distance=source["distance"].AsSingle(),_dialRadius=source["dial_radius"].AsSingle(),_letterRadius=source["letter_radius"].AsSingle(),
            _pointerHalfWidth=source["pointer_half_width"].AsSingle(),_pointerLength=source["pointer_length"].AsSingle(),_shadowRadius=source["shadow_radius"].AsSingle(),
            _turnStep=source["turn_step"].AsSingle()*Mathf.Tau,_startupTicks=source["startup_ticks"].AsInt32(),_firstTick=field.PresentationTick,
            MouseFilter=MouseFilterEnum.Ignore,TextureFilter=TextureFilterEnum.Nearest
        };
        if(compass._projection<=0 || compass._distance<=compass._shadowRadius || compass._letters.GetSize()!=new Vector2(compass._letterSize.X,compass._letterSize.Y*4))throw new ArgumentException("Invalid installed compass geometry.");
        field.ScreenLayer.AddChild(compass);field.ScreenLayer.MoveChild(compass,0);field.Compass=compass;return compass;
    }
    public override void _Ready()
    {
        _subtract=new CanvasItemMaterial {BlendMode=CanvasItemMaterial.BlendModeEnum.Sub};
        _shadowItem=RenderingServer.CanvasItemCreate();RenderingServer.CanvasItemSetParent(_shadowItem,GetCanvasItem());
        RenderingServer.CanvasItemSetMaterial(_shadowItem,_subtract.GetRid());RenderingServer.CanvasItemSetDrawBehindParent(_shadowItem,true);
    }
    public override void _ExitTree()
    {
        if(_shadowItem.IsValid){RenderingServer.FreeRid(_shadowItem);_shadowItem=default;}
    }
    public override void _Process(double delta)
    {
        // The compass shares the dialogue layer's fitted 320x224 frame.
        var viewport=GetViewport().GetVisibleRect().Size;float shape=4f/3*_field.DialoguePixelAspect;
        var fitted=new Vector2(Math.Min(viewport.X,viewport.Y*shape),Math.Min(viewport.Y,viewport.X/shape));
        Scale=fitted/new Vector2(320,224);Position=(viewport-fitted)/2;
        float heading=0;bool known=PointerWorldHeading.HasValue;
        if(known)heading=PointerWorldHeading!.Value;else known=_field.PlayerId!="" && _field.ActorHeadings.TryGetValue(_field.PlayerId,out heading);
        if(known)
        {
            // 80073988 turns the drawn angle toward the player's camera-relative facing by at most 0x40 a field tick.
            float relative=heading-CameraYaw();
            _pointerAngle=_pointerSet && Shown?Mathf.RotateToward(_pointerAngle,relative,_turnStep*(float)(delta*_field.PresentationHz)):relative;_pointerSet=true;
        }
        QueueRedraw();
    }
    private float CameraYaw()
    {
        var forward=-_field.Camera.GlobalBasis.Z;return Mathf.Atan2(forward.X,forward.Z);
    }
    /// <summary>800adc18 keeps the compass off for the first four field ticks.</summary>
    public bool Shown => Visible && _field.PresentationTick-_firstTick>=_startupTicks;
    /// <summary>Projects a point of the compass plane (source units: +x east, +z north) to the 320x224 frame.</summary>
    public Vector2 Project(Vector3 point)
    {
        var view=_field.Camera.GlobalBasis.Inverse()*point;float depth=_distance-view.Z;
        return _center+new Vector2(view.X,-view.Y)*(_projection/depth);
    }
    public override void _Draw()
    {
        if(_shadowItem.IsValid)RenderingServer.CanvasItemClear(_shadowItem);
        if(!Shown)return;
        // 8007a5c4: four mirrored quarters whose shared corner is the texture's far corner.
        if(_shadowItem.IsValid)
            for(int quarter=0;quarter<4;quarter++)
            {
                float x=(quarter&1)==0?-_shadowRadius:_shadowRadius,z=(quarter&2)==0?-_shadowRadius:_shadowRadius;
                _points[0]=Project(new(x,0,z));_points[1]=Project(new(0,0,z));_points[2]=Project(Vector3.Zero);_points[3]=Project(new(x,0,0));
                _uvs[0]=Vector2.Zero;_uvs[1]=Vector2.Right;_uvs[2]=Vector2.One;_uvs[3]=Vector2.Down;
                RenderingServer.CanvasItemAddPrimitive(_shadowItem,_points,White,_uvs,_shadow.GetRid());
            }
        // 8007a7f4: a 4x4 grid; texture u and v fall as x and z rise.
        float cell=_dialRadius/2;
        for(int row=0;row<4;row++)
            for(int column=0;column<4;column++)
            {
                float x0=_dialRadius-column*cell,z0=_dialRadius-row*cell,u0=column/4f,v0=row/4f;
                _points[0]=Project(new(x0,0,z0));_points[1]=Project(new(x0-cell,0,z0));_points[2]=Project(new(x0-cell,0,z0-cell));_points[3]=Project(new(x0,0,z0-cell));
                _uvs[0]=new(u0,v0);_uvs[1]=new(u0+.25f,v0);_uvs[2]=new(u0+.25f,v0+.25f);_uvs[3]=new(u0,v0+.25f);
                DrawPrimitive(_points,White,_uvs,_dial);
            }
        // 8007ac58: upright 16x10 glyphs whose lower edge follows a billboard 160 units tall at each compass point.
        for(int letter=0;letter<4;letter++)
        {
            var point=letter switch { 0=>new Vector3(0,0,_letterRadius),1=>new Vector3(_letterRadius,0,0),2=>new Vector3(0,0,-_letterRadius),_=>new Vector3(-_letterRadius,0,0) };
            var view=_field.Camera.GlobalBasis.Inverse()*point;float depth=_distance-view.Z;
            var anchor=_center+new Vector2(view.X,-view.Y)*(_projection/depth);
            var corner=new Vector2(Mathf.Floor(anchor.X)-_letterSize.X/2,Mathf.Floor(anchor.Y+160*_projection/depth)-_letterSize.Y);
            DrawTextureRectRegion(_letters,new(corner,_letterSize),new(0,letter*_letterSize.Y,_letterSize.X,_letterSize.Y));
        }
        if(!_pointerSet)return;
        float heading=PointerHeading=_pointerAngle+CameraYaw();
        Vector3 ahead=new(Mathf.Sin(heading),0,Mathf.Cos(heading)),side=new(ahead.Z,0,-ahead.X);
        _points[0]=Project(ahead*_pointerLength-side*_pointerHalfWidth);_points[1]=Project(ahead*_pointerLength+side*_pointerHalfWidth);
        _points[2]=Project(side*_pointerHalfWidth);_points[3]=Project(-side*_pointerHalfWidth);
        _uvs[0]=Vector2.Zero;_uvs[1]=Vector2.Right;_uvs[2]=Vector2.One;_uvs[3]=Vector2.Down;
        DrawPrimitive(_points,White,_uvs,_pointer);
    }
}
