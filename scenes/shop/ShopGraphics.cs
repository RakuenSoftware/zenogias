using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Wol.Engine.World;
using Wol.Engine.Display;
using Wol.Engine.Ui;
using ScreenQuad=Wol.Engine.World.FieldScene.ScreenQuad;

namespace Xeno;

public readonly record struct ShopMenuEntry(int Orb,int Label);
public readonly record struct ShopMenuLayout(ShopMenuEntry[] Entries,Vector2 Origin,Vector2[] Cursors,int SelectedOrbOffset,int CursorGlyph);
public readonly record struct ShopRowLayout(Vector2 NameOrigin,Vector2 ValueOrigin,float Height,float QuantityY,int QuantityMarker,float[] QuantityX,Vector2 CursorOrigin,int[] CursorGlyphs,int FrameTicks,bool AdvanceBeforeDraw);
public readonly record struct ShopMoneyLayout(Vector2[] Origins,int Digits,float Spacing,int BuyOperator,int SellOperator,Vector2 OperatorOrigin);
public readonly record struct ShopConfirmationLayout(int[][] Text,Vector2[] Origins,int CursorGlyph,float CursorScale,Vector2 Yes,Vector2 No,Vector2 TotalOrigin,int TotalDigits,float TotalSpacing);
public readonly record struct ShopEquippedLayout(int GlyphBase,float[] PortraitX,float PortraitY,Vector2 SelectedSize,Color SelectedColor,int[] Text,Vector2[] Origins);

/// <summary>The installed menu's immutable native drawings and original layout. JSON ends at construction.</summary>
public sealed class ShopGraphics : IDisposable
{
    public ScreenQuad[][] Glyphs { get; private set; }
    public ScreenQuad?[] Names { get; }=new ScreenQuad?[768];
    public ScreenQuad?[] Prices { get; }=new ScreenQuad?[768];
    public ScreenQuad?[] SalePrices { get; }=new ScreenQuad?[768];
    public ScreenQuad?[] Descriptions { get; }=new ScreenQuad?[768];
    public bool[] EmptyDescriptions { get; }=new bool[768];
    public ScreenQuad?[] Text { get; }=new ScreenQuad?[256];
    public ScreenQuad?[] Counts { get; }=new ScreenQuad?[100];
    public ScreenQuad?[] RowCounts { get; }=new ScreenQuad?[100];
    public ScreenQuad[][] Windows { get; }=new ScreenQuad[4][];
    public ShopMenuLayout MainMenu { get; private set; }
    public ShopMenuLayout SellMenu { get; private set; }
    public ShopRowLayout BuyRows { get; private set; }
    public ShopRowLayout SellRows { get; private set; }
    public ShopMoneyLayout Money { get; private set; }
    public ShopConfirmationLayout Confirmation { get; private set; }
    public ShopEquippedLayout Equipped { get; private set; }
    public float UnavailableTint { get; private set; }
    public CanvasItemMaterial.BlendModeEnum UnavailableBlend { get; private set; }
    public Vector2 DescriptionOrigin { get; private set; }
    public int StoredLabel { get; private set; }
    public Vector2 StoredLabelOrigin { get; private set; }
    public Vector2 StoredCountOrigin { get; private set; }
    public Vector2 HeaderNameOrigin { get; private set; }
    public Vector2 HeaderPriceOrigin { get; private set; }
    private ScreenGlyphAtlas _atlas=null!;

    public ShopGraphics(JsonElement source,IReadOnlyDictionary<string,string> assets,Func<string,TextureScaling>? scaling=null)
    {
        if (source.GetProperty("schema").GetInt32()!=1) throw new ArgumentException("Unsupported original shop graphics schema.");
        try
        {
        _atlas=new(source,assets,null,scaling);var textures=_atlas.Textures;Glyphs=_atlas.Glyphs;
        foreach (var (name,table) in new[]{("names",Names),("prices",Prices),("sale_prices",SalePrices),("descriptions",Descriptions),("text",Text),("counts",Counts),("row_counts",RowCounts)})
            foreach (var entry in source.GetProperty(name).EnumerateObject())
            {
                int id=int.Parse(entry.Name,CultureInfo.InvariantCulture);if ((uint)id>=table.Length) throw new ArgumentException("Original shop label exceeds its source identity range.");
                if(name=="descriptions" && entry.Value.TryGetProperty("empty",out var empty) && empty.GetBoolean()){EmptyDescriptions[id]=true;continue;}
                var size=entry.Value.GetProperty("size");table[id]=new(textures[entry.Value.GetProperty("texture").GetString()!],Vector2.Zero,new(size[0].GetSingle(),size[1].GetSingle()),Colors.White);
            }
        foreach (string name in new[]{"main_menu","sell_menu"})
        {
            var menu=source.GetProperty(name);var origin=menu.GetProperty("origin");
            var entries=menu.GetProperty("entries").EnumerateArray().Select(static entry=>new ShopMenuEntry(entry.GetProperty("orb").GetInt32(),entry.GetProperty("label").GetInt32())).ToArray();
            var cursors=menu.GetProperty("cursors").EnumerateArray().Select(static point=>new Vector2(point[0].GetSingle(),point[1].GetSingle())).ToArray();
            var layout=new ShopMenuLayout(entries,new(origin[0].GetSingle(),origin[1].GetSingle()),cursors,menu.GetProperty("selected_orb_offset").GetInt32(),menu.GetProperty("cursor_glyph").GetInt32());
            if (entries.Length!=cursors.Length || entries.Length!=(name=="main_menu"?3:4)) throw new ArgumentException("Invalid original shop menu layout.");
            if (name=="main_menu") MainMenu=layout;else SellMenu=layout;
        }
        foreach (string name in new[]{"buy_rows","sell_rows"})
        {
            var rows=source.GetProperty(name);var origin=rows.GetProperty("name_origin");var valueOrigin=rows.GetProperty(name=="buy_rows"?"price_origin":"count_origin");var cursor=rows.GetProperty("cursor");var cursorOrigin=cursor.GetProperty("origin");
            var glyphIds=cursor.GetProperty("glyphs").EnumerateArray().Select(static value=>value.GetInt32()).ToArray();var quantity=rows.GetProperty("quantity_x").EnumerateArray().Select(static value=>value.GetSingle()).ToArray();
            var layout=new ShopRowLayout(new(origin[0].GetSingle(),origin[1].GetSingle()),new(valueOrigin[0].GetSingle(),valueOrigin[1].GetSingle()),rows.GetProperty("row_height").GetSingle(),rows.GetProperty("quantity_y").GetSingle(),rows.GetProperty("quantity_marker").GetInt32(),quantity,new(cursorOrigin[0].GetSingle(),cursorOrigin[1].GetSingle()),glyphIds,cursor.GetProperty("frame_ticks").GetInt32(),cursor.GetProperty("advance_before_draw").GetBoolean());
            if (quantity.Length!=3 || glyphIds.Length==0 || layout.FrameTicks<=0 || layout.Height<=0) throw new ArgumentException("Invalid original shop row geometry.");
            if (name=="buy_rows") BuyRows=layout;else SellRows=layout;
        }
        var buy=source.GetProperty("buy_rows");UnavailableTint=buy.GetProperty("unavailable_tint").GetSingle();UnavailableBlend=buy.GetProperty("unavailable_blend").GetString() switch { "add"=>CanvasItemMaterial.BlendModeEnum.Add,"subtract"=>CanvasItemMaterial.BlendModeEnum.Sub,"mix"=>CanvasItemMaterial.BlendModeEnum.Mix,_=>throw new ArgumentException("Invalid original shop dimming blend.") };
        var description=buy.GetProperty("description_origin");DescriptionOrigin=new(description[0].GetSingle(),description[1].GetSingle());
        var stored=buy.GetProperty("stored_label");StoredLabel=stored.GetProperty("id").GetInt32();var storedOrigin=stored.GetProperty("origin");StoredLabelOrigin=new(storedOrigin[0].GetSingle(),storedOrigin[1].GetSingle());
        var countOrigin=buy.GetProperty("stored_count_origin");StoredCountOrigin=new(countOrigin[0].GetSingle(),countOrigin[1].GetSingle());
        var sell=source.GetProperty("sell_rows");var header=sell.GetProperty("header_name_origin");HeaderNameOrigin=new(header[0].GetSingle(),header[1].GetSingle());header=sell.GetProperty("header_price_origin");HeaderPriceOrigin=new(header[0].GetSingle(),header[1].GetSingle());
        var windows=source.GetProperty("windows");var fill=windows.GetProperty("fill_color");var fillColor=new Color(fill[0].GetSingle(),fill[1].GetSingle(),fill[2].GetSingle(),fill[3].GetSingle());int page=0;
        foreach (string name in new[]{"buy","sell_items","sell_equipped","confirmation"})
        {
            var drawings=new List<ScreenQuad>();
            foreach (var box in windows.GetProperty(name).EnumerateArray())
            {
                foreach (var quad in box.GetProperty("quads").EnumerateArray())
                {
                    var offset=quad.GetProperty("offset");var size=quad.GetProperty("size");
                    drawings.Add(new(textures[quad.GetProperty("texture").GetString()!],new(offset[0].GetSingle(),offset[1].GetSingle()),new(size[0].GetSingle(),size[1].GetSingle()),Colors.White,quad.GetProperty("flip_x").GetBoolean(),quad.GetProperty("flip_y").GetBoolean()));
                }
                var origin=box.GetProperty("origin");var extent=box.GetProperty("size");drawings.Add(new(null,new(origin[0].GetSingle(),origin[1].GetSingle()),new(extent[0].GetSingle(),extent[1].GetSingle()),fillColor));
            }
            Windows[page++]=drawings.ToArray();
        }
        var money=source.GetProperty("money");var fields=money.GetProperty("fields").EnumerateArray().Select(static item=>item.GetString()).ToArray();
        if (!fields.SequenceEqual(new[]{"money_owned","money_transaction","money_result"})) throw new ArgumentException("Unbound original merchant money fields.");
        var operatorOrigin=money.GetProperty("operator_origin");var operators=money.GetProperty("operators");
        Money=new(money.GetProperty("origins").EnumerateArray().Select(static point=>new Vector2(point[0].GetSingle(),point[1].GetSingle())).ToArray(),money.GetProperty("digits").GetInt32(),money.GetProperty("spacing").GetSingle(),operators.GetProperty("buy").GetInt32(),operators.GetProperty("sell_items").GetInt32(),new(operatorOrigin[0].GetSingle(),operatorOrigin[1].GetSingle()));
        var confirmation=source.GetProperty("confirmation");var text=confirmation.GetProperty("text");var textPages=new int[4][];page=0;
        foreach (string name in new[]{"buy_confirm","buy_cancel","sell_confirm","sell_cancel"}) textPages[page++]=text.GetProperty(name).EnumerateArray().Select(static value=>value.GetInt32()).ToArray();
        var choice=confirmation.GetProperty("cursors");var yes=choice.GetProperty("yes");var no=choice.GetProperty("no");var total=confirmation.GetProperty("total_origin");
        Confirmation=new(textPages,confirmation.GetProperty("origins").EnumerateArray().Select(static point=>new Vector2(point[0].GetSingle(),point[1].GetSingle())).ToArray(),confirmation.GetProperty("cursor_glyph").GetInt32(),confirmation.GetProperty("cursor_scale").GetSingle(),new(yes[0].GetSingle(),yes[1].GetSingle()),new(no[0].GetSingle(),no[1].GetSingle()),new(total[0].GetSingle(),total[1].GetSingle()),confirmation.GetProperty("total_digits").GetInt32(),confirmation.GetProperty("total_spacing").GetSingle());
        var equipped=source.GetProperty("equipped_selector");var selectedSize=equipped.GetProperty("selected_size");var selectedColor=equipped.GetProperty("selected_color");
        Equipped=new(equipped.GetProperty("portrait_glyph_base").GetInt32(),equipped.GetProperty("portrait_x").EnumerateArray().Select(static value=>value.GetSingle()).ToArray(),equipped.GetProperty("portrait_y").GetSingle(),new(selectedSize[0].GetSingle(),selectedSize[1].GetSingle()),new(selectedColor[0].GetSingle(),selectedColor[1].GetSingle(),selectedColor[2].GetSingle(),selectedColor[3].GetSingle()),equipped.GetProperty("text").EnumerateArray().Select(static value=>value.GetInt32()).ToArray(),equipped.GetProperty("origins").EnumerateArray().Select(static point=>new Vector2(point[0].GetSingle(),point[1].GetSingle())).ToArray());
        }
        catch { Dispose();throw; }
    }
    public void Dispose() { _atlas?.Dispose(); if (_labels!=null) foreach (var texture in _labels) texture.Dispose(); _labels=null; }

    private ShopGraphics() { }

    /// <summary>
    /// The merchant drawings read from the disc (<see cref="Xeno.Disc.ShopInterfaceSource"/>) with the merchant program's
    /// layout (16/7, base 801c5000; verified there): main menu pairs 801d1f54 drawn by 801cc024 at (160,150), cursors
    /// 801d2194 / 801d21b0; sell categories 801d1f8c (801cc720); windows 801c875c (four corners, two pieces per edge, fill
    /// (104,104,104) half); money 801d2248 (801cd8d0); portraits 801d21cc (801cd5d0); confirmation text 801cb384.
    /// </summary>
    public static ShopGraphics FromDisc(Xeno.Disc.XenoDisc disc)
    {
        // The labels draw the one merchant table owner's prices (DiscMenuCatalogs); the source decodes no second copy.
        var merchants=DiscMenuCatalogs.For(disc).Merchants;var prices=new Dictionary<int,uint>();var sales=new Dictionary<int,uint>();
        foreach (var merchant in merchants) foreach (var row in merchant.Stock) prices[row.Item]=row.Price;
        for (int item=0;item<768;item++) if (merchants[0].Sale(item) is { Exists:true } sale) sales[item]=sale.Price;
        var data=Xeno.Disc.ShopInterfaceSource.Load(disc,Xeno.Disc.XenoFont.Load(disc),prices,sales);
        var textures=new Dictionary<string,Texture2D>(StringComparer.Ordinal);
        foreach (var (key,image) in data.Textures) textures[key]=FieldDiscDocument.Texture(image);
        foreach (var (key,image) in data.Averages) textures[key]=FieldDiscDocument.Texture(image);
        var glyphs=new ScreenQuad[]?[data.Glyphs.Length];
        for (int id=0;id<glyphs.Length;id++) glyphs[id]=data.Glyphs[id]?.Select(q=>new ScreenQuad(q.Texture==null?null:textures[q.Texture],new(q.X,q.Y),new(q.Width,q.Height),Colors.White,q.FlipX,q.FlipY)).ToArray();
        var graphics=new ShopGraphics();
        try
        {
            graphics._atlas=new(glyphs,textures);graphics.Glyphs=graphics._atlas.Glyphs;
            var labelTextures=new List<Texture2D>();
            void Labels(string group,ScreenQuad?[] table)
            {
                if (!data.Labels.TryGetValue(group,out var entries)) return;
                foreach (var (id,image) in entries) { var texture=FieldDiscDocument.Texture(image);labelTextures.Add(texture);table[id]=new(texture,Vector2.Zero,new(image.Width,image.Height),Colors.White); }
            }
            Labels("names",graphics.Names);Labels("prices",graphics.Prices);Labels("sale_prices",graphics.SalePrices);Labels("descriptions",graphics.Descriptions);Labels("text",graphics.Text);Labels("counts",graphics.Counts);Labels("row_counts",graphics.RowCounts);
            foreach (int id in data.EmptyDescriptions) graphics.EmptyDescriptions[id]=true;
            graphics._labels=labelTextures;
            ShopMenuLayout Menu(int[] pairs,int count,int initial)=>new(Enumerable.Range(0,count).Select(i=>new ShopMenuEntry(pairs[i*2],pairs[i*2+1])).ToArray(),new(160,150),Enumerable.Range(0,count).Select(i=>new Vector2(data.Cursors[initial==2?i:3+i].X,data.Cursors[initial==2?i:3+i].Y)).ToArray(),13,264);
            graphics.MainMenu=Menu([265,309,266,310,267,311],3,2);graphics.SellMenu=Menu([272,315,273,314,274,313,275,312],4,3);
            var cursor=new[]{351,350,349,348,347};
            graphics.BuyRows=new(new(36,50),new(140,50),13,54,241,[180,188,196],new(28,50),cursor,6,true);
            graphics.SellRows=new(new(36,50),new(140,50),13,54,229,[180,188,196],new(28,50),cursor,6,true);
            graphics.UnavailableTint=.25f;graphics.UnavailableBlend=CanvasItemMaterial.BlendModeEnum.Add;
            graphics.DescriptionOrigin=new(44,18);graphics.StoredLabel=124;graphics.StoredLabelOrigin=new(236,126);graphics.StoredCountOrigin=new(248,142);
            graphics.HeaderNameOrigin=new(44,18);graphics.HeaderPriceOrigin=new(152,18);
            var fill=new Color(104/255f,104/255f,104/255f,.5f);
            ScreenQuad[] Window(params (int X,int Y,int W,int H,bool Ornament)[] boxes)
            {
                var drawn=new List<ScreenQuad>();
                foreach (var (x,y,w,h,ornament) in boxes)
                {
                    int hw=(w-16)/2,hh=(h-16)/2;
                    var patches=new List<(int Glyph,int X,int Y,int W,int H)>{(253,x-8,y-8,16,16),(255,x+w-8,y-8,16,16),(258,x-8,y+h-8,16,16),(260,x+w-8,y+h-8,16,16)};
                    for (int part=0;part<2;part++) { patches.Add((254,x+8+part*hw,y-8,hw,16));patches.Add((259,x+8+part*hw,y+h-8,hw,16));patches.Add((256,x-8,y+8+part*hh,16,hh));patches.Add((257,x+w-8,y+8+part*hh,16,hh)); }
                    foreach (var (glyph,px,py,pw,ph) in patches.OrderBy(p=>p.Glyph==253||p.Glyph==255||p.Glyph==258||p.Glyph==260?0:p.Glyph==254?1:p.Glyph==259?2:p.Glyph==256?3:4))
                    {
                        var piece=data.Glyphs[glyph]![0];drawn.Add(new(textures[piece.Texture!+"-average"],new(px,py),new(pw,ph),Colors.White,piece.FlipX,piece.FlipY));
                    }
                    if (ornament) foreach (var (glyph,px,py,pw,ph,flipY) in new[]{(261,x,y,8,8,false),(261,x,y+h-8,8,8,true),(262,x,y+8,8,h-8,false)})
                    {
                        var piece=data.Glyphs[glyph]![0];drawn.Add(new(textures[piece.Texture!],new(px,py),new(pw,ph),Colors.White,false,flipY));
                    }
                    drawn.Add(new(null,new(x,y),new(w,h),fill));
                }
                return drawn.ToArray();
            }
            var buy=new[]{(12,42,196,116,true),(32,14,252,20,false),(224,122,64,36,false)};var confirmation=(66,70,188,64,false);
            graphics.Windows[0]=Window(buy);graphics.Windows[1]=Window(buy[0],buy[1]);graphics.Windows[2]=Window(confirmation);graphics.Windows[3]=Window(confirmation);
            graphics.Money=new([new(232,78),new(232,88),new(232,100)],9,8,229,227,new(224,88));
            graphics.Confirmation=new([[143,144,145],[140,141,142],[149,150,151],[146,147,148]],[new(80,80),new(80,96),new(80,112)],264,.5f,new(132,120),new(228,120),new(107,84),9,8);
            graphics.Equipped=new(334,Enumerable.Range(0,9).Select(i=>72f+26*i).ToArray(),166,new(24,22),new(1,0,0,1),[152,153,154],[new(80,80),new(80,96),new(80,112)]);
            return graphics;
        }
        catch { graphics.Dispose();foreach (var texture in textures.Values) texture.Dispose();throw; }
    }
    private List<Texture2D>? _labels;
}
