using System;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.Ui;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// The Gear merchant (menu mode 5) over the campaign's Gear records: the one <see cref="GearShopState"/> takes the pad; the
/// first screen and every entry's options are drawn by the Gear merchant program's routines (<see cref="MenuGearShopScreen"/>
/// over <see cref="MenuVram"/>, through the engine's polygon canvas over the 320 x 224 frame). The parts lists and their
/// questions behind the options (801d5a60's sub-screens) are not reimplemented yet and still show as a list.
/// </summary>
public partial class GearShopMenu : CanvasLayer
{
    private FieldView? _owner;
    /// <summary>The merchant's request owner (an installed field's, or a disc field's) and the disc path's completion.</summary>
    private GearShopState? _state;
    private Action? _closed;
    private PresentationReceipt _receipt;
    private TitleLoop _loop=null!;
    private bool _fieldProcessing;
    private Control? _root;
    private VBoxContainer _content=null!;
    private Label _status=null!;
    /// <summary>Arc: the retail first screen or options; the rest: the sub-screens behind an option.</summary>
    private enum Page : byte { Arc,Stock,Sell,Confirm,Partial }
    private Page _page;
    private GearPartKind _category;
    private int _choice;
    private bool _service,_selling;
    private MenuProgram? _program;
    private XenoFont? _font;
    private MenuVram? _vram;
    private XenoDisc? _disc;
    private int _vramPilot=-1,_vramTexts=-1;
    private CanvasLayer? _retailLayer;
    private ScreenPolygonCanvas? _retailCanvas;
    private readonly MenuFramePresenter _presenter=new();
    public bool IsOpen => _state!=null;
    public GearShopState? State => _state;
    /// <summary>The packets of the retail frame shown last (null while a sub-screen list shows).</summary>
    public MenuOrderTable? DrawnFrame { get; private set; }

    public Error Open(FieldView owner)
    {
        if(IsOpen || owner.ScriptState?.GearShop is not { Receipt:{ } receipt,Campaign:not null } state)return Error.InvalidParameter;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");_owner=owner;_state=state;_closed=null;_receipt=receipt;_fieldProcessing=owner.Field.IsPhysicsProcessing();
        _loop.Paused=true;owner.Field.SetPhysicsProcess(false);Prepare();_page=Page.Arc;ShowPage();return Error.Ok;
    }
    /// <summary>A disc field's Gear merchant (menu request 5): <paramref name="state"/> already holds the request;
    /// <paramref name="closed"/> runs once the player leaves (the menu service's tail).</summary>
    public Error OpenDisc(GearShopState state,in PresentationReceipt receipt,Action closed)
    {
        if(IsOpen || state.Receipt!=receipt || state.Campaign==null)return Error.InvalidParameter;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");_owner=null;_state=state;_closed=closed;_receipt=receipt;Prepare();_page=Page.Arc;ShowPage();return Error.Ok;
    }
    public void Close()
    {
        var state=_state;if(state==null)return;var owner=_owner;var receipt=_receipt;var closed=_closed;Clear();HideRetail();_owner=null;_state=null;_closed=null;
        if(owner==null){state.Finish(receipt);closed?.Invoke();return;}
        if(owner.ScriptEvents!=null)owner.Field.SetPhysicsProcess(_fieldProcessing);
        _loop.FieldGearShopFinished(owner,receipt);
    }
    public void Cancel(FieldView owner,in PresentationReceipt receipt)
    {
        if(_owner!=owner || _receipt!=receipt)return;Clear();HideRetail();_owner=null;_state=null;
        if(owner.ScriptEvents!=null)owner.Field.SetPhysicsProcess(_fieldProcessing);
    }

    /// <summary>The Gear merchant program, its bundle and the font from the disc (once) and the VRAM its start fills.</summary>
    private void Prepare()
    {
        var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
        if(_program==null || _disc!=disc)
        {
            _program=MenuProgram.Load(disc,8);_font=XenoFont.Load(disc);_vram=new MenuVram(_program,_font,disc);_disc=disc;_presenter.Vram=_vram.Vram;
        }
        _vramPilot=_vramTexts=-1;
        if(_retailLayer==null || !IsInstanceValid(_retailLayer))
        {
            // Above the field's scene and dialogue layers, as the main menu.
            _retailLayer=new CanvasLayer {Layer=60,Visible=false};AddChild(_retailLayer);
            // The program's own backdrop: its frame routine clears the drawing area to black before each frame (801cc2c0:
            // ClearImage([work+1d4h], 0, 0, 0): the drawing environment's area at its start); nothing of the field shows behind the menu and the Gear.
            var cleared=new ColorRect {Color=Colors.Black};cleared.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_retailLayer.AddChild(cleared);
            _retailCanvas=new ScreenPolygonCanvas();_retailCanvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_retailLayer.AddChild(_retailCanvas);
        }
    }

    /// <summary>
    /// The first screen or the options of <paramref name="state"/>: the VRAM its builders render (the text items of 801cce90
    /// over the strips at 140h, the Gear's name of 801cf38c at (180h, 48h)) rendered before the frame is linked.
    /// </summary>
    private void DrawRetail(GearShopState state)
    {
        var program=_program??throw new InvalidOperationException("The Gear merchant program is not loaded.");var vram=_vram!;var world=state.Campaign!;
        int texts=state.Options?state.Selection:-1;
        if(texts!=_vramTexts)
        {
            vram.MenuTexts(state.Options?MenuGearShopScreen.OptionTextIds(program,state.Selection):MenuGearShopScreen.ItemTextIds(program),MenuGearShopScreen.ItemRowBase);_vramTexts=texts;
        }
        int gear=state.Pilot!.Gear.Id;
        if(gear!=_vramPilot){var names=XenoNames.Load(_disc!);vram.GearShopName(world.Names.Resolve(gear+0xb,names[gear+0xb]));_vramPilot=gear;}
        var table=new MenuOrderTable();
        MenuGearShopScreen.Main(program,_font!,MenuGearShopScreen.View(state),table);
        _presenter.Invalidate();
        var shown=_retailCanvas!.Show(_presenter.Polygons(table.Drawn()),MenuFramePresenter.Frame);
        if(shown!=Error.Ok)throw new InvalidOperationException($"The Gear merchant frame was refused by the canvas: {shown}.");
        DrawnFrame=table;_retailLayer!.Visible=true;
    }
    private void HideRetail()
    {
        DrawnFrame=null;
        if(_retailLayer!=null && IsInstanceValid(_retailLayer))_retailLayer.Visible=false;
    }
    private void Clear()
    {
        if(_root!=null){RemoveChild(_root);_root.QueueFree();_root=null;}
    }

    /// <summary>
    /// One pad code on the retail screens (1 down, 3 up, 4 confirm, 5 cancel, 9 R1, 10 L1): the first screen's and the options'
    /// moves (<see cref="GearShopState.Move"/>), the pilot switch, Confirm on Exit or Cancel on the first screen closing, Confirm
    /// on another entry opening its options and Confirm on an option opening its sub-screen.
    /// </summary>
    public Error Press(int code)
    {
        if(_state is not { } state || _page!=Page.Arc)return Error.InvalidParameter;
        if(code is 9 or 10){state.CyclePilot(code);}
        else if(code==4 && !state.Options)
        {
            if(state.Selection==0){Close();return Error.Ok;}
            state.OpenOptions(MenuGearShopScreen.OptionCount(_program!,state.Selection));
        }
        else if(code==4)
        {
            OpenOption(state);return Error.Ok;
        }
        else if(code==5 && !state.Options){Close();return Error.Ok;}
        else state.Move(code);
        ShowPage();return Error.Ok;
    }

    /// <summary>The option chosen: Buy (0 Parts, 1 Weapons) and Sell (the same) list the Gear accessories or weapons; Tune-up
    /// (0 Armor, 1 Frame, 2 Engine, 3 Fuel) lists the upgrades or asks for the refuel.</summary>
    private void OpenOption(GearShopState state)
    {
        int option=state.Option;
        switch(state.Selection)
        {
            case 2:_selling=false;_category=option==0?GearPartKind.Accessory:GearPartKind.Weapon;_page=Page.Stock;break;
            case 1:_selling=true;_category=option==0?GearPartKind.Accessory:GearPartKind.Weapon;_page=Page.Sell;break;
            case 3:
                if(option==3){_service=true;_page=Page.Confirm;}
                else{_selling=false;_category=option==0?GearPartKind.Armour:option==1?GearPartKind.Frame:GearPartKind.Engine;_page=Page.Stock;}
                break;
            default:return;
        }
        ShowPage();
    }

    private void Button(string text,Action pressed,bool disabled=false)
    {
        var button=new Button { Text=text,Disabled=disabled,FocusMode=Control.FocusModeEnum.All,CustomMinimumSize=new Vector2(0,34) };
        button.Pressed+=pressed;_content.AddChild(button);
    }
    private void ShowPage()
    {
        var state=State??throw new InvalidOperationException("The Gear merchant lost its invocation.");var world=state.Campaign!;var pilot=state.Pilot!;var gear=pilot.Gear;
        Clear();
        if(_page==Page.Arc){DrawRetail(state);return;}
        HideRetail();
        _root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);
        var margin=new MarginContainer();margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text=$"{state.Equipment.PilotName(pilot.Id)}   HP {gear.Hp}/{gear.MaxHp}   Fuel {gear.Fuel}/{gear.MaxFuel}   Gold {world.Gold}"});
        var scroll=new ScrollContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};layout.AddChild(scroll);_content=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};scroll.AddChild(_content);
        if(_page==Page.Stock)
        {
            bool any=false;for(int row=0;row<state.Merchant.Stock.Length;row++)
            {
                var stock=state.Merchant.Stock[row];if(stock.Kind!=_category)continue;any=true;int choice=row;
                long cost=stock.Kind<=GearPartKind.Engine?state.UpgradeCost(stock.Kind,stock.Item):state.Price(stock.Kind,stock.Item);
                bool unavailable=stock.Kind<=GearPartKind.Engine && !state.Compatible(stock.Kind,stock.Item);
                Button($"{state.Name(stock.Kind,stock.Item)}  {cost} G{(stock.Kind<=GearPartKind.Engine?" after trade-in":"")}\n{state.Description(stock.Kind,stock.Item)}",()=>{_choice=choice;_service=false;_page=Page.Confirm;ShowPage();},unavailable);
            }
            if(!any)_content.AddChild(new Label {Text="No stock available."});
            Button("Back",Back);
        }
        else if(_page==Page.Sell)
        {
            int bank=_category==GearPartKind.Weapon?3:4;bool any=false;
            for(int slot=0;slot<world.Inventory.Categories[bank].Length;slot++)
            {
                var item=world.Inventory.Categories[bank][slot];if(item.Item==0 || item.Quantity<=0)continue;any=true;int choice=slot;
                Button($"{state.Name(_category,item.Item)} x{item.Quantity}  {state.Price(_category,item.Item)>>1} G",()=>{_choice=choice;_service=false;_page=Page.Confirm;ShowPage();});
            }
            if(!any)_content.AddChild(new Label {Text="No parts to sell."});
            Button("Back",Back);
        }
        else
        {
            string prompt;
            if(_page==Page.Partial)prompt="Not enough money. Buy as much fuel as possible?";
            else if(_service)prompt=$"Restore HP and fuel for {state.ServiceCost} G?";
            else if(_selling)prompt="Sell this part?";
            else
            {
                var selected=state.Merchant.Stock[_choice];
                long cost=selected.Kind<=GearPartKind.Engine?state.UpgradeCost(selected.Kind,selected.Item):state.Price(selected.Kind,selected.Item);
                prompt=$"Buy {state.Name(selected.Kind,selected.Item)} for {cost} G?";
            }
            _content.AddChild(new Label {Text=prompt,AutowrapMode=TextServer.AutowrapMode.WordSmart});
            Button("No",Back);
            Button("Yes",()=>
            {
                GearShopResult result;
                if(_service)result=state.Service(_page==Page.Partial);
                else result=_selling?state.Sell(_category,_choice):state.Buy(_choice);
                if(_service && result==GearShopResult.InsufficientGold){_page=Page.Partial;ShowPage();return;}
                _service=false;_page=Page.Arc;ShowPage();
                GD.Print("GEAR_SHOP_RESULT "+(result==GearShopResult.Ok?"Done.":result==GearShopResult.InsufficientGold?"Not enough money.":result==GearShopResult.InventoryFull?"No room for more parts.":"Unable to complete this transaction."));
            });
        }
        _status=new Label();layout.AddChild(_status);
        foreach(var child in _content.GetChildren())if(child is Button {Disabled:false} button){button.GrabFocus();break;}
    }
    /// <summary>A sub-screen left: back to the options it was opened from.</summary>
    private void Back(){_service=false;_page=Page.Arc;ShowPage();}
    public override void _Input(InputEvent @event)
    {
        if(!IsOpen)return;
        if(_page!=Page.Arc)
        {
            if(@event.IsActionPressed("ui_cancel")){GetViewport().SetInputAsHandled();Back();}
            return;
        }
        int code=@event.IsAction("ui_down")?1:@event.IsAction("ui_up")?3:@event.IsAction("ui_accept")?4:@event.IsAction("ui_cancel")?5:@event.IsAction("ui_page_down")?9:@event.IsAction("ui_page_up")?10:-1;
        if(code<0)return;GetViewport().SetInputAsHandled();if(!@event.IsPressed() || @event.IsEcho())return;
        var result=Press(code);if(result!=Error.Ok)_loop.FieldFailed("Original Gear merchant input failed: "+result);
    }
}
