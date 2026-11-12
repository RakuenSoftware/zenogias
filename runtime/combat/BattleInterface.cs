using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Display;
using Wol.Engine.Ui;
using Wol.Engine.World;
using ScreenQuad=Wol.Engine.World.FieldScene.ScreenQuad;

namespace Xeno.Combat;

public readonly record struct BattleMenuGlyph(int Glyph,Vector2 Position,int Flags);
public readonly record struct BattleLabelGlyph(int Glyph,Vector2 Position,Color Tint);

/// <summary>Original battle UI over prepared native drawings. No authored containers survive loading.</summary>
public sealed class BattleInterface : IDisposable
{
    private readonly FieldScene _scene;
    private readonly ScreenGlyphAtlas _atlas;
    private readonly BattleMenuGlyph[][] _menus=[];
    private readonly ScreenQuad?[] _names=new ScreenQuad?[1280],_portraits=new ScreenQuad?[11],_itemNames=new ScreenQuad?[48],_itemDescriptions=new ScreenQuad?[48],_itemLabels=new ScreenQuad?[32],_quantities=new ScreenQuad?[9];
    private readonly ScreenQuad?[,,] _abilities=new ScreenQuad?[2,11,16];
    private readonly ScreenQuad?[,,] _techniqueNames=new ScreenQuad?[2,38,16];
    private readonly ScreenQuad?[,,,] _techniqueDescriptions=new ScreenQuad?[2,38,16,2];
    private readonly ScreenQuad?[,] _optionNames=new ScreenQuad?[38,4];
    private readonly ScreenQuad?[,,] _optionDescriptions=new ScreenQuad?[38,4,2];
    private readonly Texture2D?[] _bars=new Texture2D?[4];
    private readonly int[] _descriptors=new int[48];
    private readonly BattleLabelGlyph[] _summary=[],_progress=[];
    private readonly ScreenQuad[] _headings=[];
    private readonly ScreenQuad? _learned,_techniqueSlash;
    private readonly Color _windowColor;
    private readonly CanvasItemMaterial.BlendModeEnum _windowBlend;
    private readonly bool _result;
    private readonly List<ScreenQuad> _drawings=new(512),_rasters=new(256),_fills=new(4);
    private bool _invalid;
    private readonly int[] _partyColumns=[],_partyOffsets=[];
    /// <summary>The columns start at 800c3068 (<see cref="BattlePartyWindow.Columns"/>, on foot and mounted); a converted
    /// document holds only the mounted part from 800c3076 (<see cref="GearPartyWindow"/>).</summary>
    private readonly bool _footRows;
    private readonly CockpitGlyph[] _cockpitGlyphs=new CockpitGlyph[GearCockpit.Capacity];
    private GearCommandPanel? _panel;
    /// <summary>80088b80's state for this battle, on its own generator (never <c>XenoWorld.RandomSeed</c>).</summary>
    private readonly GearCockpitDecoration _decoration=new();
    private long _panelTurn=-1;
    private readonly PartyWindowSprite[] _timeLabels=new PartyWindowSprite[3*BattlePartyWindow.TimeLabelGlyphs];
    private readonly PartyWindowGlyph[] _partyGlyphs=new PartyWindowGlyph[3*BattlePartyWindow.RowGlyphs],_fuelGlyphs=new PartyWindowGlyph[GearFuelLine.Capacity];
    public int MenuQuadCapacity { get; }
    public int PartyQuadCapacity { get; }
    public int FuelQuadCapacity { get; }
    public int DamageQuadCapacity { get; }
    public int ItemQuadCapacity { get; }

    /// <summary>Everything the interface binds at load, from either source: the glyph atlas (which owns every texture), the
    /// raster labels by name, the window style and the layout tables (combat) or the result screen's fixed pieces.</summary>
    private sealed record Source(ScreenGlyphAtlas Atlas,IReadOnlyList<(string Name,Texture2D Texture,Vector2 Size)> Names,Color WindowColor,CanvasItemMaterial.BlendModeEnum WindowBlend,
        BattleMenuGlyph[][] Menus,int[]? Descriptors,int[]? PartyColumns,int[]? PartyOffsets,bool FootRows,bool Result,IReadOnlyList<(int Id,Texture2D Texture,Vector2 Size)> Portraits,
        BattleLabelGlyph[] Summary,BattleLabelGlyph[] Progress,Texture2D[] Bars,IReadOnlyList<(string Name,Vector2 Position)> Headings);

    /// <summary>The interface of a converted install (reference pipeline): its document and the textures it names.</summary>
    public BattleInterface(FieldScene scene,JsonElement source,IReadOnlyDictionary<string,string> assets,Func<string,TextureScaling>? scaling=null):this(scene,FromDocument(source,assets,scaling)) {}
    /// <summary>The interface decoded from the disc at battle load (<see cref="Xeno.Disc.BattleInterfaceSource"/>).</summary>
    public BattleInterface(FieldScene scene,Xeno.Disc.BattleInterfaceData data):this(scene,FromDisc(data)) {}

    private static Source FromDocument(JsonElement source,IReadOnlyDictionary<string,string> assets,Func<string,TextureScaling>? scaling)
    {
        if (source.GetProperty("schema").GetInt32()!=1) throw new ArgumentException("Unsupported original battle interface schema.");
        var extra=new List<string>();
        if (source.TryGetProperty("progress_bars",out var bars)) foreach (var bar in bars.EnumerateObject()) extra.Add(bar.Value.GetString()!);
        var atlas=new ScreenGlyphAtlas(source,assets,extra,scaling);
        try
        {
            var names=new List<(string,Texture2D,Vector2)>();
            if(source.TryGetProperty("names",out var labels))foreach (var label in labels.EnumerateObject())
            {
                var size=label.Value.GetProperty("size");names.Add((label.Name,atlas.Textures[label.Value.GetProperty("texture").GetString()!],new(size[0].GetSingle(),size[1].GetSingle())));
            }
            var color=Colors.White;var blend=CanvasItemMaterial.BlendModeEnum.Mix;
            if(source.TryGetProperty("window_style",out var style))
            {
                var channels=style.GetProperty("color");color=new(channels[0].GetSingle(),channels[1].GetSingle(),channels[2].GetSingle(),channels[3].GetSingle());
                blend=style.GetProperty("blend").GetString() switch { "mix"=>CanvasItemMaterial.BlendModeEnum.Mix,"add"=>CanvasItemMaterial.BlendModeEnum.Add,"subtract"=>CanvasItemMaterial.BlendModeEnum.Sub,_=>throw new ArgumentException("Unknown original window blend.") };
            }
            BattleMenuGlyph[][] menus=[];int[]? descriptors=null,columns=null,offsets=null;
            if (source.TryGetProperty("menus",out var menuSource))
            {
                var states=menuSource.GetProperty("states");menus=new BattleMenuGlyph[states.GetArrayLength()][];
                for (int page=0;page<menus.Length;page++)
                {
                    var state=states[page];var rows=new List<BattleMenuGlyph>();
                    for (int batch=0;batch<2;batch++)
                    {
                        if (state.GetProperty("batches")[batch].GetInt32()==255) break;
                        string layout=state.GetProperty("layouts")[batch].GetInt32().ToString(CultureInfo.InvariantCulture);
                        foreach (var row in menuSource.GetProperty("layouts").GetProperty(layout).EnumerateArray())
                        {
                            var position=row.GetProperty("position");rows.Add(new(row.GetProperty("glyph").GetInt32(),new(position[0].GetSingle(),position[1].GetSingle()),row.GetProperty("flags").GetInt32()));
                        }
                    }
                    menus[page]=rows.ToArray();
                }
                var table=source.GetProperty("items").GetProperty("descriptors");descriptors=new int[table.GetArrayLength()];
                for (int item=0;item<descriptors.Length;item++) descriptors[item]=table[item].GetInt32();
            }
            if (source.TryGetProperty("party_window",out var party))
            {
                columns=party.GetProperty("hp_columns").EnumerateArray().Select(v=>v.GetInt32()).ToArray();offsets=party.GetProperty("offsets").EnumerateArray().Select(v=>v.GetInt32()).ToArray();
            }
            bool result=source.TryGetProperty("portraits",out var portraits);
            var faces=new List<(int,Texture2D,Vector2)>();BattleLabelGlyph[] summary=[],progress=[];var barTextures=new Texture2D[result?4:0];var headings=new List<(string,Vector2)>();
            if (result)
            {
                foreach (var portrait in portraits.EnumerateObject())
                {
                    var size=portrait.Value.GetProperty("size");faces.Add((int.Parse(portrait.Name,CultureInfo.InvariantCulture),atlas.Textures[portrait.Value.GetProperty("texture").GetString()!],new(size[0].GetSingle(),size[1].GetSingle())));
                }
                foreach (string name in new[]{"summary_labels","progress_labels"})
                {
                    var table=source.GetProperty(name);var glyphs=new BattleLabelGlyph[table.GetArrayLength()];int index=0;
                    foreach (var label in table.EnumerateArray())
                    {
                        var position=label.GetProperty("position");var tint=Colors.White;
                        if (label.TryGetProperty("color",out var channels)) tint=new(channels[0].GetSingle(),channels[1].GetSingle(),channels[2].GetSingle(),channels[3].GetSingle());
                        glyphs[index++]=new(label.GetProperty("glyph").GetInt32(),new(position[0].GetSingle(),position[1].GetSingle()),tint);
                    }
                    if (name=="summary_labels") summary=glyphs;else progress=glyphs;
                }
                for (int index=0;index<4;index++) barTextures[index]=atlas.Textures[bars.GetProperty(index.ToString(CultureInfo.InvariantCulture)).GetString()!];
                foreach (var heading in source.GetProperty("reward_headings").EnumerateArray())
                {
                    var position=heading.GetProperty("position");headings.Add((heading.GetProperty("name").GetString()!,new(position[0].GetSingle(),position[1].GetSingle())));
                }
            }
            return new(atlas,names,color,blend,menus,descriptors,columns,offsets,false,result,faces,summary,progress,barTextures,headings);
        }
        catch { atlas.Dispose();throw; }
    }

    private static Source FromDisc(Xeno.Disc.BattleInterfaceData data)
    {
        var textures=new Dictionary<string,Texture2D>(StringComparer.Ordinal);
        Texture2D Upload(string key,Xeno.Disc.RgbaImage image)
        {
            using var picture=Image.CreateFromData(image.Width,image.Height,false,Image.Format.Rgba8,image.Pixels);
            var texture=ImageTexture.CreateFromImage(picture);texture.ResourceName=key;textures.Add(key,texture);return texture;
        }
        try
        {
            foreach (var (key,image) in data.Textures) Upload(key,image);
            var glyphs=new ScreenQuad[]?[data.Glyphs.Length];
            for (int id=0;id<glyphs.Length;id++)
                if (data.Glyphs[id] is { } quads) glyphs[id]=quads.Select(q=>new ScreenQuad(q.Texture==null?null:textures[q.Texture],new(q.X,q.Y),new(q.Width,q.Height),Colors.White,q.FlipX,q.FlipY)).ToArray();
            var names=data.Names.Select(pair=>(pair.Key,Upload("names."+pair.Key,pair.Value),new Vector2(pair.Value.Width,pair.Value.Height))).ToList();
            var faces=new List<(int,Texture2D,Vector2)>();
            for (int id=0;id<data.Portraits.Length;id++) if (data.Portraits[id] is { } face) faces.Add((id,Upload("portrait."+id,face),new Vector2(face.Width,face.Height)));
            var bars=data.ProgressBars.Select((bar,index)=>Upload("bar."+index,bar)).ToArray();
            static BattleLabelGlyph[] Labels(Xeno.Disc.InterfaceLabel[] labels)=>labels.Select(l=>new BattleLabelGlyph(l.Glyph,new(l.X,l.Y),new(l.Red,l.Green,l.Blue,l.Alpha))).ToArray();
            var menus=data.Menus.Select(page=>page.Select(row=>new BattleMenuGlyph(row.Glyph,new(row.X,row.Y),row.Flags)).ToArray()).ToArray();
            var atlas=new ScreenGlyphAtlas(glyphs,textures);
            var (r,g,b)=data.WindowColor;
            return new(atlas,names,new(r/255f,g/255f,b/255f,1),CanvasItemMaterial.BlendModeEnum.Sub,menus,data.Result?null:data.Descriptors,data.Result?null:data.PartyColumns,data.Result?null:data.PartyOffsets,true,data.Result,faces,
                Labels(data.SummaryLabels),Labels(data.ProgressLabels),bars,data.RewardHeadings.Select(h=>(h.Name,new Vector2(h.X,h.Y))).ToList());
        }
        catch { foreach (var texture in textures.Values) texture.Dispose();throw; }
    }

    private BattleInterface(FieldScene scene,Source source)
    {
        _scene=scene;_atlas=source.Atlas;
        try
        {
            _result=source.Result;var named=new Dictionary<string,ScreenQuad>(StringComparer.Ordinal);
            foreach (var (name,texture,size) in source.Names)
            {
                var quad=new ScreenQuad(texture,Vector2.Zero,size,Colors.White);named[name]=quad;
                if (int.TryParse(name,NumberStyles.None,CultureInfo.InvariantCulture,out int id)) { if ((uint)id>=1280) throw new ArgumentException("Invalid original raster label identity.");_names[id]=quad;continue; }
                var parts=name.Split('.');
                if (parts.Length==3 && parts[0]=="item")
                {
                    id=int.Parse(parts[2],CultureInfo.InvariantCulture);
                    var table=parts[1] switch { "name"=>_itemNames,"description"=>_itemDescriptions,"label"=>_itemLabels,_=>throw new ArgumentException("Unknown original item label.") };
                    if ((uint)id>=table.Length) throw new ArgumentException("Invalid original item label index.");table[id]=quad;
                }
                else if(name=="technique.label.slash")_techniqueSlash=quad;
                else if(parts.Length==5 && parts[0]=="technique")
                {
                    int form=int.Parse(parts[2],CultureInfo.InvariantCulture),identity=int.Parse(parts[3],CultureInfo.InvariantCulture),ability=int.Parse(parts[4],CultureInfo.InvariantCulture);
                    if((uint)form>=2 || (uint)identity>=38 || (uint)ability>=16)throw new ArgumentException("Invalid original technique label.");
                    if(parts[1]=="name")_techniqueNames[form,identity,ability]=quad;
                    else if(parts[1] is "description0" or "description1")_techniqueDescriptions[form,identity,ability,parts[1][^1]-'0']=quad;
                    else throw new ArgumentException("Unknown original technique text.");
                }
                else if(parts.Length==4 && parts[0]=="option")
                {
                    int gear=int.Parse(parts[2],CultureInfo.InvariantCulture),option=int.Parse(parts[3],CultureInfo.InvariantCulture);
                    if((uint)gear>=38 || (uint)option>=4)throw new ArgumentException("Invalid original Special Option label.");
                    if(parts[1]=="name")_optionNames[gear,option]=quad;
                    else if(parts[1] is "description0" or "description1")_optionDescriptions[gear,option,parts[1][^1]-'0']=quad;
                    else throw new ArgumentException("Unknown original Special Option text.");
                }
                else if (parts.Length==4 && parts[0]=="ability")
                {
                    int kind=int.Parse(parts[1],CultureInfo.InvariantCulture),character=int.Parse(parts[2],CultureInfo.InvariantCulture),ability=int.Parse(parts[3],CultureInfo.InvariantCulture);
                    if ((uint)kind>=2 || (uint)character>=11 || (uint)ability>=16) throw new ArgumentException("Invalid original ability label.");_abilities[kind,character,ability]=quad;
                }
                else if (parts.Length==2 && parts[0]=="quantity") { id=int.Parse(parts[1],CultureInfo.InvariantCulture);if ((uint)id>=9) throw new ArgumentException("Invalid result quantity label.");_quantities[id]=quad; }
                else if (name=="heading.learned") _learned=quad;
                else if (name is not ("heading.items" or "heading.gold")) throw new ArgumentException("Unbound original battle raster label: "+name);
            }
            _windowColor=source.WindowColor;_windowBlend=source.WindowBlend;_menus=source.Menus;
            if (source.Descriptors is { } descriptors) { if (descriptors.Length!=48) throw new ArgumentException("Invalid original consumable descriptor count.");descriptors.CopyTo(_descriptors,0); }
            if (source.PartyColumns is { } columns && source.PartyOffsets is { } offsets)
            {
                if (columns.Length!=(source.FootRows?BattlePartyWindow.Columns:GearPartyWindow.HpColumns) || offsets.Length!=GearPartyWindow.LayoutOffsets) throw new ArgumentException("Invalid original party window columns.");
                _partyColumns=columns;_partyOffsets=offsets;_footRows=source.FootRows;
            }
            int largestGlyph=0;foreach (var glyph in _atlas.Glyphs) if (glyph!=null) largestGlyph=Math.Max(largestGlyph,glyph.Length);
            PartyQuadCapacity=(_partyGlyphs.Length+_timeLabels.Length)*largestGlyph;FuelQuadCapacity=GearCockpit.Capacity*largestGlyph;
            DamageQuadCapacity=7*largestGlyph;
            ItemQuadCapacity=34*largestGlyph+56;_drawings.EnsureCapacity(ItemQuadCapacity);
            foreach (var menu in _menus)
            {
                int count=0;foreach (var row in menu) count+=row.Glyph>=0x4000?largestGlyph:_atlas.Glyphs[row.Glyph]?.Length??0;
                MenuQuadCapacity=Math.Max(MenuQuadCapacity,count);
            }
            if (_result)
            {
                foreach (var (id,texture,size) in source.Portraits)
                {
                    if ((uint)id>=11) throw new ArgumentException("Invalid result portrait identity.");
                    _portraits[id]=new(texture,Vector2.Zero,size,Colors.White);
                }
                _summary=source.Summary;_progress=source.Progress;
                if (source.Bars.Length!=4) throw new ArgumentException("The result screen needs four progression bars.");
                for (int index=0;index<4;index++) _bars[index]=source.Bars[index];
                _headings=new ScreenQuad[source.Headings.Count];int next=0;
                foreach (var (name,position) in source.Headings)
                {
                    if (!named.TryGetValue(name,out var label)) throw new ArgumentException("Missing original reward heading: "+name);
                    _headings[next++]=label with { Offset=position };
                }
            }
        }
        catch { Dispose();throw; }
    }

    public Error DrawMenu(string key,int page,ReadOnlySpan<int> mapping,int disabled)
    {
        if (_result || (uint)page>=_menus.Length || mapping.Length!=28 || (uint)disabled>65535) return Error.InvalidParameter;
        foreach (int value in mapping) if ((uint)value>255) return Error.InvalidParameter;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        foreach (var row in _menus[page])
        {
            int glyph=row.Glyph,flags=row.Flags;if (glyph>=0x4000) { if ((uint)(glyph&255)>=mapping.Length) return Error.InvalidData;glyph=mapping[glyph&255];if (glyph==255) continue; }
            int shade=(flags&255)/2;if (flags>0x1fff) shade=(disabled&(0x8000>>(flags&15)))!=0?0x10:(flags&0xf0)/2;
            float brightness=shade==0?1:shade/128f;
            _invalid|=_atlas.AppendGlyph(_drawings,glyph,row.Position,new(brightness,brightness,brightness,1))!=Error.Ok;
        }
        return Render(key,Vector2.Zero);
    }
    /// <summary>
    /// The party window rows (800742a0) of every filled slot: from a disc interface both forms (<see cref="BattlePartyWindow.AppendRows"/>:
    /// on foot HP / maximum HP and the AP stock, mounted Gear HP and fuel), from a converted document the mounted rows only
    /// (<see cref="GearPartyWindow"/>). The AP-or-fuel selector (work+853dh+slot*1e4h) is taken as 2 for a mounted member
    /// (80082784 stores 2 when a member boards) and 1 on foot; its battle-start value is not established in the overlay.
    /// </summary>
    public Error DrawPartyWindow(string key,BattleState battle)
    {
        if (_result) return Error.InvalidParameter;
        int count=0,layout=GearPartyWindow.Layout(battle);bool any=false;
        for (int slot=0;slot<3;slot++)
        {
            var member=battle[slot];if (!member.Filled || !member.Mounted && !_footRows) continue;
            if (_partyColumns.Length==0) return Error.FileMissingDependencies;
            any=true;var gear=member.Character.Gear;
            if (_footRows)
            {
                if (!BattlePartyWindow.AppendRows(_partyGlyphs,ref count,_partyColumns,_partyOffsets,layout,slot,member.Mounted,member.Mounted?2:1,member.Mounted?gear.Hp:member.Hp,member.Mounted?gear.MaxHp:member.MaxHp,member.Character.ApStock,gear.Fuel)) return Error.InvalidData;
            }
            else if (!GearPartyWindow.Append(_partyGlyphs,ref count,_partyColumns,_partyOffsets,layout,slot,gear.Hp,gear.MaxHp,gear.Fuel)) return Error.InvalidData;
        }
        if (!any) { _scene.HideScreenQuads(key);return Error.Ok; }
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        // 80073538 state 0: the "Time" label of every slot that is not taking its turn (8008023c / 800809a0).
        int labels=0;
        for(int slot=0;slot<3;slot++)
        {
            var member=battle[slot];if(!member.Filled || !member.Mounted && !_footRows || battle.Cycle.Stage==TurnStage.Active && battle.Cycle.Slot==slot)continue;
            if(!BattlePartyWindow.AppendTimeLabel(_timeLabels,ref labels,_partyOffsets,layout,slot))return Error.InvalidData;
        }
        for(int index=0;index<labels;index++)
        {
            var sprite=_timeLabels[index];if((uint)sprite.Glyph>=_atlas.Glyphs.Length || _atlas.Glyphs[sprite.Glyph] is not { } quads)return Error.FileMissingDependencies;
            // 80076a10 full size (scale 1000h), 80076a6c half size (800h); 80076c34 greys the shadow glyph to 40h, semi-transparent.
            float scale=sprite.Scale/4096f;var tint=sprite.Shadow?new Color(.5f,.5f,.5f,.5f):Colors.White;
            foreach(var quad in quads)_drawings.Add(quad with {Offset=new Vector2(sprite.X,sprite.Y)+quad.Offset*scale,Size=quad.Size*scale,Tint=tint});
        }
        for (int index=0;index<count;index++)
        {
            var glyph=_partyGlyphs[index];
            // 80072938 shades the HP prims: (80h,80h,0) at level 1, (80h,0,0) at level 2.
            var tint=glyph.Shade switch { 1=>new Color(1,1,0,1),2=>new Color(1,0,0,1),_=>Colors.White };
            _invalid|=_atlas.AppendGlyph(_drawings,glyph.Glyph,new(glyph.X,glyph.Y),tint)!=Error.Ok;
        }
        return Render(key,Vector2.Zero);
    }
    /// <summary>
    /// The Gear cockpit of 80074ab8 while a mounted player (not character 7) takes a turn: the command panel latched at the
    /// turn setup (8009a2d4 -> 80089af8, see <see cref="GearCommandPanel"/>) and the fuel line (<see cref="GearFuelLine"/>).
    /// <paramref name="shown"/> is work2 +c7h (until the command phase closes), <paramref name="decorated"/> +adh (until the
    /// first action commit 80085c88). The decoration 80088b80 (<see cref="GearCockpitDecoration"/>) is reset at the turn
    /// setup (8007fec4) and advanced each decorated frame before 80074ab8 draws, as 80076418 does, but on its own
    /// generator: retail rolls the battle seed here, which would make battle results depend on menu time.
    /// </summary>
    public Error DrawFuelLine(string key,BattleState battle,bool shown,bool decorated,bool advancedDeathblows)=>DrawFuelLine(key,battle,battle.Cycle.Slot,shown,decorated,advancedDeathblows);
    /// <summary>The same for the cockpit of <paramref name="slot"/> (the turn's, or one a battle event opened).</summary>
    public Error DrawFuelLine(string key,BattleState battle,int slot,bool shown,bool decorated,bool advancedDeathblows)
    {
        if (_result) return Error.InvalidParameter;
        if (!shown || !GearFuelLine.Visible(battle,slot)) { _scene.HideScreenQuads(key);_panelTurn=-1;return Error.Ok; }
        var actor=battle[slot];var gear=actor.Character.Gear;int count=0;
        // An event's cockpit (8007ff14 from op 42) latches once when it opens; a turn's once per turn.
        long latch=battle.EventCockpit>=0?-2-battle.EventCockpit:battle.Cycle.Requested;
        if(_panelTurn!=latch || _panel==null)
        {
            // 8007ff14 -> 8009a2d4 latches the values once per turn from the encounter's Gear record (800ccce8+slot*170h+a4h),
            // whose +3f and +98 the initializer folded (80097d5c).
            if(gear.Hp<0 || gear.Hp>uint.MaxValue || gear.MaxHp<0 || gear.MaxHp>uint.MaxValue)return Error.InvalidData;
            if(!GearCommandPanel.Latch(out var values,slot,gear.Status7c,gear.Status80,(int)gear.Fuel,(int)gear.MaxFuel,gear.EngineOutput,XenogearsCombatRules.GearPowerScale(actor),gear.PowerTrait0,gear.PowerTrait2,actor.Character.CommandLoadout,XenogearsCombatRules.GearAgility(actor),actor.GearDefenceLoss,(uint)gear.Hp,(uint)gear.MaxHp,actor.HyperGauge,advancedDeathblows,actor.Character.Level,gear.Id,actor.AttackLevel)
                || !GearCommandPanel.TryBuild(values,out var panel))return Error.InvalidData;
            _panel=panel;_panelTurn=latch;_decoration.BeginTurn();
        }
        if(decorated)_decoration.Update();
        if (!GearFuelLine.Append(_fuelGlyphs,ref count,gear.Fuel,gear.MaxFuel)) return Error.InvalidData;
        int drawn=0;if(!GearCockpit.Append(_cockpitGlyphs,ref drawn,true,decorated,_panel,_fuelGlyphs.AsSpan(0,count),_decoration))return Error.InvalidData;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        // Render() paints the list back to front; the cockpit list is already in paint order.
        for (int index=drawn-1;index>=0;index--)
        {
            var glyph=_cockpitGlyphs[index];int first=_drawings.Count;
            _invalid|=_atlas.AppendGlyph(_drawings,glyph.Glyph,new(glyph.X,glyph.Y),Colors.White)!=Error.Ok;
            // 80076b68 additive, 80076bf0 subtractive.
            if(glyph.Blend!=0)for(int quad=first;quad<_drawings.Count;quad++)_drawings[quad]=_drawings[quad] with {Blend=glyph.Blend==1?CanvasItemMaterial.BlendModeEnum.Add:CanvasItemMaterial.BlendModeEnum.Sub};
        }
        return Render(key,Vector2.Zero);
    }
    public Error DrawAttackName(int slot,int name,bool visible=true)
    {
        if (_result || slot is <1 or >8 || (uint)name>=256) return Error.InvalidParameter;
        string key=_nameKeys[slot-1];if (!visible) { _scene.HideScreenQuads(key);return Error.Ok; }
        if (_names[name] is not { } label) return Error.FileMissingDependencies;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        _rasters.Add(label with { Offset=new(154-(int)label.Size.X/2,202) });return Render(key,Vector2.Zero);
    }
    private static readonly string[] _nameKeys=["battle.attack_name.1","battle.attack_name.2","battle.attack_name.3","battle.attack_name.4","battle.attack_name.5","battle.attack_name.6","battle.attack_name.7","battle.attack_name.8"];

    public Error DrawDamage(string key,string actor,int kind,uint amount,Vector2 offset,Color tint)
    {
        if (_result || (uint)kind>11 || amount>=65535) return Error.InvalidParameter;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        if (kind==4) _invalid|=_atlas.AppendGlyph(_drawings,0x7c,offset+new Vector2(-20,-16),tint)!=Error.Ok;
        else
        {
            int count=1;for (uint value=amount;value>=10;value/=10) count++;
            float x=-4*count;
            if (kind is 1 or 3) { _invalid|=_atlas.AppendGlyph(_drawings,0x80,offset+new Vector2(x,-16),tint)!=Error.Ok;x+=32; }
            else if (kind is 10 or 11) _invalid|=_atlas.AppendGlyph(_drawings,kind==10?0x7f:0x91,offset+new Vector2(x,0),tint)!=Error.Ok;
            _invalid|=_atlas.AppendNumber(_drawings,amount,0x72,offset+new Vector2(x+10*(count-1),-16),10,tint)!=Error.Ok;
        }
        return Render(key,null,actor);
    }
    public Error DrawItems(string key,ReadOnlySpan<int> order,InventoryState inventory,int cursor,int scroll,int pointer,ReadOnlySpan<bool> presentable=default)
    {
        if (_result || !presentable.IsEmpty && presentable.Length!=48 || order.Length!=48 || (uint)cursor>15 || (uint)scroll>16 || (uint)pointer>4) return Error.InvalidParameter;
        foreach (int item in order) if ((uint)item>=48) return Error.InvalidParameter;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        for (int cell=0;cell<16;cell++)
        {
            int item=order[2*scroll+cell];if (item==0) continue;int quantity=inventory.Quantity(item);if ((uint)quantity>99 || _itemNames[item] is not { } name) return Error.InvalidData;
            var point=new Vector2(48+132*(cell&1),96+13*(cell/2));_rasters.Add(name with { Offset=point,Tint=presentable.IsEmpty || presentable[item]?name.Tint:new Color(.4f,.4f,.4f,name.Tint.A) });
            _invalid|=_atlas.AppendNumber(_rasters,(uint)quantity,0,point+new Vector2(112,0),8,Colors.White,_itemLabels.AsSpan(0,10))!=Error.Ok;
        }
        int selected=order[2*scroll+cursor];
        if (selected!=0)
        {
            int quantity=inventory.Quantity(selected);if (_itemNames[selected] is not { } name || (uint)quantity>99) return Error.InvalidData;
            _rasters.Add(name with { Offset=new(24,51) });
            _invalid|=_atlas.AppendNumber(_rasters,(uint)quantity,0,new(140,51),8,Colors.White,_itemLabels.AsSpan(0,10))!=Error.Ok;
            if (_itemDescriptions[selected] is { } description) _rasters.Add(description with { Offset=new(48,66) });
            int descriptor=_descriptors[selected],mode=descriptor&15;if (mode>2) return Error.InvalidData;
            if (_itemLabels[(descriptor&0x4000)!=0?19:(descriptor&0x1000)!=0?17:18] is not { } target || _itemLabels[mode==0?22:mode==1?23:31] is not { } kind) return Error.FileMissingDependencies;
            _rasters.Add(target with { Offset=new(168,51) });_rasters.Add(kind with { Offset=new(208,51) });
        }
        _invalid|=_atlas.AppendGlyph(_drawings,0xe0+pointer,new(42+130*(cursor&1),99+13*(cursor/2)),Colors.White)!=Error.Ok;
        for (int index=0;index<9;index++) _invalid|=_atlas.AppendGlyph(_drawings,0x66,new(32,100+8*index+2*scroll),Colors.White)!=Error.Ok;
        DrawWindow(32,88,280,120,0x4a);DrawWindow(16,44,296,40,0x4a);return Render(key,Vector2.Zero);
    }
    public Error DrawTechniques(string key,BattleEncounter encounter)
    {
        var state=encounter.State;var selection=state.Selection;var actor=state[state.Cycle.Slot];
        int form=actor.Mounted?1:0,identity=actor.Mounted?actor.Character.Gear.Id:actor.Character.Id;
        if(_result || (uint)identity>=38 || (uint)selection.Cursor>=12 || (uint)selection.Scroll>2)return Error.InvalidParameter;
        int learned=actor.Mounted?actor.Character.Abilities3:actor.Character.Abilities1;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        for(int cell=0;cell<12;cell++)
        {
            int ability=selection.Scroll*2+cell;if((learned&(0x8000>>ability))==0)continue;
            if(_techniqueNames[form,identity,ability] is not { } name)return Error.FileMissingDependencies;
            var point=new Vector2(48+132*(cell&1),72+13*(cell/2));
            _rasters.Add(name with {Offset=point,Tint=encounter.TechniqueAvailable(ability)?Colors.White:new Color(.4f,.4f,.4f,1)});
            if(encounter.Techniques[ability] is { } technique)_invalid|=_atlas.AppendNumber(_rasters,(uint)technique.Cost,0,point+new Vector2(112,0),8,Colors.White,_itemLabels.AsSpan(0,10))!=Error.Ok;
        }
        int selected=selection.Scroll*2+selection.Cursor;
        if((learned&(0x8000>>selected))!=0)
        {
            if(_techniqueNames[form,identity,selected] is { } name)_rasters.Add(name with {Offset=new(48,48)});
            for(int line=0;line<2;line++)if(_techniqueDescriptions[form,identity,selected,line] is { } description)_rasters.Add(description with {Offset=new(48,166+13*line)});
        }
        _invalid|=_atlas.AppendGlyph(_drawings,0xe0+selection.Pointer,new(42+130*(selection.Cursor&1),75+13*(selection.Cursor/2)),Colors.White)!=Error.Ok;
        _invalid|=_atlas.AppendNumber(_rasters,(uint)actor.Character.Ep,0,new(268,198),8,Colors.White,_itemLabels.AsSpan(0,10))!=Error.Ok;
        if(_techniqueSlash is not { } slash || _itemLabels[15] is not { } epLabel)return Error.FileMissingDependencies;
        _rasters.Add(slash with {Offset=new(276,198)});_rasters.Add(epLabel with {Offset=new(236,198)});
        _invalid|=_atlas.AppendNumber(_rasters,(uint)actor.Character.MaxEp,0,new(292,198),8,Colors.White,_itemLabels.AsSpan(0,10))!=Error.Ok;
        DrawWindow(32,48,280,112,0x4a);DrawWindow(32,160,280,56,0x4a);return Render(key,Vector2.Zero);
    }
    /// <summary>
    /// The Special Options modal of 8008cfb8: windows (8008f8f4) at (116,160,172,56), (132,76,156,80) and (28,160,80,24);
    /// 800930ac's list sprite at (148,84) shows each listed entry's name (80033a8c Gear*4+i) two rows into its 16-pixel
    /// row and its fuel at (252,84) in four 8-pixel digit cells (800c3e5c images; leading zeros blank, the ones digit
    /// only for a listed entry); 80090b90's cursor glyph E0h+pointer at (8Ch, 58h+16*cursor). For a listed entry under
    /// the cursor 800939cc adds its name at (124,166), the target and range icons of its descriptor (800d2f68 entries
    /// 9/8/7 and Ch/Dh/15h, as in the Item header) at (36,166) and (72,166), and its two text lines at (136,182) and
    /// (136,198).
    /// </summary>
    public Error DrawSpecialOptions(string key,BattleEncounter encounter)
    {
        var state=encounter.State;var selection=state.Selection;var actor=state[state.Cycle.Slot];var options=encounter.SpecialOptions;
        int gear=actor.Character.Gear.Id;
        if(_result || options.Length!=GearSpecialOptions.Count || (uint)gear>=38 || (uint)selection.Cursor>=GearSpecialOptions.Count || (uint)selection.Pointer>4)return Error.InvalidParameter;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        for(int option=0;option<GearSpecialOptions.Count;option++)
        {
            bool listed=encounter.SpecialOptionListed(option);if(!listed)continue;
            int cost=options[option]!.Value.Cost,y=86+16*option;if((uint)cost>9999)return Error.InvalidData;
            if(_optionNames[gear,option] is { } name)_rasters.Add(name with {Offset=new(148,y)});
            bool started=false;
            for(int cell=0,power=1000;cell<4;cell++,power/=10)
            {
                int digit=cost/power%10;if(digit==0 && !started && cell<3)continue;
                started=true;if(_itemLabels[digit] is not { } image)return Error.FileMissingDependencies;
                _rasters.Add(image with {Offset=new(252+8*cell,y)});
            }
        }
        if(encounter.SpecialOptionListed(selection.Cursor))
        {
            var entry=options[selection.Cursor]!.Value;int descriptor=entry.Descriptor,mode=descriptor&15;
            if(_optionNames[gear,selection.Cursor] is { } name)_rasters.Add(name with {Offset=new(124,166)});
            if(_itemLabels[(descriptor&0x4000)!=0?19:(descriptor&0x1000)!=0?17:18] is not { } target || _itemLabels[mode==1?23:mode==2?31:22] is not { } range)return Error.FileMissingDependencies;
            _rasters.Add(target with {Offset=new(36,166)});_rasters.Add(range with {Offset=new(72,166)});
            for(int line=0;line<2;line++)if(_optionDescriptions[gear,selection.Cursor,line] is { } text)_rasters.Add(text with {Offset=new(136,182+16*line)});
        }
        _invalid|=_atlas.AppendGlyph(_drawings,0xe0+selection.Pointer,new(GearSpecialOptions.CursorX,GearSpecialOptions.CursorY+GearSpecialOptions.RowHeight*selection.Cursor),Colors.White)!=Error.Ok;
        DrawWindow(116,160,172,56,0x4a);DrawWindow(132,76,156,80,0x4a);DrawWindow(28,160,80,24,0x4a);return Render(key,Vector2.Zero);
    }
    public Error DrawSummary(string key,int slot,CharacterState actor,uint displayedExp,uint gain,in BattleGrowthDelta growth,bool settled=false)
    {
        if (!_result || (uint)slot>2 || (uint)actor.Id>=11 || _portraits[actor.Id] is not { } portrait) return Error.InvalidParameter;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        foreach (var label in _summary) _invalid|=_atlas.AppendGlyph(_drawings,label.Glyph,label.Position+new Vector2(0,32*slot),label.Tint)!=Error.Ok;
        for (int index=0;index<7;index++)
        {
            long number=index switch { 0=>actor.Hp,1=>actor.MaxHp-growth.MaxHp,2=>actor.Ep,3=>actor.MaxEp-growth.MaxEp,4=>settled?actor.Level:actor.Level-growth.PhysicalLevels,5=>displayedExp,_=>gain };
            if (number<0 || number>uint.MaxValue) return Error.InvalidData;
            int x=index switch { 0 or 2=>88,1 or 3=>120,4=>160,5=>232,_=>296 },y=index is 2 or 3?40:32;
            _invalid|=_atlas.AppendNumber(_drawings,(uint)number,0,new(x,y+32*slot),8,Colors.White)!=Error.Ok;
        }
        _rasters.Add(portrait with { Offset=new(20,24+32*slot) });return Render(key,Vector2.Zero);
    }
    public Error DrawRewards(string key,IReadOnlyList<RewardItem> items,uint gold,uint totalGold)
    {
        if (!_result || items.Count>8) return Error.InvalidParameter;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        for (int row=0;row<items.Count;row++)
        {
            var item=items[row];int encoded=item.Category*256+item.Item;
            if ((uint)encoded>=1280 || item.Item<=0 || item.Quantity is <1 or >8 || _quantities[item.Quantity] is not { } quantity) return Error.InvalidData;
            if (_names[encoded] is { } name) _rasters.Add(name with { Offset=new(44,48+16*row) });
            _rasters.Add(quantity with { Offset=new(148,48+16*row) });
        }
        _rasters.AddRange(_headings);
        _invalid|=_atlas.AppendNumber(_drawings,gold,0,new(256,80),8,Colors.White)!=Error.Ok;_invalid|=_atlas.AppendGlyph(_drawings,16,new(272,80),Colors.White)!=Error.Ok;
        _invalid|=_atlas.AppendNumber(_drawings,totalGold,0,new(256,96),8,Colors.White)!=Error.Ok;_invalid|=_atlas.AppendGlyph(_drawings,16,new(272,96),Colors.White)!=Error.Ok;
        for (int index=0;index<5;index++) { int glyph=index switch { 0 or 2=>29,1=>24,3=>10,_=>21 };_invalid|=_atlas.AppendGlyph(_drawings,glyph,new(184+8*index,88),Colors.White)!=Error.Ok; }
        DrawWindow(24,24,144,160,0xf0);DrawWindow(176,56,112,56,0xf0);return Render(key,Vector2.Zero);
    }
    public Error DrawNotice(string key,in AbilityNotice notice)
    {
        if (!_result || (uint)notice.Slot>2 || (uint)notice.Character>=11 || (uint)notice.Kind>=2 || (uint)notice.Ability>=16) return Error.InvalidParameter;
        if (_abilities[notice.Kind,notice.Character,notice.Ability] is not { } name || _learned is not { } learned || _portraits[notice.Character] is not { } portrait) return Error.FileMissingDependencies;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        _rasters.Add(name with { Offset=new(82,156),Tint=notice.Kind==0?new(0,1,0,1):new(1,1,0,1) });_rasters.Add(learned with { Offset=new(90+name.Size.X,156) });_rasters.Add(portrait with { Offset=new(52,152) });
        DrawWindow(40,120,232,88,0xf0);return Render(key,Vector2.Zero);
    }
    public Error DrawProgression(string key,int slot,CharacterState actor,in BattleGrowthDelta growth)
    {
        if (!_result || (uint)slot>2 || (uint)actor.Id>=11 || _portraits[actor.Id] is not { } portrait) return Error.InvalidParameter;
        _drawings.Clear();_rasters.Clear();_fills.Clear();_invalid=false;
        foreach (var label in _progress) _invalid|=_atlas.AppendGlyph(_drawings,label.Glyph,label.Position,label.Tint)!=Error.Ok;
        int maximum=0;
        for (int row=2;row<9;row++)
        {
            int value=row switch { 2=>actor.Attack,3=>actor.Hit,4=>actor.Defence,5=>actor.Evade,6=>actor.Ether,7=>actor.EtherDefence,_=>actor.Agility };
            int delta=row switch { 2=>growth.Attack,3=>growth.Hit,4=>growth.Defence,5=>growth.Evade,6=>growth.Ether,7=>growth.EtherDefence,_=>growth.Agility };maximum=Math.Max(maximum,Math.Max(value,value-delta));
        }
        _rasters.Add(portrait with { Offset=new(50,152) });
        for (int row=0;row<9;row++)
        {
            int value=row switch { 0=>checked((int)actor.MaxHp),1=>checked((int)actor.MaxEp),2=>actor.Attack,3=>actor.Hit,4=>actor.Defence,5=>actor.Evade,6=>actor.Ether,7=>actor.EtherDefence,_=>actor.Agility };
            int delta=row switch { 0=>growth.MaxHp,1=>growth.MaxEp,2=>growth.Attack,3=>growth.Hit,4=>growth.Defence,5=>growth.Evade,6=>growth.Ether,7=>growth.EtherDefence,_=>growth.Agility },prior=value-delta,y=128+row*8;
            if (value<0 || prior<0 || prior>(row==0?999:255) || value>(row==0?999:255)) return Error.InvalidData;
            _invalid|=_atlas.AppendNumber(_drawings,(uint)prior,0,new(200,y),8,Colors.White)!=Error.Ok;
            if (delta!=0)
            {
                var tint=row>=2 && delta<0?new Color(.5f,.5f,1,1):new Color(1,.5f,.5f,1);
                _invalid|=_atlas.AppendGlyph(_drawings,delta>0?0xe3:0xe5,new(216,y),tint)!=Error.Ok;
                int digits=1;for (int rest=Math.Abs(delta);rest>=10;rest/=10) digits++;
                _invalid|=_atlas.AppendNumber(_drawings,(uint)Math.Abs(delta),0,new(224+8*(digits-1),y),8,tint)!=Error.Ok;
            }
            if (row<2 || maximum==0) continue;
            int width=(prior*100/maximum)*64/100,change=(Math.Abs(delta)*100/maximum)*64/100;
            if (change>0) _rasters.Add(new(_bars[delta>0?2:3],new(120+width-(delta<0?change:0),y+2),new(change,6),Colors.White));
            if (width>0) _rasters.Add(new(_bars[0],new(120,y+2),new(width,6),Colors.White));
        }
        DrawWindow(40,120,232,88,0xf0);return Render(key,Vector2.Zero);
    }
    private void DrawWindow(int x,int y,int width,int height,int border)
    {
        _invalid|=_atlas.AppendGlyph(_drawings,border,new(x,y),Colors.White)!=Error.Ok;_invalid|=_atlas.AppendGlyph(_drawings,border+2,new(x+width-8,y),Colors.White)!=Error.Ok;
        _invalid|=_atlas.AppendGlyph(_drawings,border+5,new(x,y+height-8),Colors.White)!=Error.Ok;_invalid|=_atlas.AppendGlyph(_drawings,border+7,new(x+width-8,y+height-8),Colors.White)!=Error.Ok;
        int halfWidth=(width-16)/2,halfHeight=(height-16)/2;
        for (int half=0;half<2;half++)
        {
            _invalid|=_atlas.AppendGlyph(_drawings,border+1,new(x+8+half*halfWidth,y),Colors.White,new(halfWidth,16))!=Error.Ok;
            _invalid|=_atlas.AppendGlyph(_drawings,border+6,new(x+8+half*halfWidth,y+height-8),Colors.White,new(halfWidth,16))!=Error.Ok;
            _invalid|=_atlas.AppendGlyph(_drawings,border+3,new(x,y+8+half*halfHeight),Colors.White,new(16,halfHeight))!=Error.Ok;
            _invalid|=_atlas.AppendGlyph(_drawings,border+4,new(x+width-8,y+8+half*halfHeight),Colors.White,new(16,halfHeight))!=Error.Ok;
        }
        _fills.Add(new(null,new(x,y),new(width,height),_windowColor,Blend:_windowBlend));
    }
    private Error Render(string key,Vector2? position,string actor="")
    {
        if (_invalid) return Error.FileMissingDependencies;
        _drawings.AddRange(_rasters);_drawings.AddRange(_fills);_drawings.Reverse();return _scene.ShowScreenQuads(key,_drawings,position,actor);
    }
    public void Dispose()=>_atlas.Dispose();
}
