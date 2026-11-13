using System;
using System.Linq;
using Wol.Engine.Flow;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

internal static class ShopPlayerContracts
{
    public static void Run(string image)
    {
        using var disc=XenoDisc.OpenImage(image);var catalogs=DiscMenuCatalogs.For(disc);
        var merchant=catalogs.Merchants.Single(m=>m.Merchant==2);var stock=merchant.Stock.ToArray();var medicine=catalogs.MainMenu.Items[1];
        if(stock.Single(s=>s.Item==1).Price!=20 || medicine.Availability!=0xc0 || medicine.Flags!=0x8000 || medicine.Factor!=1)throw new Exception("Original Dazil Aquasol stock/definition differs from the qualified medicine plan.");
        int cases=0;
        foreach(var fixture in new[]{(Owned:0,Gold:425u),(Owned:3,Gold:425u),(Owned:12,Gold:0u),(Owned:0,Gold:199u)})
        {
            var world=XenoNewGame.Create(disc);world.Gold=fixture.Gold;
            if(fixture.Owned!=0 && !world.Inventory.Add(0,1,fixture.Owned))throw new Exception("Medicine fixture could not initialize its bag.");
            var other=stock.Where(s=>s.Item!=1).Select(s=>(s.Item,Count:world.Inventory.Quantity(s.Item))).ToArray();
            var receipt=new PresentationReceipt(710,0,1);var state=new ShopState(merchant);state.Request(world,receipt,2);
            var player=new RouteBattlePlayer.ShopPlayer(catalogs.MainMenu,1,10);
            if(player.Step(state,true)!=null)throw new Exception("Medicine player pressed during the opening.");
            for(int frame=0;frame<1000 && state.Page!=ShopPage.Closed && player.Decision=="";frame++)
            {
                string? action=player.Step(state,false);if(action==null)continue;
                int code=action switch{"ui_right"=>0,"ui_down"=>1,"ui_left"=>2,"ui_up"=>3,"ui_accept"=>4,"ui_cancel"=>5,_=>throw new Exception(action)};
                state.Press(code,world.PartyFrameMask);
            }
            if(fixture.Gold==199)
            {
                if(player.Decision=="" || world.Gold!=199 || world.Inventory.Quantity(1)!=0 || state.PurchaseTotal!=0)throw new Exception("Unaffordable medicine plan spent gold or selected a partial purchase.");
            }
            else
            {
                int bought=Math.Max(0,10-fixture.Owned);uint expected=fixture.Gold-(uint)bought*20;
                if(player.Decision!="" || state.Page!=ShopPage.Closed || world.Inventory.Quantity(1)!=fixture.Owned+bought || world.Gold!=expected)throw new Exception($"Medicine plan diverged: {fixture} owned={world.Inventory.Quantity(1)} gold={world.Gold} page={state.Page} decision={player.Decision}");
            }
            if(other.Any(s=>world.Inventory.Quantity(s.Item)!=s.Count))throw new Exception("Medicine plan changed unrelated stock.");
            cases++;
        }
        foreach(int invalid in new[]{6,50,0x101})
        {
            bool refused=false;try{_=new RouteBattlePlayer.ShopPlayer(catalogs.MainMenu,invalid,10);}catch(ArgumentException){refused=true;}
            if(!refused)throw new Exception("Medicine player accepted EP-only, field-only or equipment stock.");cases++;
        }
        {
            var world=XenoNewGame.Create(disc);world.Gold=425;var state=new ShopState(merchant);state.Request(world,new PresentationReceipt(711,0,1),2);state.Press(4,world.PartyFrameMask);
            int other=Array.FindIndex(stock,s=>s.Item==6);for(int i=0;i<other;i++)state.Press(1,world.PartyFrameMask);state.Press(0,world.PartyFrameMask);
            var player=new RouteBattlePlayer.ShopPlayer(catalogs.MainMenu,1,10);player.Step(state,false);
            if(player.Decision=="" || state.Basket[other]!=1 || world.Gold!=425)throw new Exception("Medicine player silently accepted or altered an unrelated basket.");cases++;
        }
        {
            var other=catalogs.Merchants.First(m=>!m.Stock.ToArray().Any(s=>s.Item==1));var world=XenoNewGame.Create(disc);world.Gold=425;
            var state=new ShopState(other);state.Request(world,new PresentationReceipt(712,0,1),other.Merchant);
            var player=new RouteBattlePlayer.ShopPlayer(catalogs.MainMenu,1,10);player.Step(state,false);
            if(player.Decision=="" || world.Gold!=425 || state.PurchaseTotal!=0)throw new Exception("Medicine player substituted another merchant item.");cases++;
        }
        Console.WriteLine($"XENO_SHOP_MEDICINE_PLAYER cases={cases} item=1 target=10 price=20 battle_hp=50 failed=0");
    }
}
