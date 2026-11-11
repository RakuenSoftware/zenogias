using System;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

/// <summary>Keyboard/controller merchant presentation over the actual campaign Gear records.</summary>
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
    private enum Page : byte { Main,Stock,Sell,Confirm,Partial }
    private Page _page;
    private GearPartKind _category;
    private int _choice;
    private bool _service;
    public bool IsOpen => _state!=null;
    public GearShopState? State => _state;
    public Error Open(FieldView owner)
    {
        if(IsOpen || owner.ScriptState?.GearShop is not { Receipt:{ } receipt,Campaign:not null } state)return Error.InvalidParameter;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");_owner=owner;_state=state;_closed=null;_receipt=receipt;_fieldProcessing=owner.Field.IsPhysicsProcessing();
        _loop.Paused=true;owner.Field.SetPhysicsProcess(false);_page=Page.Main;ShowPage();return Error.Ok;
    }
    /// <summary>A disc field's Gear merchant (menu request 5): <paramref name="state"/> already holds the request;
    /// <paramref name="closed"/> runs once the player leaves (the menu service's tail).</summary>
    public Error OpenDisc(GearShopState state,in PresentationReceipt receipt,Action closed)
    {
        if(IsOpen || state.Receipt!=receipt || state.Campaign==null)return Error.InvalidParameter;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");_owner=null;_state=state;_closed=closed;_receipt=receipt;_page=Page.Main;ShowPage();return Error.Ok;
    }
    public void Close()
    {
        var state=_state;if(state==null)return;var owner=_owner;var receipt=_receipt;var closed=_closed;Clear();_owner=null;_state=null;_closed=null;
        if(owner==null){state.Finish(receipt);closed?.Invoke();return;}
        if(owner.ScriptEvents!=null)owner.Field.SetPhysicsProcess(_fieldProcessing);
        _loop.FieldGearShopFinished(owner,receipt);
    }
    public void Cancel(FieldView owner,in PresentationReceipt receipt)
    {
        if(_owner!=owner || _receipt!=receipt)return;Clear();_owner=null;_state=null;
        if(owner.ScriptEvents!=null)owner.Field.SetPhysicsProcess(_fieldProcessing);
    }
    private void Clear()
    {
        if(_root!=null){RemoveChild(_root);_root.QueueFree();_root=null;}
    }
    private void Button(string text,Action pressed,bool disabled=false)
    {
        var button=new Button { Text=text,Disabled=disabled,FocusMode=Control.FocusModeEnum.All,CustomMinimumSize=new Vector2(0,34) };
        button.Pressed+=pressed;_content.AddChild(button);
    }
    private void ShowPage()
    {
        var state=State??throw new InvalidOperationException("The Gear merchant lost its invocation.");var world=state.Campaign!;var pilot=state.Pilot!;var gear=pilot.Gear;
        Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);
        var margin=new MarginContainer();margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text="Gear workshop",HorizontalAlignment=HorizontalAlignment.Center});
        layout.AddChild(new Label {Text=$"{state.Equipment.PilotName(pilot.Id)}   HP {gear.Hp}/{gear.MaxHp}   Fuel {gear.Fuel}/{gear.MaxFuel}   Gold {world.Gold}"});
        layout.AddChild(new Label {Text=$"Frame: {state.Name(GearPartKind.Frame,gear.FrameId)}   Engine: {state.Name(GearPartKind.Engine,gear.EngineId)}   Armor: {state.Name(GearPartKind.Armour,gear.ArmourId)}"});
        var scroll=new ScrollContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};layout.AddChild(scroll);_content=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};scroll.AddChild(_content);
        if(_page==Page.Main)
        {
            for(int id=0;id<11;id++)if(world.Roster.TryGet(id,out var member) && member.Available && (uint)member.Gear.Id<20)
            {
                int choice=id;Button("Select "+state.Equipment.PilotName(id),()=>{state.SelectPilot(choice);ShowPage();},id==pilot.Id);
            }
            foreach(var kind in new[]{GearPartKind.Frame,GearPartKind.Engine,GearPartKind.Armour,GearPartKind.Accessory,GearPartKind.Weapon})
            {
                var selected=kind;Button(kind is GearPartKind.Accessory or GearPartKind.Weapon?"Buy "+kind:"Upgrade "+kind,()=>{_selling=false;_category=selected;_page=Page.Stock;ShowPage();});
            }
            Button("Sell Gear accessories",()=>{_selling=true;_category=GearPartKind.Accessory;_page=Page.Sell;ShowPage();});
            Button("Sell Gear weapons",()=>{_selling=true;_category=GearPartKind.Weapon;_page=Page.Sell;ShowPage();});
            Button($"Restore HP and fuel ({state.ServiceCost} G)",()=>{_service=true;_page=Page.Confirm;ShowPage();});
            Button("Leave",Close);
        }
        else if(_page==Page.Stock)
        {
            bool any=false;for(int row=0;row<state.Merchant.Stock.Length;row++)
            {
                var stock=state.Merchant.Stock[row];if(stock.Kind!=_category)continue;any=true;int choice=row;
                long cost=stock.Kind<=GearPartKind.Engine?state.UpgradeCost(stock.Kind,stock.Item):state.Price(stock.Kind,stock.Item);
                bool unavailable=stock.Kind<=GearPartKind.Engine && !state.Compatible(stock.Kind,stock.Item);
                Button($"{state.Name(stock.Kind,stock.Item)}  {cost} G{(stock.Kind<=GearPartKind.Engine?" after trade-in":"")}\n{state.Description(stock.Kind,stock.Item)}",()=>{_choice=choice;_service=false;_page=Page.Confirm;ShowPage();},unavailable);
            }
            if(!any)_content.AddChild(new Label {Text="No stock available."});
            Button("Back",()=>{_page=Page.Main;ShowPage();});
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
            Button("Back",()=>{_page=Page.Main;ShowPage();});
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
            Button("No",()=>{_page=Page.Main;ShowPage();});
            Button("Yes",()=>
            {
                GearShopResult result;
                if(_service)result=state.Service(_page==Page.Partial);
                else result=_selling?state.Sell(_category,_choice):state.Buy(_choice);
                if(_service && result==GearShopResult.InsufficientGold){_page=Page.Partial;ShowPage();return;}
                _page=Page.Main;ShowPage();_status.Text=result==GearShopResult.Ok?"Done.":result==GearShopResult.InsufficientGold?"Not enough money.":result==GearShopResult.InventoryFull?"No room for more parts.":"Unable to complete this transaction.";
            });
        }
        _status=new Label();layout.AddChild(_status);
        foreach(var child in _content.GetChildren())if(child is Button {Disabled:false} button){button.GrabFocus();break;}
    }
    private bool _selling;
    public override void _Input(InputEvent @event)
    {
        if(!IsOpen)return;
        if(@event.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();if(_page==Page.Main)Close();else{_page=Page.Main;ShowPage();}
        }
    }
}
