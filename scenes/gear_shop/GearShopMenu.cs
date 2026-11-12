using System;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.Ui;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// The Gear merchant (menu mode 5) over the campaign's Gear records: the one <see cref="GearShopState"/> takes the pad; the
/// first screen, every entry's options and the sub-screens behind them (the lists, Sell, Fuel and their questions) are drawn
/// by the Gear merchant program's routines (<see cref="MenuGearShopScreen"/>, <see cref="MenuGearShopListScreen"/> over
/// <see cref="MenuVram"/>, through the engine's polygon canvas over the 320 x 224 frame).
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
    private MenuProgram? _program;
    private XenoFont? _font;
    private MenuVram? _vram;
    private XenoDisc? _disc;
    private int _vramPilot=-1,_vramTexts=-1;
    private string _vramPage="";
    private CanvasLayer? _retailLayer;
    private ScreenPolygonCanvas? _retailCanvas;
    private readonly MenuFramePresenter _presenter=new();
    /// <summary>The scan decorations while a sub-screen shows (801cf33c's animators), drawn from a random source of their own.</summary>
    private MenuGearShopDecorations _decorations=new();
    private bool _decorating;
    private readonly Random _decorationRandom=new();
    /// <summary>801c78ec's calls since the list or sale opened (the list cursor's glyph phase) and the 60 Hz accumulator.</summary>
    private int _listTicks,_messageFrames;
    /// <summary>The frame of the opening on show (<see cref="MenuGearShopScreen.Opening"/>), -1 once the loop runs.</summary>
    private int _openingFrame=-1;
    /// <summary>The frame of the options' unfold on show (<see cref="MenuGearShopScreen.OptionsOpening"/>), -1 when none.</summary>
    private int _optionsFrame=-1;
    /// <summary>The opening's frames (the arc unfolding, the marks) are on show; presses are lost meanwhile.</summary>
    public bool Opening => _state!=null && (_openingFrame>=0 || _optionsFrame>=0 || _listFrame>=0);
    /// <summary>The frame of a list's entry on show (<see cref="MenuGearShopListScreen.Entering"/>), -1 when none.</summary>
    private int _listFrame=-1;
    private double _accumulator,_gearAccumulator;
    public bool IsOpen => _state!=null;
    public GearShopState? State => _state;
    /// <summary>The packets of the retail frame shown last (null while a sub-screen list shows).</summary>
    public MenuOrderTable? DrawnFrame { get; private set; }

    public Error Open(FieldView owner)
    {
        if(IsOpen || owner.ScriptState?.GearShop is not { Receipt:{ } receipt,Campaign:not null } state)return Error.InvalidParameter;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");_owner=owner;_state=state;_closed=null;_receipt=receipt;_fieldProcessing=owner.Field.IsPhysicsProcessing();
        _loop.Paused=true;owner.Field.SetPhysicsProcess(false);Prepare();ShowPage();return Error.Ok;
    }
    /// <summary>A disc field's Gear merchant (menu request 5): <paramref name="state"/> already holds the request;
    /// <paramref name="closed"/> runs once the player leaves (the menu service's tail).</summary>
    public Error OpenDisc(GearShopState state,in PresentationReceipt receipt,Action closed)
    {
        if(IsOpen || state.Receipt!=receipt || state.Campaign==null)return Error.InvalidParameter;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");_owner=null;_state=state;_closed=closed;_receipt=receipt;Prepare();ShowPage();return Error.Ok;
    }
    public void Close()
    {
        var state=_state;if(state==null)return;var owner=_owner;var receipt=_receipt;var closed=_closed;HideRetail();ReleaseGear();_owner=null;_state=null;_closed=null;
        if(owner==null){state.Finish(receipt);closed?.Invoke();return;}
        if(owner.ScriptEvents!=null)owner.Field.SetPhysicsProcess(_fieldProcessing);
        _loop.FieldGearShopFinished(owner,receipt);
    }
    public void Cancel(FieldView owner,in PresentationReceipt receipt)
    {
        if(_owner!=owner || _receipt!=receipt)return;HideRetail();_owner=null;_state=null;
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
        _vramPilot=_vramTexts=-1;_vramPage="";_decorations=new();_decorating=false;_listTicks=0;_accumulator=0;_openingFrame=0;_optionsFrame=-1;_listFrame=-1;
        if(_retailLayer==null || !IsInstanceValid(_retailLayer))
        {
            // Above the field's scene and dialogue layers, as the main menu.
            _retailLayer=new CanvasLayer {Layer=60,Visible=false};AddChild(_retailLayer);
            // The program's own backdrop: its frame routine clears the drawing area to black before each frame (801cc2c0:
            // ClearImage([work+1d4h], 0, 0, 0): the drawing environment's area at its start); nothing of the field shows behind the menu and the Gear.
            var cleared=new ColorRect {Color=Colors.Black};cleared.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_retailLayer.AddChild(cleared);
            _retailCanvas=MenuFramePresenter.Canvas();_retailLayer.AddChild(_retailCanvas);
        }
        if(_state!=null)PrepareGear(_state);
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
        var table=new MenuOrderTable();var disc=_disc!;var text=MenuText.For(disc);
        if(state.Sale is { } sale)
        {
            Page("sale",()=>{Portraits(world);vram.GearShopSalePage(state,sale,text);});
            if(state.Question is { } asked){Page("sale-q"+asked.Message,()=>vram.MessageLines(asked.Message));MenuGearShopListScreen.Question(program,_font!,state.Selection,asked,_decorations,table);}
            else{vram.GearShopSalePage(state,sale,text);MenuGearShopListScreen.Sale(program,state,_decorations,_listTicks,disc,table);}
        }
        else if(state.List!=null)
        {
            var view=MenuGearShopListScreen.View(disc,program,state,_decorations,_listTicks);
            Page("list",()=>Portraits(world));
            if(state.Question is { } asked){Page("list-q"+asked.Message,()=>vram.MessageLines(asked.Message));MenuGearShopListScreen.Question(program,_font!,state.Selection,asked,_decorations,table);}
            else if(_listFrame>=0){vram.GearShopListPage(view,state,text);if(MenuGearShopListScreen.Entering(program,_font!,MenuGearShopScreen.View(state),_decorations,()=>view,_listFrame,table,state.Selection*4+state.Option)){_listFrame=-1;_listTicks=0;}}
            else{vram.GearShopListPage(view,state,text);MenuGearShopListScreen.Draw(program,view,table);}
        }
        else if(state.Refuelling && state.Question is { } fuel)
        {
            Page("fuel-q"+fuel.Message,()=>vram.MessageLines(fuel.Message));
            MenuGearShopListScreen.Question(program,_font!,state.Selection,fuel,_decorations,table,world.Gold);
        }
        else if(_openingFrame>=0){_vramPage="";if(MenuGearShopScreen.Opening(program,_font!,MenuGearShopScreen.View(state),_openingFrame,table))_openingFrame=-1;}
        else if(_optionsFrame>=0 && state.Options){_vramPage="";if(MenuGearShopScreen.OptionsOpening(program,_font!,MenuGearShopScreen.View(state),state.OptionCount,_optionsFrame,table))_optionsFrame=-1;}
        else{_vramPage="";MenuGearShopScreen.Main(program,_font!,MenuGearShopScreen.View(state),table,_decorating?_decorations:null);}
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
    /// <summary>A sub-screen's VRAM uploads (once per page: the portraits of 801d0220, a question's message lines).</summary>
    private void Page(string page,Action upload){if(_vramPage==page)return;upload();_vramPage=page;}
    private void Portraits(XenoWorld world)
    {
        for(int slot=0;slot<3;slot++)if(world.PartyRecord(slot) is { } member)_vram!.Portrait(slot,member.Id);
    }

    /// <summary>
    /// One pad code (0 Right, 1 down, 2 Left, 3 up, 4 confirm, 5 cancel, 9 R1, 10 L1) through the one state: the first screen's
    /// and the options' moves (<see cref="GearShopState.Move"/>), the pilot switch, Confirm on Exit or Cancel on the first screen
    /// closing, Confirm on an entry opening its options, Confirm on an option opening its list (Buy, Tune-up's parts), Sell's
    /// list or Fuel's question; the lists, the sale and the questions take their own codes.
    /// </summary>
    public Error Press(int code)
    {
        if(_state is not { } state)return Error.InvalidParameter;
        if(_openingFrame>=0 || _optionsFrame>=0 || _listFrame>=0)return Error.Ok;
        bool sub=state.List!=null || state.Sale!=null || state.Refuelling;
        if(state.Sale!=null)state.SalePress(code);
        else if(state.List!=null)state.ListPress(code);
        else if(state.Refuelling)state.QuestionPress(code);
        else if(code is 9 or 10){state.CyclePilot(code);}
        else if(code==4 && !state.Options)
        {
            if(state.Selection==0){Close();return Error.Ok;}
            // 801cd56c: the options unfold over the next frames.
            if(state.OpenOptions(MenuGearShopScreen.OptionCount(_program!,state.Selection))){_optionsFrame=0;_accumulator=0;}
        }
        else if(code==4)
        {
            bool opened=state.Selection==1?state.OpenSale():state.Selection==3 && state.Option==3?state.OpenFuel():state.OpenList();
            // 801cfc60: Confirm on an option starts the decorations.
            if(opened){_decorations.Start();_decorating=true;_listTicks=0;_messageFrames=0;_vramPage="";_vramTexts=-2;}
            // A list (Buy's, Tune-up's parts) opens frame by frame (MenuGearShopListScreen.Entering): its first frame's tick now.
            if(opened && state.List!=null){_listFrame=0;_accumulator=0;_decorations.Tick(_program!,state.Selection*4+state.Option,DecorationRandom);}
        }
        else if(code==5 && !state.Options){Close();return Error.Ok;}
        else state.Move(code);
        // 801cff18: leaving a sub-screen retracts them.
        if(sub && state.List==null && state.Sale==null && !state.Refuelling)_decorations.Close();
        ShowPage();return Error.Ok;
    }

    private void ShowPage()
    {
        var state=State??throw new InvalidOperationException("The Gear merchant lost its invocation.");
        DrawRetail(state);
    }

    /// <summary>60 frames a second: the list cursor's ticks while a list shows and 801cf33c's animators while they run.</summary>
    public override void _PhysicsProcess(double delta)
    {
        if(_state is not { } state || _program==null)return;
        // The Gear's frames (801cbda0's camera step, 801e7d14) at 60 Hz, whatever the menu shows.
        _gearAccumulator+=delta*60;
        while(_gearAccumulator>=1-.000001){_gearAccumulator-=1;ShowGear(state);StepGear(state);}
        if(_openingFrame>=0 || _optionsFrame>=0)
        {
            _accumulator+=delta*60;bool advanced=false;
            while(_accumulator>=1-.000001 && (_openingFrame>=0 || _optionsFrame>=0)){_accumulator-=1;if(_openingFrame>=0)_openingFrame++;else _optionsFrame++;advanced=true;}
            if(advanced)DrawRetail(state);
            if(_openingFrame<0 && _optionsFrame<0)_accumulator=0;
            return;
        }
        if(!_decorating && state.List==null && state.Sale==null && !state.Refuelling)return;
        _accumulator+=delta*60;bool stepped=false;
        while(_accumulator>=1-.000001)
        {
            _accumulator-=1;stepped=true;
            if(state.List!=null || state.Sale!=null)_listTicks++;
            // 801cca40 mode 0 ("HP and fuel are at max."): the message closes on any press or after 3ch frames.
            if(state.Refuelling && state.Question is {Answer:GearShopAnswer.None} && ++_messageFrames>=0x3c){_messageFrames=0;state.QuestionPress(4);_decorations.Close();}
            if(_listFrame>=0)_listFrame++;
            if(_decorating)_decorations.Tick(_program,state.Selection*4+state.Option,DecorationRandom);
            if(_decorations.Lines==0 && _decorations.Box==0 && _decorations.Blips[0]==0 && _decorations.Blips[1]==0)_decorating=false;
        }
        if(stepped)DrawRetail(state);
    }

    private int DecorationRandom(int lo,int hi)=>hi-lo>=0xff?_decorationRandom.Next(256):lo+_decorationRandom.Next(256)%(hi-lo+1);

    public override void _Input(InputEvent @event)
    {
        if(!IsOpen)return;
        int code=@event.IsAction("ui_right")?0:@event.IsAction("ui_down")?1:@event.IsAction("ui_left")?2:@event.IsAction("ui_up")?3:@event.IsAction("ui_accept")?4:@event.IsAction("ui_cancel")?5:@event.IsAction("ui_page_down")?9:@event.IsAction("ui_page_up")?10:-1;
        if(code<0)return;GetViewport().SetInputAsHandled();if(!@event.IsPressed() || @event.IsEcho())return;
        var result=Press(code);if(result!=Error.Ok)_loop.FieldFailed("Original Gear merchant input failed: "+result);
    }
}
