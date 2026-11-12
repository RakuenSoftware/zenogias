using Godot;
using System;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

/// <summary>
/// The merchant (menu mode 4) over the canonical campaign: the one <see cref="ShopState"/> takes the pad, every page is drawn
/// by the merchant program's routines (<see cref="ShopMenu.DrawRetail"/>).
/// </summary>
public partial class ShopMenu : Node
{
    private FieldView? _owner;
    /// <summary>The scene the merchant draws over (an installed field's, or a disc field's shop owner).</summary>
    private FieldScene? _scene;
    private ShopState? _shop;
    /// <summary>A disc field's completion (the menu service's tail); the installed field completes through its events.</summary>
    private Action? _closed;
    private PresentationReceipt _receipt;
    private TitleLoop _loop=null!;
    private bool _fieldProcessing;
    private double _accumulator;
    /// <summary>Calls of the list cursor (801c7178) since the list on show was entered (801c70fc makes its record anew on
    /// each entry of Buy and Sell); the phase drawn last.</summary>
    private int _sourceTick,_renderedPhase;
    /// <summary>The frame of the opening on show (<see cref="Xeno.Menu.MenuShopScreen.Opening"/>), -1 once the loop runs.</summary>
    private int _openingFrame=-1;
    /// <summary>The frame of Sell's categories unfolding (<see cref="Xeno.Menu.MenuShopScreen.CategoriesOpening"/>), -1 when none.</summary>
    private int _categoriesFrame=-1;
    /// <summary>The frame of Buy's entry on show (<see cref="Xeno.Menu.MenuShopBuyScreen.Entering"/>: the portraits, the zoom),
    /// -1 when none.</summary>
    private int _buyFrame=-1;
    /// <summary>The frame of Sell's list entry on show (<see cref="Xeno.Menu.MenuShopSellScreen.Entering"/>), -1 when none.</summary>
    private int _sellFrame=-1;
    /// <summary>A list left with Cancel: its one leaving frame (0) on show, -1 when none. Buy's shows the list without its label
    /// (<see cref="_leftBuy"/>, the list as the press found it); Sell's the categories without their text item.</summary>
    private int _leaveFrame=-1;
    private Xeno.Menu.MenuShopBuyView? _leftBuy;
    private bool _arcUndimmed;
    private double _openingAccumulator;
    private bool Animating => _openingFrame>=0 || _categoriesFrame>=0 || _buyFrame>=0 || _sellFrame>=0 || _leaveFrame>=0;
    /// <summary>The opening's frames (the arc unfolding) are on show; presses are lost meanwhile (the pad is read, not acted on).</summary>
    public bool Opening => IsOpen && Animating;
    public bool IsOpen => _scene!=null;
    public ShopState? State => _scene!=null?_shop:null;
    public int SourceTick => _sourceTick;

    public Error Open(FieldView owner)
    {
        if (IsOpen || owner.ScriptState?.Shop is not { Receipt:{ } receipt,Campaign:not null } state) return Error.InvalidParameter;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");PrepareRetail(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
        _owner=owner;_scene=owner.Field;_shop=state;_closed=null;_receipt=receipt;_fieldProcessing=owner.Field.IsPhysicsProcessing();
        _sourceTick=_renderedPhase=0;_accumulator=0;_loop.Paused=true;owner.Field.SetPhysicsProcess(false);
        _openingFrame=0;_categoriesFrame=-1;_buyFrame=-1;_sellFrame=-1;_leaveFrame=-1;_arcUndimmed=false;_openingAccumulator=0;
        return Show(owner.Field,state);
    }
    /// <summary>A disc field's merchant (menu request 4): <paramref name="shop"/> already holds the request; <paramref name="closed"/>
    /// runs once the player leaves.</summary>
    public Error OpenDisc(FieldScene field,ShopState shop,in PresentationReceipt receipt,Action closed)
    {
        if (IsOpen || shop.Receipt!=receipt || shop.Campaign==null) return Error.InvalidParameter;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");PrepareRetail(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
        _owner=null;_scene=field;_shop=shop;_closed=closed;_receipt=receipt;_fieldProcessing=field.IsPhysicsProcessing();
        _sourceTick=_renderedPhase=0;_accumulator=0;_openingFrame=0;_categoriesFrame=-1;_buyFrame=-1;_sellFrame=-1;_leaveFrame=-1;_arcUndimmed=false;_openingAccumulator=0;
        return Show(field,shop);
    }
    public Error Press(int button)
    {
        if (_scene is not { } scene || _shop is not { } state || (uint)button>5) return Error.InvalidParameter;
        if (Animating) return Error.Ok;
        var before=state.Page;int selected=state.Selection;
        var leaving=before==ShopPage.Buy && _merchant!=null?Xeno.Menu.MenuShopBuyScreen.View(_merchantDisc!,_merchant,state,_sourceTick):null;
        state.Press(button,state.Campaign!.PartyFrameMask);
        // 801cc278: Sell's categories unfold over the next frames.
        if (before==ShopPage.Main && state.Page==ShopPage.Categories) { _categoriesFrame=0;_openingAccumulator=0; }
        // 801cf8xx: Buy's list enters over the next frames (presses are lost until its loop runs).
        if (before==ShopPage.Main && state.Page==ShopPage.Buy) { _buyFrame=0;_openingAccumulator=0; }
        // 801d0e68: Sell's list enters the same way from the categories.
        if (before==ShopPage.Categories && state.Page==ShopPage.Sell) { _sellFrame=0;_openingAccumulator=0; }
        // Cancel in Buy's list (back to the first screen) or Sell's (back to the categories): one leaving frame.
        if ((before==ShopPage.Buy && state.Page==ShopPage.Main) || (before==ShopPage.Sell && state.Page==ShopPage.Categories)) { _leaveFrame=0;_leftBuy=leaving;_openingAccumulator=0; }
        // Back on the first screen the arc stays undimmed in place (801ca444) until the cursor moves.
        if (state.Page==ShopPage.Main) _arcUndimmed=before!=ShopPage.Main || (_arcUndimmed && state.Selection==selected);
        if (state.Page==ShopPage.Closed) { Close();return Error.Ok; }
        // 801cf864 / 801d10a4: entering a list makes the cursor's record anew (phase 4, no calls yet).
        if (state.Page is ShopPage.Buy or ShopPage.Sell && before is not (ShopPage.Buy or ShopPage.Sell or ShopPage.BuyConfirm or ShopPage.BuyCancel or ShopPage.SellConfirm or ShopPage.SellCancel)) { _sourceTick=0;_accumulator=0; }
        var result=Show(scene,state);_renderedPhase=Phase(_sourceTick);return result;
    }
    public void Close()
    {
        var scene=_scene;if (scene==null) return;var owner=_owner;var receipt=_receipt;var closed=_closed;var shop=_shop;
        _owner=null;_scene=null;_shop=null;_closed=null;HideRetail();
        if (owner==null) { shop?.Cancel(receipt);closed?.Invoke();return; }
        if (owner.ScriptEvents!=null) owner.Field.SetPhysicsProcess(_fieldProcessing);
        _loop.FieldShopFinished(owner,receipt);
    }
    public void Cancel(FieldView owner,in PresentationReceipt receipt)
    {
        if (_owner!=owner || _receipt!=receipt) return;
        _owner=null;_scene=null;_shop=null;HideRetail();
        if (owner.ScriptEvents!=null) owner.Field.SetPhysicsProcess(_fieldProcessing);
    }
    /// <summary>The list cursor's glyph phase after <paramref name="ticks"/> calls (801c7178: a step down every sixth call).</summary>
    private static int Phase(int ticks) => ((4-ticks/6)%5+5)%5;
    public override void _PhysicsProcess(double delta)
    {
        if (State is { } opening && _scene!=null && Animating)
        {
            _openingAccumulator+=delta*60;bool advanced=false;
            while (_openingAccumulator>=1-.000001 && Animating)
            {
                _openingAccumulator-=1;advanced=true;
                if (_openingFrame>=0) _openingFrame++; else if (_categoriesFrame>=0) _categoriesFrame++; else if (_buyFrame>=0) _buyFrame++; else if (_sellFrame>=0) _sellFrame++;
                else { _leaveFrame=-1;_leftBuy=null; }
            }
            if (advanced) { var shown=Show(_scene,opening);if (shown!=Error.Ok) _loop.FieldFailed("Original shop presentation failed: "+shown); }
            return;
        }
        if (State is not { } state || _scene==null || _loop.Failure!="" || state.Page is not (ShopPage.Buy or ShopPage.Sell)) return;
        _accumulator+=delta*60;
        while (_accumulator>=1-.000001) { _accumulator-=1;_sourceTick++; }
        int phase=Phase(_sourceTick);if (phase==_renderedPhase) return;_renderedPhase=phase;
        var result=Show(_scene,state);if (result!=Error.Ok) _loop.FieldFailed("Original shop presentation failed: "+result);
    }
    public override void _Input(InputEvent @event)
    {
        if (!IsOpen) return;
        int button=@event.IsAction("ui_right")?0:@event.IsAction("ui_down")?1:@event.IsAction("ui_left")?2:@event.IsAction("ui_up")?3:@event.IsAction("ui_accept")?4:@event.IsAction("ui_cancel")?5:-1;
        if (button<0) return;GetViewport().SetInputAsHandled();if (!@event.IsPressed() || @event.IsEcho()) return;
        var result=Press(button);if (result!=Error.Ok) _loop.FieldFailed("Original shop input failed: "+result);
    }
    public Error Show(FieldScene field,ShopState state)
    {
        if (!IsInstanceValid(field) || state.Campaign==null || state.Page==ShopPage.Closed || (uint)state.Cursor>7 || state.Scroll<0) return Error.InvalidParameter;
        if (state.Page==ShopPage.Main && (uint)state.Selection>2 || state.Page==ShopPage.Categories && (uint)state.Category>3) return Error.InvalidParameter;
        DrawRetail(state);return Error.Ok;
    }
}
