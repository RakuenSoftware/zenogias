// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Flow;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>Original Tune-up controller return refreshes derived Gear fields; purchases never refill resources.</summary>
internal static class GearShopRecalculationContracts
{
    public static void Run(string image,string nativeFile)
    {
        using var disc=XenoDisc.OpenImage(image);
        var catalogs=DiscMenuCatalogs.For(disc);
        using var native=JsonDocument.Parse(File.ReadAllText(nativeFile));
        var world=XenoNewGame.Create(disc);
        foreach(var member in world.Roster.Active.Concat(world.Roster.Inactive))member.Available=member.Id==0;
        var pilot=world.Roster.Get(0);var gear=pilot.Gear;
        // Explicit original-oracle UNIT setup, not a campaign or a resource entitlement.
        gear.FrameId=1;gear.EngineId=5;gear.ArmourId=6;
        gear.Accessories[0]=1;gear.Accessories[1]=1;gear.Accessories[2]=41;
        gear.Hp=867;gear.Fuel=24;world.Gold=13681;
        // The oracle's baseline is its own recomputation (801d6150) of these parts; the merchant's opening recalculates nothing.
        catalogs.GearEquipment.Recalculate(pilot);
        var shop=new GearShopState(catalogs.GearEquipment,catalogs.GearMerchants);
        if(!shop.Request(world,new PresentationReceipt(701,0,1),5))throw new Exception("Original merchant5 did not admit explicit native fixture");
        int checks=0,operations=0;
        void Check(bool value,string reason){checks++;if(!value)throw new Exception(reason);}
        void Match(JsonElement row,string phase)
        {
            Check(gear.FrameId==row.GetProperty("frame").GetInt32(),phase+" frame");
            Check(gear.EngineId==row.GetProperty("engine").GetInt32(),phase+" engine");
            Check(gear.ArmourId==row.GetProperty("armour").GetInt32(),phase+" armour");
            Check(gear.Hp==row.GetProperty("hp").GetInt64(),phase+" current HP/no free fill");
            Check(gear.MaxHp==row.GetProperty("maxHp").GetInt64(),phase+" max HP");
            Check(gear.Fuel==row.GetProperty("fuel").GetInt64(),phase+" current fuel/no free fill");
            Check(gear.MaxFuel==row.GetProperty("maxFuel").GetInt64(),phase+" max fuel");
            Check(gear.EngineOutput==row.GetProperty("output").GetInt32(),phase+" output");
            Check(gear.Armour==row.GetProperty("defence").GetInt32(),phase+" defence");
            Check(world.Gold==row.GetProperty("gold").GetUInt32(),phase+" actual native gold");
            Check(ReferenceEquals(world.Roster.Get(0),pilot)&&ReferenceEquals(pilot.Gear,gear),phase+" replaced canonical owner");
        }
        void Tune(GearPartKind kind)
        {
            if(shop.Options)shop.Move(5);
            while(shop.Selection!=3)shop.Move(3);
            Check(shop.OpenOptions(4),"Tune-up options did not open");
            while(shop.Option!=(int)kind)shop.Move(3);
            Check(shop.OpenList(),"Tune-up list did not open");
        }
        Match(native.RootElement.GetProperty("baseline"),"baseline");
        foreach(var operation in native.RootElement.GetProperty("operations").EnumerateArray())
        {
            string name=operation.GetProperty("operation").GetString()!;
            if(name=="service")
            {
                while(shop.Option!=3)shop.Move(3);
                Check(shop.OpenFuel(),"Native fuel option did not open");
                Check(shop.Question?.Answer==GearShopAnswer.Refuel&&shop.Question.Total==140,"Genuine Fei service quote must use updated1500 capacity");
            }
            else Tune(name=="engine"?GearPartKind.Engine:GearPartKind.Armour);
            foreach(var input in operation.GetProperty("inputs").EnumerateArray())
            {
                int code=input.GetInt32();bool accepted=shop.Question!=null?shop.QuestionPress(code):shop.ListPress(code);
                Check(accepted,name+" rejected original native input "+code);
            }
            Check(shop.List==null&&shop.Question==null,name+" did not return from native list/question");
            Match(operation.GetProperty("after"),name);operations++;
        }
        Check(operations==4,"Native lifecycle fixture omitted engine/armour/cancel/service");
        Console.WriteLine($"GEAR_SHOP_RECALCULATION operations={operations} checks={checks} native_return_refresh=1 no_free_fill=1 canonical_owner=1 PASS");
    }
}
