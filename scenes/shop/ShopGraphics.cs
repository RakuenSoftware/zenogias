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
    public ScreenQuad[][] Glyphs { get; }
    public ScreenQuad?[] Names { get; }=new ScreenQuad?[768];
    public ScreenQuad?[] Prices { get; }=new ScreenQuad?[768];
    public ScreenQuad?[] SalePrices { get; }=new ScreenQuad?[768];
    public ScreenQuad?[] Descriptions { get; }=new ScreenQuad?[768];
    public bool[] EmptyDescriptions { get; }=new bool[768];
    public ScreenQuad?[] Text { get; }=new ScreenQuad?[256];
    public ScreenQuad?[] Counts { get; }=new ScreenQuad?[100];
    public ScreenQuad?[] RowCounts { get; }=new ScreenQuad?[100];
    public ScreenQuad[][] Windows { get; }=new ScreenQuad[4][];
    public ShopMenuLayout MainMenu { get; }
    public ShopMenuLayout SellMenu { get; }
    public ShopRowLayout BuyRows { get; }
    public ShopRowLayout SellRows { get; }
    public ShopMoneyLayout Money { get; }
    public ShopConfirmationLayout Confirmation { get; }
    public ShopEquippedLayout Equipped { get; }
    public float UnavailableTint { get; }
    public CanvasItemMaterial.BlendModeEnum UnavailableBlend { get; }
    public Vector2 DescriptionOrigin { get; }
    public int StoredLabel { get; }
    public Vector2 StoredLabelOrigin { get; }
    public Vector2 StoredCountOrigin { get; }
    public Vector2 HeaderNameOrigin { get; }
    public Vector2 HeaderPriceOrigin { get; }
    private readonly ScreenGlyphAtlas _atlas;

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
    public void Dispose() { _atlas?.Dispose(); }
}
