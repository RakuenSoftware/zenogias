using System;
using System.Threading.Tasks;
using Godot;

namespace Xeno.Tests;

/// <summary>
/// Playing the Gear merchant as a player does, with the pad: its first screen and options are the retail drawing, so the
/// validators move the arc cursor (Up / Down), confirm, switch pilots (R1), walk the lists behind the options (Down to a row,
/// Right to choose one more, Confirm, Left onto Yes) and cancel out, as on the console.
/// </summary>
public static class GearShopPlay
{
    /// <summary>One press of <paramref name="action"/> (pressed, a frame, released, a frame).</summary>
    public static async Task Tap(Node node,string action)
    {
        Input.ParseInputEvent(new InputEventAction {Action=action,Pressed=true});
        await node.ToSignal(node.GetTree(),SceneTree.SignalName.ProcessFrame);
        Input.ParseInputEvent(new InputEventAction {Action=action,Pressed=false});
        await node.ToSignal(node.GetTree(),SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>The entry and option a part kind is bought or upgraded under: Buy (2) Parts 0 / Weapons 1, Tune-up (3) Armor 0,
    /// Frame 1, Engine 2 (Fuel 3 is the refuel).</summary>
    public static (int Entry,int Option) Where(GearPartKind kind) => kind switch
    {
        GearPartKind.Accessory=>(2,0),GearPartKind.Weapon=>(2,1),GearPartKind.Armour=>(3,0),GearPartKind.Frame=>(3,1),GearPartKind.Engine=>(3,2),
        _=>throw new ArgumentOutOfRangeException(nameof(kind))
    };
    public const int TuneUp=3,Fuel=3;

    /// <summary>Waits out the merchant's opening (the arc unfolding): a press during it is lost, as in the original.</summary>
    public static async Task Opened(Node node,GearShopMenu menu)
    {
        for(int frame=0;menu.Opening;frame++)
        {
            if(frame>600)throw new InvalidOperationException("The Gear merchant's opening never ended.");
            await node.ToSignal(node.GetTree(),SceneTree.SignalName.ProcessFrame);
        }
    }

    /// <summary>From the first screen or any entry's options: back to the first screen, Up to <paramref name="entry"/>,
    /// Confirm, Down to <paramref name="option"/>, Confirm (the option's sub-screen opens).</summary>
    public static async Task Choose(Node node,GearShopMenu menu,int entry,int option)
    {
        var shop=menu.State??throw new InvalidOperationException("The Gear merchant is not open.");
        await Opened(node,menu);
        for(int i=0;i<4 && shop.Options;i++)await Tap(node,"ui_cancel");
        for(int i=0;i<4 && shop.Selection!=entry;i++)await Tap(node,"ui_up");
        if(shop.Selection!=entry)throw new InvalidOperationException($"The Gear merchant's arc did not reach entry {entry}.");
        await Tap(node,"ui_accept");await Opened(node,menu);
        for(int i=0;i<4 && shop.Option!=option;i++)await Tap(node,"ui_down");
        if(!shop.Options || shop.Option!=option)throw new InvalidOperationException($"The Gear merchant's options did not reach option {option} of entry {entry}.");
        await Tap(node,"ui_accept");
    }

    /// <summary>R1 until <paramref name="pilot"/> is the pilot shown.</summary>
    public static async Task Pilot(Node node,GearShopMenu menu,int pilot)
    {
        var shop=menu.State??throw new InvalidOperationException("The Gear merchant is not open.");
        await Opened(node,menu);
        for(int i=0;i<12 && shop.Pilot!.Id!=pilot;i++)await Tap(node,"ui_page_down");
        if(shop.Pilot!.Id!=pilot)throw new InvalidOperationException($"R1 never showed pilot {pilot}.");
    }

    /// <summary>Answers the question showing with Yes (Left, Confirm); a notice first (no cursor) is confirmed.</summary>
    public static async Task Yes(Node node,GearShopMenu menu)
    {
        var shop=menu.State!;
        if(shop.Question is {Cursor:false})await Tap(node,"ui_accept");
        if(shop.Question==null)throw new InvalidOperationException("The Gear merchant asks nothing.");
        await Tap(node,"ui_left");await Tap(node,"ui_accept");
    }

    /// <summary>Buys (Parts, Weapons) or puts on (Armor, Frame, Engine) <paramref name="item"/>: its option chosen, Down to its row,
    /// Right once on Buy, Confirm, Yes. Returns false when the merchant asks nothing (nothing to pay).</summary>
    public static async Task<bool> Get(Node node,GearShopMenu menu,GearPartKind kind,int item)
    {
        var shop=menu.State!;var (entry,option)=Where(kind);await Choose(node,menu,entry,option);
        var list=shop.List??throw new InvalidOperationException("The Gear merchant's list did not open.");
        int index=Array.IndexOf(list.Items,item);if(index<0)throw new InvalidOperationException($"The Gear merchant does not list {kind} {item}.");
        for(int i=0;i<index;i++)await Tap(node,"ui_down");
        if(!list.Tune)await Tap(node,"ui_right");
        await Tap(node,"ui_accept");if(shop.Question==null){await Tap(node,"ui_cancel");return false;}
        await Yes(node,menu);if(shop.List!=null)throw new InvalidOperationException("The Gear merchant's list stayed open after Yes.");
        return true;
    }

    /// <summary>Tune-up's Fuel: its question answered Yes, and "Buy as much as possible?" too when the gold falls short.</summary>
    public static async Task Refuel(Node node,GearShopMenu menu)
    {
        var shop=menu.State!;await Choose(node,menu,TuneUp,Fuel);
        if(shop.Question is {Cursor:false}){await Tap(node,"ui_accept");return;}
        await Yes(node,menu);if(shop.Question!=null)await Yes(node,menu);
    }

    /// <summary>Cancel until the merchant closes.</summary>
    public static async Task Leave(Node node,GearShopMenu menu)
    {
        await Opened(node,menu);
        for(int i=0;i<6 && menu.IsOpen;i++)await Tap(node,"ui_cancel");
        if(menu.IsOpen)throw new InvalidOperationException("The Gear merchant did not close on Cancel.");
    }
}
