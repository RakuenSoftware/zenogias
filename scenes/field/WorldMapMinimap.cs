// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>
/// The world map's minimap (80073e30 builds it, 800740b8 draws it while campaign word +0x1842 is 0): a 104x96
/// semi-transparent page at (0xd0,0x78) of the 320-wide frame, 2x2 points of interest from the field variable pair
/// 254/255, and an additive red radar at the party's map position (x/315, z/341) turned with the camera. Every
/// constant is the map document's (<see cref="WorldMapSceneDocument"/>, "worldmap_minimap").
/// </summary>
public partial class WorldMapMinimap : Control
{
    private FieldScene _field=null!;
    private Func<XenoWorld?> _world=null!;
    private Texture2D _background=null!;
    private Rect2 _rect;
    private Vector2 _radarOrigin,_divisors,_pointOrigin,_movingOrigin;
    private Vector2[][] _radar=[];
    private Vector2[] _points=[];
    private Color _radarColor,_pointColor;
    private float _pointSize;
    private int _variable;
    private Rid _additive;
    private CanvasItemMaterial _add=null!;

    public static WorldMapMinimap? Install(FieldScene field,GDictionary document,GDictionary textures,Func<XenoWorld?> world)
    {
        if(!document.TryGetValue("worldmap_minimap",out var value))return null;
        using var source=value.AsGodotDictionary();
        Vector2 Pair(Variant pair) { using var values=pair.AsGodotArray(); return new(values[0].AsSingle(),values[1].AsSingle()); }
        Color Rgb(Variant rgb) { using var values=rgb.AsGodotArray(); return new(values[0].AsInt32()/255f,values[1].AsInt32()/255f,values[2].AsInt32()/255f); }
        string name=source["background"].AsString();
        if(!textures.TryGetValue(name,out var image) || image.As<Texture2D>() is not { } background)throw new ArgumentException("Missing installed minimap page.");
        using var rect=source["rect"].AsGodotArray();using var radar=source["radar"].AsGodotDictionary();using var points=source["points"].AsGodotDictionary();
        using var triangles=radar["triangles"].AsGodotArray();using var table=points["table"].AsGodotArray();
        var minimap=new WorldMapMinimap
        {
            Name="WorldMapMinimap",_field=field,_world=world,_background=background,
            _rect=new(rect[0].AsSingle(),rect[1].AsSingle(),rect[2].AsSingle(),rect[3].AsSingle()),
            _radarOrigin=Pair(radar["origin"]),_divisors=Pair(radar["divisors"]),_radarColor=Rgb(radar["color"]),
            _pointOrigin=Pair(points["origin"]),_movingOrigin=Pair(points["moving_origin"]),_pointColor=Rgb(points["color"]),_pointSize=points["size"].AsSingle(),_variable=points["variable"].AsInt32(),
            MouseFilter=MouseFilterEnum.Ignore,TextureFilter=TextureFilterEnum.Nearest
        };
        minimap._radar=new Vector2[triangles.Count][];
        for(int triangle=0;triangle<triangles.Count;triangle++)
        {
            using var corners=triangles[triangle].AsGodotArray();minimap._radar[triangle]=new Vector2[corners.Count];
            for(int corner=0;corner<corners.Count;corner++)minimap._radar[triangle][corner]=Pair(corners[corner]);
        }
        minimap._points=new Vector2[table.Count];for(int index=0;index<table.Count;index++)minimap._points[index]=Pair(table[index]);
        if(minimap._points.Length!=32 || minimap._divisors.X<=0 || minimap._divisors.Y<=0 || minimap._radar.Length==0)throw new ArgumentException("Invalid installed minimap.");
        field.ScreenLayer.AddChild(minimap);return minimap;
    }
    public override void _Ready()
    {
        _add=new CanvasItemMaterial {BlendMode=CanvasItemMaterial.BlendModeEnum.Add};
        _additive=RenderingServer.CanvasItemCreate();RenderingServer.CanvasItemSetParent(_additive,GetCanvasItem());RenderingServer.CanvasItemSetMaterial(_additive,_add.GetRid());
    }
    public override void _ExitTree()
    {
        if(_additive.IsValid){RenderingServer.FreeRid(_additive);_additive=default;}
    }
    /// <summary>Whether the map program's running draw task draws the minimap at all (the playable map's and modes 8 / 11's
    /// 80071a58 do; the flight draw 80078950 does not). Null: the playable map.</summary>
    public Func<bool>? Drawn { get; set; }
    /// <summary>80071b6c: drawn only while the campaign word +0x1842 is 0.</summary>
    public bool Shown => Visible && (Drawn?.Invoke() ?? true) && _world() is { } world && !world.WorldMap.MinimapHidden && _field.PlayerId!="";
    /// <summary>The radar centre in the 320-wide frame for the party's map position (retail 8007414c..800741bc).</summary>
    public Vector2 RadarCenter
    {
        get
        {
            var position=_field.Actors[_field.PlayerId].Position;
            int x=(int)Math.Floor(position.X*64),z=(int)Math.Floor(-position.Z*64);
            // GTE offset 0xa0 + t.x (x/315 + 0x30) = 0xd0 + x/315; offset y cancels the subtracted 8009be0c.
            return _radarOrigin+new Vector2(x/(int)_divisors.X,z/(int)_divisors.Y);
        }
    }
    public override void _Process(double delta)
    {
        // The minimap shares the dialogue layer's fitted 320x224 frame.
        var viewport=GetViewport().GetVisibleRect().Size;float shape=4f/3*_field.DialoguePixelAspect;
        var fitted=new Vector2(Math.Min(viewport.X,viewport.Y*shape),Math.Min(viewport.Y,viewport.X/shape));
        Scale=fitted/new Vector2(320,224);Position=(viewport-fitted)/2;QueueRedraw();
    }
    public override void _Draw()
    {
        if(_additive.IsValid)RenderingServer.CanvasItemClear(_additive);
        if(!Shown || _world() is not { } world)return;
        DrawTextureRect(_background,_rect,false);
        // 800742a0..800744f0: 32 bits of the variable pair, low bit first.
        uint bits=(uint)(world.Variables.Read(_variable*2,false)&0xffff)|(uint)(world.Variables.Read(_variable*2+2,false)&0xffff)<<16;
        var travel=world.WorldMap;
        for(int index=0;index<32;index++,bits>>=1)
        {
            if((bits&1)==0)continue;
            Vector2 corner=index switch
            {
                24=>_movingOrigin+new Vector2(travel.YggdrasilX/(int)_divisors.X,travel.YggdrasilZ/(int)_divisors.Y),
                25=>_movingOrigin+new Vector2(travel.DriftX/(int)_divisors.X,travel.DriftZ/(int)_divisors.Y),
                26=>_movingOrigin+new Vector2(travel.ThamesX/(int)_divisors.X,travel.ThamesZ/(int)_divisors.Y),
                _=>_pointOrigin+_points[index]
            };
            DrawRect(new(corner,new(_pointSize,_pointSize)),_pointColor);
        }
        // The radar cone points along the camera's view; its first corner is red and fades to black, added to the screen.
        var forward=-_field.Camera.GlobalBasis.Z;float angle=Mathf.Atan2(forward.X,forward.Z);float cos=Mathf.Cos(angle),sin=Mathf.Sin(angle);
        var center=RadarCenter;
        foreach(var triangle in _radar)
        {
            var corners=new Vector2[triangle.Length];var colors=new Color[triangle.Length];
            for(int corner=0;corner<triangle.Length;corner++)
            {
                var point=triangle[corner];corners[corner]=center+new Vector2(point.X*cos-point.Y*sin,point.X*sin+point.Y*cos);colors[corner]=corner==0?_radarColor:Colors.Black;
            }
            if(_additive.IsValid)RenderingServer.CanvasItemAddPolygon(_additive,corners,colors);
        }
    }
}
