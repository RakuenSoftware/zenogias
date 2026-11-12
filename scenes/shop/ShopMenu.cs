using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;
using ScreenQuad=Wol.Engine.World.FieldScene.ScreenQuad;

namespace Xeno;

/// <summary>Original merchant drawings over the canonical campaign, with a retained native canvas.</summary>
public partial class ShopMenu : Node
{
    private ShopGraphics? _graphics;
    private long _graphicsRevision=-1;
    private FieldView? _owner;
    /// <summary>The scene the merchant draws over and its owner (an installed field's, or a disc field's shop owner).</summary>
    private FieldScene? _scene;
    private ShopState? _shop;
    /// <summary>A disc field's completion (the menu service's tail); the installed field completes through its events.</summary>
    private Action? _closed;
    private PresentationReceipt _receipt;
    private TitleLoop _loop=null!;
    private bool _fieldProcessing;
    private double _accumulator;
    private int _sourceTick,_renderedCursorFrame;
    private readonly List<(int Glyph,Vector2 Point,int Layer,float Scale)> _glyphs=new(128);
    private readonly List<(ScreenQuad Drawing,Vector2 Point,Color Tint,CanvasItemMaterial.BlendModeEnum Blend)> _rasters=new(32);
    private readonly List<(long Value,Vector2 Point,int Digits,float Spacing)> _numbers=new(4);
    private readonly List<ScreenQuad>[] _layers=[new(256),new(256),new(256),new(256)];
    private readonly List<ScreenQuad> _drawings=new(256);
    private readonly ScreenQuad[] _backdrop=[new(null,Vector2.Zero,new(320,224),Colors.Black)];
    public bool IsOpen => _scene!=null;
    public ShopState? State => _scene!=null?_shop:null;
    public int SourceTick => _sourceTick;

    public void Prepare(FieldScene field)
    {
        _loop=GetNode<TitleLoop>("/root/TitleLoop");var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
        if (_graphics==null || _graphicsRevision!=assets.Revision)
        {
            if (!assets.ResolvedAssets.TryGetValue("shop.interface",out string? path)) throw new InvalidOperationException("Missing installed original shop interface.");
            using var source=JsonDocument.Parse(FileAccess.GetFileAsBytes(path));var graphics=new ShopGraphics(source.RootElement,assets.ResolvedAssets,assets.InterfaceScaling);
            _graphics?.Dispose();_graphics=graphics;_graphicsRevision=assets.Revision;
        }
        if (field.PrepareScreenQuads("shop.backdrop",1)!=Error.Ok || field.PrepareScreenQuads("shop.menu",256)!=Error.Ok) throw new InvalidOperationException("Cannot prepare original merchant drawings.");
    }
    public Error Open(FieldView owner)
    {
        if (IsOpen || owner.ScriptState?.Shop is not { Receipt:{ } receipt,Campaign:not null } state) return Error.InvalidParameter;
        Prepare(owner.Field);_owner=owner;_scene=owner.Field;_shop=state;_closed=null;_receipt=receipt;_fieldProcessing=owner.Field.IsPhysicsProcessing();
        _sourceTick=_renderedCursorFrame=0;_accumulator=0;_loop.Paused=true;owner.Field.SetPhysicsProcess(false);
        var backdrop=owner.Field.ShowScreenQuads("shop.backdrop",_backdrop,Vector2.Zero);
        return backdrop==Error.Ok?Show(owner.Field,state):backdrop;
    }
    /// <summary>A disc field's merchant (menu request 4): <paramref name="shop"/> already holds the request; <paramref name="closed"/>
    /// runs once the player leaves. The graphics come from the disc (<see cref="ShopGraphics.FromDisc"/>).</summary>
    public Error OpenDisc(FieldScene field,ShopState shop,in PresentationReceipt receipt,Action closed)
    {
        if (IsOpen || shop.Receipt!=receipt || shop.Campaign==null) return Error.InvalidParameter;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");
        if (_graphics==null || _graphicsRevision!=-2)
        {
            var graphics=ShopGraphics.FromDisc(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            _graphics?.Dispose();_graphics=graphics;_graphicsRevision=-2;
        }
        PrepareRetail(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
        if (field.PrepareScreenQuads("shop.backdrop",1)!=Error.Ok || field.PrepareScreenQuads("shop.menu",256)!=Error.Ok) return Error.CantCreate;
        _owner=null;_scene=field;_shop=shop;_closed=closed;_receipt=receipt;_fieldProcessing=field.IsPhysicsProcessing();
        _sourceTick=_renderedCursorFrame=0;_accumulator=0;
        var backdrop=field.ShowScreenQuads("shop.backdrop",_backdrop,Vector2.Zero);
        return backdrop==Error.Ok?Show(field,shop):backdrop;
    }
    public Error Press(int button)
    {
        if (_scene is not { } scene || _shop is not { } state || (uint)button>5) return Error.InvalidParameter;
        state.Press(button,state.Campaign!.PartyFrameMask);
        if (state.Page==ShopPage.Closed) { Close();return Error.Ok; }
        var result=Show(scene,state,_sourceTick);_renderedCursorFrame=(_sourceTick+1)/6%5;return result;
    }
    public void Close()
    {
        var scene=_scene;if (scene==null) return;var owner=_owner;var receipt=_receipt;var closed=_closed;var shop=_shop;
        _owner=null;_scene=null;_shop=null;_closed=null;scene.HideScreenQuads("shop.menu");scene.HideScreenQuads("shop.backdrop");HideRetail();
        if (owner==null) { shop?.Cancel(receipt);closed?.Invoke();return; }
        if (owner.ScriptEvents!=null) owner.Field.SetPhysicsProcess(_fieldProcessing);
        _loop.FieldShopFinished(owner,receipt);
    }
    public void Cancel(FieldView owner,in PresentationReceipt receipt)
    {
        if (_owner!=owner || _receipt!=receipt) return;
        _owner=null;_scene=null;_shop=null;owner.Field.HideScreenQuads("shop.menu");owner.Field.HideScreenQuads("shop.backdrop");HideRetail();
        if (owner.ScriptEvents!=null) owner.Field.SetPhysicsProcess(_fieldProcessing);
    }
    public override void _PhysicsProcess(double delta)
    {
        if (State is not { } state || _scene==null || _loop.Failure!="" || state.Page is not (ShopPage.Buy or ShopPage.Sell)) return;
        _accumulator+=delta*60;
        while (_accumulator>=1-.000001) { _accumulator-=1;_sourceTick++; }
        int frame=(_sourceTick+1)/6%5;if (frame==_renderedCursorFrame) return;_renderedCursorFrame=frame;
        var result=Show(_scene,state,_sourceTick);if (result!=Error.Ok) _loop.FieldFailed("Original shop presentation failed: "+result);
    }
    public override void _Input(InputEvent @event)
    {
        if (!IsOpen) return;
        int button=@event.IsAction("ui_right")?0:@event.IsAction("ui_down")?1:@event.IsAction("ui_left")?2:@event.IsAction("ui_up")?3:@event.IsAction("ui_accept")?4:@event.IsAction("ui_cancel")?5:-1;
        if (button<0) return;GetViewport().SetInputAsHandled();if (!@event.IsPressed() || @event.IsEcho()) return;
        var result=Press(button);if (result!=Error.Ok) _loop.FieldFailed("Original shop input failed: "+result);
    }
    public Error Show(FieldScene field,ShopState state,int sourceTick=0)
    {
        if (!IsInstanceValid(field) || sourceTick<0 || state.Campaign==null || state.Page==ShopPage.Closed || (uint)state.Cursor>7 || state.Scroll<0) return Error.InvalidParameter;
        bool confirmation=state.Page is ShopPage.BuyConfirm or ShopPage.BuyCancel or ShopPage.SellConfirm or ShopPage.SellCancel;
        if (state.Page==ShopPage.Main && (uint)state.Selection>2 || state.Page==ShopPage.Categories && (uint)state.Category>3) return Error.InvalidParameter;
        if (DrawRetail(field,state)) return Error.Ok;
        if (_graphics==null) Prepare(field);var graphics=_graphics!;
        _glyphs.Clear();_rasters.Clear();_numbers.Clear();_drawings.Clear();foreach (var layer in _layers) layer.Clear();
        if (state.Page is ShopPage.Main or ShopPage.Categories)
        {
            var menu=state.Page==ShopPage.Main?graphics.MainMenu:graphics.SellMenu;int selection=state.Page==ShopPage.Main?state.Selection:state.Category;
            for (int index=0;index<menu.Entries.Length;index++)
            {
                var entry=menu.Entries[index];_glyphs.Add((entry.Orb+(index==selection?menu.SelectedOrbOffset:0),menu.Origin,1,1));_glyphs.Add((entry.Label,menu.Origin,2,1));
            }
            _glyphs.Add((menu.CursorGlyph,menu.Cursors[selection],3,1));
        }
        int window=confirmation?3:state.Page switch { ShopPage.Buy=>0,ShopPage.Sell=>1,ShopPage.Equipped=>2,_=>-1 };
        if (window>=0) _layers[0].AddRange(graphics.Windows[window]);
        if (state.Page is ShopPage.Buy or ShopPage.Sell)
        {
            var rows=state.Page==ShopPage.Buy?graphics.BuyRows:graphics.SellRows;
            int frame=(sourceTick+(rows.AdvanceBeforeDraw?1:0))/rows.FrameTicks%rows.CursorGlyphs.Length;
            _glyphs.Add((rows.CursorGlyphs[frame],rows.CursorOrigin+new Vector2(0,state.Cursor*rows.Height),3,1));
            int count=Math.Min(8,Math.Max(0,(state.Page==ShopPage.Buy?state.Catalog.Stock.Length:state.SaleCount)-state.Scroll));
            for (int row=0;row<count;row++)
            {
                int item,pending;Color tint=Colors.White;var blend=CanvasItemMaterial.BlendModeEnum.Mix;ScreenQuad? value;
                if (state.Page==ShopPage.Buy)
                {
                    int index=state.Scroll+row;item=state.Catalog.Stock[index].Item;pending=state.Basket[index];value=graphics.Prices[item];
                    if (!state.CanBuy(index)) { float level=graphics.UnavailableTint;tint=new(level,level,level);blend=graphics.UnavailableBlend; }
                }
                else
                {
                    int index=state.Scroll+row;item=state.SaleItems[index];pending=state.SaleQuantities[index];int remaining=state.SaleRemaining(index);
                    if ((uint)remaining>=graphics.RowCounts.Length) return Error.InvalidData;value=graphics.RowCounts[remaining];
                }
                if ((uint)item>=graphics.Names.Length || pending is <0 or >99) return Error.InvalidData;
                var offset=new Vector2(0,row*rows.Height);
                if (graphics.Names[item] is { } name) _rasters.Add((name,rows.NameOrigin+offset,tint,blend));
                if (value is not { } label) return Error.FileMissingDependencies;
                _rasters.Add((label,rows.ValueOrigin+offset,tint,blend));
                if (pending>0)
                {
                    float y=rows.QuantityY+offset.Y;
                    _glyphs.Add((rows.QuantityMarker,new(rows.QuantityX[0],y),2,1));
                    if (pending>=10) _glyphs.Add((pending/10,new(rows.QuantityX[1],y),2,1));
                    _glyphs.Add((pending%10,new(rows.QuantityX[2],y),2,1));
                }
            }
            if (state.Page==ShopPage.Buy)
            {
                if (state.Scroll+state.Cursor<state.Catalog.Stock.Length)
                {
                    int item=state.Catalog.Stock[state.Scroll+state.Cursor].Item;
                    if (graphics.Descriptions[item] is { } description) _rasters.Add((description,graphics.DescriptionOrigin,Colors.White,CanvasItemMaterial.BlendModeEnum.Mix));
                    else if(!graphics.EmptyDescriptions[item])return Error.FileMissingDependencies;
                }
                if (graphics.Text[graphics.StoredLabel] is not { } stored) return Error.FileMissingDependencies;
                _rasters.Add((stored,graphics.StoredLabelOrigin,Colors.White,CanvasItemMaterial.BlendModeEnum.Mix));int quantity=state.Owned(state.Scroll+state.Cursor);
                if ((uint)quantity>=graphics.Counts.Length || graphics.Counts[quantity] is not { } countLabel) return Error.InvalidData;
                _rasters.Add((countLabel,graphics.StoredCountOrigin,Colors.White,CanvasItemMaterial.BlendModeEnum.Mix));
            }
            else
            {
                int index=state.Scroll+state.Cursor,item=index<state.SaleCount?state.SaleItems[index]:0;
                if (graphics.Names[item] is { } name) _rasters.Add((name,graphics.HeaderNameOrigin,Colors.White,CanvasItemMaterial.BlendModeEnum.Mix));
                if (graphics.SalePrices[item] is not { } price) return Error.FileMissingDependencies;
                _rasters.Add((price,graphics.HeaderPriceOrigin,Colors.White,CanvasItemMaterial.BlendModeEnum.Mix));
            }
            var money=graphics.Money;
            _numbers.Add((state.MoneyOwned,money.Origins[0],money.Digits,money.Spacing));
            _numbers.Add((state.Page==ShopPage.Buy?state.PurchaseTotal:state.SaleTotal,money.Origins[1],money.Digits,money.Spacing));
            _numbers.Add((state.MoneyResult,money.Origins[2],money.Digits,money.Spacing));
            _glyphs.Add((state.Page==ShopPage.Buy?money.BuyOperator:money.SellOperator,money.OperatorOrigin,2,1));
        }
        if (state.Page==ShopPage.Equipped)
        {
            var selector=graphics.Equipped;
            if (state.EquippedCount>selector.PortraitX.Length || (uint)state.EquippedCursor>=Math.Max(1,state.EquippedCount)) return Error.InvalidParameter;
            for (int index=0;index<state.EquippedCount;index++) _glyphs.Add((selector.GlyphBase+state.EquippedChoices[index]!.Id,new(selector.PortraitX[index],selector.PortraitY),2,1));
            for (int index=0;index<selector.Text.Length;index++)
            {
                if (graphics.Text[selector.Text[index]] is not { } text) return Error.FileMissingDependencies;
                _rasters.Add((text,selector.Origins[index],Colors.White,CanvasItemMaterial.BlendModeEnum.Mix));
            }
            if (state.EquippedCount>0)
            {
                var origin=new Vector2(selector.PortraitX[state.EquippedCursor],selector.PortraitY);var size=selector.SelectedSize;
                for (int edge=0;edge<4;edge++)
                {
                    var point=edge switch { 1=>origin+new Vector2(size.X,0),2=>origin+new Vector2(0,size.Y),_=>origin };
                    var extent=edge is 0 or 2?new Vector2(size.X,1):new Vector2(1,size.Y);
                    _layers[3].Add(new(null,point,extent,selector.SelectedColor));
                }
            }
        }
        if (confirmation)
        {
            var layout=graphics.Confirmation;int page=state.Page switch { ShopPage.BuyConfirm=>0,ShopPage.BuyCancel=>1,ShopPage.SellConfirm=>2,_=>3 };
            for (int index=0;index<layout.Text[page].Length;index++)
            {
                if (graphics.Text[layout.Text[page][index]] is not { } text) return Error.FileMissingDependencies;
                _rasters.Add((text,layout.Origins[index],Colors.White,CanvasItemMaterial.BlendModeEnum.Mix));
            }
            _glyphs.Add((layout.CursorGlyph,state.Confirmation?layout.Yes:layout.No,3,layout.CursorScale));
            if (state.Page is ShopPage.BuyConfirm or ShopPage.SellConfirm) _numbers.Add((state.Page==ShopPage.BuyConfirm?state.PurchaseTotal:state.SaleTotal,layout.TotalOrigin,layout.TotalDigits,layout.TotalSpacing));
        }
        foreach (var number in _numbers)
        {
            if (number.Value is <0 or >999999999 || number.Digits<1) return Error.InvalidData;
            long value=number.Value;int digits=1;for (long rest=value;rest>=10;rest/=10) digits++;
            for (int digit=0;digit<digits;digit++)
            {
                int glyph=(int)(value%10);value/=10;_glyphs.Add((glyph,number.Point+new Vector2((number.Digits-digit-1)*number.Spacing,0),2,1));
            }
        }
        foreach (var placement in _glyphs)
        {
            if ((uint)placement.Glyph>=graphics.Glyphs.Length || graphics.Glyphs[placement.Glyph] is not { } glyph) return Error.FileMissingDependencies;
            foreach (var quad in glyph) _layers[placement.Layer].Add(quad with { Offset=placement.Point+quad.Offset*placement.Scale,Size=quad.Size*placement.Scale });
        }
        foreach (var raster in _rasters) _layers[1].Add(raster.Drawing with { Offset=raster.Point,Tint=raster.Tint,Blend=raster.Blend });
        foreach (var layer in _layers) for (int index=layer.Count-1;index>=0;index--) _drawings.Add(layer[index]);
        return field.ShowScreenQuads("shop.menu",_drawings,Vector2.Zero);
    }
    public override void _Notification(int what)
    {
        if (what==NotificationPredelete) { _graphics?.Dispose();_graphics=null; }
    }
}
