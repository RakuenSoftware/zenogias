using System;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno;

public enum GearPartKind : byte { Armour,Frame,Engine,Accessory,Weapon }
public readonly record struct GearStockEntry(GearPartKind Kind,int Item);
public enum GearShopResult : byte { None,Ok,Unavailable,InsufficientGold,InventoryFull,NoSelection }

public sealed class GearMerchantCatalog
{
    public int Merchant { get; }
    private readonly GearStockEntry[] _stock;
    public ReadOnlySpan<GearStockEntry> Stock => _stock;
    public GearMerchantCatalog(JsonElement source)
    {
        Merchant=source.GetProperty("Merchant").GetInt32();if((uint)Merchant>=30)throw new ArgumentException("Invalid original Gear merchant.");
        _stock=source.GetProperty("Stock").Deserialize<GearStockEntry[]>()!;
        if(_stock.Length>100)throw new ArgumentException("Invalid original Gear stock capacity.");
        foreach(var entry in _stock)if((uint)entry.Kind>4 || entry.Item<=0 || entry.Item>= (entry.Kind==GearPartKind.Frame?180:entry.Kind==GearPartKind.Weapon?100:150))throw new ArgumentException("Invalid original Gear stock item.");
    }
}

/// <summary>Owns the merchant invocation. Money, parts and resources belong to the campaign records.</summary>
public sealed class GearShopState
{
    public GearEquipmentCatalog Equipment { get; }
    private readonly GearMerchantCatalog[] _merchants;
    public ReadOnlySpan<GearMerchantCatalog> Merchants => _merchants;
    public GearMerchantCatalog Merchant { get; private set; }
    public XenoWorld? Campaign { get; private set; }
    public PresentationReceipt? Receipt { get; private set; }
    public GearShopResult Result { get; private set; }
    public bool IsOpen => Receipt.HasValue;
    public CharacterState? Pilot { get; private set; }
    /// <summary>The first screen's arc cursor (work+336h: 0 Exit, 1 Sell, 2 Buy, 3 Tune-up); 801cdd74 starts it on Buy.</summary>
    public int Selection { get; private set; }
    public GearShopState(GearEquipmentCatalog equipment,params GearMerchantCatalog[] merchants)
    {
        if(merchants.Length==0)throw new ArgumentException("A Gear shop requires its original merchant stock.");
        Equipment=equipment;_merchants=merchants;Merchant=merchants[0];
    }
    public bool Request(XenoWorld world,in PresentationReceipt receipt,int merchant)
    {
        if(IsOpen || !receipt.Awaited || world.Battle!=null)return false;
        int index=0;while(index<_merchants.Length && _merchants[index].Merchant!=merchant)index++;if(index==_merchants.Length)return false;
        Pilot=null;
        for(int id=0;id<11;id++)if(world.Roster.TryGet(id,out var pilot) && pilot.Available && (uint)pilot.Gear.Id<20)
        {
            Equipment.Recalculate(pilot);Pilot??=pilot;
        }
        if(Pilot==null)return false;
        Campaign=world;Receipt=receipt;Merchant=_merchants[index];Result=GearShopResult.None;Selection=2;Options=ArcUndimmed=false;Option=OptionCount=0;return true;
    }
    /// <summary>
    /// The first screen's moves (801cde2c over the pad code work+325h, jump table 801c5010): 1 steps the cursor down the arc
    /// (0 wraps to 3), 3 up (4 wraps to 0). Returns false for a code the first screen does not move on.
    /// </summary>
    public bool Move(int code)
    {
        if(!IsOpen)return false;
        if(Options)
        {
            // 801d5a20 (jump table 801c50c8): 1 down (0 wraps to the count - 1), 3 up (the count wraps to 0), 5 back.
            if(code==1){Option=Option==0?OptionCount-1:Option-1;return true;}
            if(code==3){Option=Option+1>=OptionCount?0:Option+1;return true;}
            if(code==5){Options=false;ArcUndimmed=true;return true;}
            return false;
        }
        // 801cdf7c: a moved cursor builds the arc again (801cd838), over the undimmed packets.
        if(code==1){Selection=Selection==0?3:Selection-1;ArcUndimmed=false;return true;}
        if(code==3){Selection=Selection+1>=4?0:Selection+1;ArcUndimmed=false;return true;}
        return false;
    }
    /// <summary>The arc's packets were undimmed in place when the options closed and not built since (801cac20's undim).</summary>
    public bool ArcUndimmed { get; private set; }
    /// <summary>Whether the open entry's options show (801d5828's loop) beside the dimmed arc.</summary>
    public bool Options { get; private set; }
    /// <summary>The option cursor (work+338h) and the open entry's option count (work+33ah).</summary>
    public int Option { get; private set; }
    public int OptionCount { get; private set; }
    /// <summary>
    /// Confirm on an entry other than Exit (801cdc68 -> 801d5828): the entry's options open, <paramref name="count"/> of them
    /// (its row of the program's option table), the cursor on the first (801d5888), Tune-up's on its fourth (801d58b8).
    /// </summary>
    public bool OpenOptions(int count)
    {
        if(!IsOpen || Options || Selection==0 || count<=0)return false;
        OptionCount=count;Option=Selection==3?3:0;Options=true;return true;
    }
    /// <summary>
    /// R1 (pad code 9) and L1 (10) on the first screen or the options: 801d0398 steps its index (801d6fdc) over the listed
    /// pilots (work+30ch, count 801d6fd8; nothing with fewer than two), R1 forward and L1 back, wrapping; the pilot is the
    /// index-th listed character in id order (the same list <see cref="Request"/> walks).
    /// </summary>
    public bool CyclePilot(int code)
    {
        if(!IsOpen || Campaign==null || code is not (9 or 10))return false;
        Span<int> listed=stackalloc int[11];int count=0,index=0;
        for(int id=0;id<11;id++)if(Campaign.Roster.TryGet(id,out var pilot) && pilot.Available && (uint)pilot.Gear.Id<20){if(pilot==Pilot)index=count;listed[count++]=id;}
        if(count<2)return false;
        index=code==9?(index+1<count?index+1:0):(index>0?index-1:count-1);
        return SelectPilot(listed[index]);
    }
    public bool SelectPilot(int id)
    {
        if(Campaign==null || !Campaign.Roster.TryGet(id,out var pilot) || !pilot.Available || (uint)pilot.Gear.Id>=20)return false;
        Pilot=pilot;Equipment.Recalculate(pilot);return true;
    }
    public bool Finish(IFlowControl<XenoWorld> events,in PresentationReceipt receipt)
    {
        if(Receipt!=receipt || !events.Complete(receipt))return false;
        Receipt=null;Campaign=null;Pilot=null;return true;
    }
    public bool Cancel(in PresentationReceipt receipt)
    {
        if(Receipt!=receipt)return false;Receipt=null;Campaign=null;Pilot=null;return true;
    }
    /// <summary>The disc path's close: the purchases are already in the campaign; the request ends.</summary>
    public bool Finish(in PresentationReceipt receipt) => Cancel(receipt);
    public string Name(GearPartKind kind,int item) => kind switch { GearPartKind.Armour=>Equipment.Armour[item].Name,GearPartKind.Frame=>Equipment.Frames[item].Name,GearPartKind.Engine=>Equipment.Engines[item].Name,GearPartKind.Accessory=>Equipment.Accessories[item].Name,GearPartKind.Weapon=>Equipment.Weapons[item].Name,_=>throw new ArgumentOutOfRangeException(nameof(kind)) };
    public string Description(GearPartKind kind,int item) => kind switch { GearPartKind.Armour=>Equipment.Armour[item].Description,GearPartKind.Frame=>Equipment.Frames[item].Description,GearPartKind.Engine=>Equipment.Engines[item].Description,GearPartKind.Accessory=>Equipment.Accessories[item].Description,GearPartKind.Weapon=>Equipment.Weapons[item].Description,_=>throw new ArgumentOutOfRangeException(nameof(kind)) };
    public int Price(GearPartKind kind,int item) => kind switch { GearPartKind.Armour=>Equipment.Armour[item].Price,GearPartKind.Frame=>Equipment.Frames[item].Price,GearPartKind.Engine=>Equipment.Engines[item].Price,GearPartKind.Accessory=>Equipment.Accessories[item].Price,GearPartKind.Weapon=>Equipment.Weapons[item].Price,_=>throw new ArgumentOutOfRangeException(nameof(kind)) };
    public bool Compatible(GearPartKind kind,int item)
    {
        if(Pilot==null)return false;
        uint flags=kind switch { GearPartKind.Armour=>Equipment.Armour[item].Flags,GearPartKind.Frame=>Equipment.Frames[item].Flags,GearPartKind.Engine=>Equipment.Engines[item].Flags,GearPartKind.Accessory=>Equipment.Accessories[item].Flags,GearPartKind.Weapon=>Equipment.Weapons[item].Compatibility,_=>0 };
        return (flags&(1u<<Pilot.Gear.Id))!=0;
    }
    public long UpgradeCost(GearPartKind kind,int item)
    {
        var gear=Pilot?.Gear??throw new InvalidOperationException("No Gear selected.");
        int old=kind switch { GearPartKind.Armour=>gear.ArmourId,GearPartKind.Frame=>gear.FrameId,GearPartKind.Engine=>gear.EngineId,_=>throw new ArgumentOutOfRangeException(nameof(kind)) };
        return Price(kind,item)-(Price(kind,old)>>1);
    }
    public GearShopResult Buy(int row)
    {
        if(Campaign==null || Pilot==null || (uint)row>=Merchant.Stock.Length)return Result=GearShopResult.Unavailable;
        var stock=Merchant.Stock[row];bool upgrade=stock.Kind<=GearPartKind.Engine;
        if(upgrade && !Compatible(stock.Kind,stock.Item))return Result=GearShopResult.Unavailable;
        long cost=upgrade?UpgradeCost(stock.Kind,stock.Item):Price(stock.Kind,stock.Item);
        if(cost>Campaign.Gold)return Result=GearShopResult.InsufficientGold;
        var gear=Pilot.Gear;
        if(upgrade)
        {
            if(stock.Kind==GearPartKind.Armour)gear.ArmourId=stock.Item;else if(stock.Kind==GearPartKind.Frame)gear.FrameId=stock.Item;else gear.EngineId=stock.Item;
            Equipment.Recalculate(Pilot);
        }
        else if(!Campaign.Inventory.Add(stock.Kind==GearPartKind.Weapon?3:4,stock.Item,1))return Result=GearShopResult.InventoryFull;
        Campaign.Gold=(uint)Math.Min(9999999L,Campaign.Gold-cost);return Result=GearShopResult.Ok;
    }
    public GearShopResult Sell(GearPartKind kind,int slot)
    {
        if(Campaign==null || kind is not (GearPartKind.Accessory or GearPartKind.Weapon))return Result=GearShopResult.Unavailable;
        int category=kind==GearPartKind.Weapon?3:4;if((uint)category>=Campaign.Inventory.Categories.Length || (uint)slot>=Campaign.Inventory.Categories[category].Length)return Result=GearShopResult.Unavailable;
        ref var stack=ref Campaign.Inventory.Categories[category][slot];if(stack.Item==0 || stack.Quantity==0)return Result=GearShopResult.NoSelection;
        Campaign.Gold=(uint)Math.Min(9999999L,Campaign.Gold+(Price(kind,stack.Item)>>1));stack.Quantity--;if(stack.Quantity==0)stack=default;return Result=GearShopResult.Ok;
    }
    public long ServiceCost => Pilot==null || Pilot.Gear.Fuel==Pilot.Gear.MaxFuel?0:Math.Max(1,(Pilot.Gear.MaxFuel-Pilot.Gear.Fuel)/100)*10;
    public GearShopResult Service(bool partial=false)
    {
        if(Campaign==null || Pilot==null)return Result=GearShopResult.Unavailable;
        var gear=Pilot.Gear;long cost=ServiceCost;
        if(cost>Campaign.Gold)
        {
            if(!partial)return Result=GearShopResult.InsufficientGold;
            uint units=Campaign.Gold/10;if(Campaign.Gold==0)return Result=GearShopResult.NoSelection;
            gear.Fuel=Math.Min(gear.MaxFuel,gear.Fuel+units*100);Campaign.Gold-=units*10;
        }
        else { Campaign.Gold-=(uint)cost;gear.Fuel=gear.MaxFuel; }
        gear.Hp=gear.MaxHp;return Result=GearShopResult.Ok;
    }
}
