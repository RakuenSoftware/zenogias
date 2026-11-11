using System;
using System.Collections.Generic;

namespace Xeno.Tests.Domain;

/// <summary>
/// A formation linked once per party slot order (asset_pipeline MountedPartyChoice) opens the ordering of the live packed
/// party (801e53dc..801e547c: party slots that pass the recruited and frame words, in slot order) and refuses any other.
/// </summary>
internal static class PartyOrderBattleContracts
{
    private static XenoWorld World(params int[] party)
    {
        var world=new XenoWorld();
        for(int id=0;id<11;id++)world.Roster.AddInactive(new CharacterState(id){Available=true,Hp=100,MaxHp=100});
        world.Roster.SetActive(party);world.PartyFrameMask=0x7ff;return world;
    }

    public static void Run()
    {
        int assertions=0;void Check(bool condition,string message){if(!condition)throw new Exception(message);assertions++;}
        var request=new BattleHandoff(70,15,false,null);
        var fixedParty=new Dictionary<string,string>{["battle.70.15"]="a.json",["battle.70.15.combat"]="b.json",["battle.70.15.cinematic"]="c.json"};
        // A formation linked for one declared party keeps its plain key, whatever the live order.
        Check(request.AssetKey(fixedParty,World(3,0))=="battle.70.15","A single-roster battle changed its key.");
        Check(request.AssetKey(fixedParty,null)=="battle.70.15","A single-roster battle needed the campaign.");
        var ordered=new Dictionary<string,string>{["battle.70.15.parties"]="p.json",["battle.70.15.party.0-3"]="a.json",["battle.70.15.party.3-0"]="b.json"};
        Check(request.AssetKey(ordered,World(0,3))=="battle.70.15.party.0-3","The leader order did not select its ordering.");
        Check(request.AssetKey(ordered,World(3,0))=="battle.70.15.party.3-0","Bart leading did not select his ordering.");
        // The frame word masks a member out of the packed fighters (fe 3b): Bart fights alone, an order not installed.
        var masked=World(0,3);masked.PartyFrameMask&=~1u;
        try{request.AssetKey(ordered,masked);Check(false,"A masked fighter selected an ordering.");}
        catch(InvalidOperationException error){Check(error.Message.Contains("party=3"),"The refusal does not name the packed party.");}
        // A recruited bit that is clear also leaves the slot out of the packing.
        var absent=World(0,2,3);absent.Roster.Get(2).Available=false;
        Check(request.AssetKey(ordered,absent)=="battle.70.15.party.0-3","An unavailable member was packed into the order.");
        try{request.AssetKey(ordered,World(2,0));Check(false,"An uninstalled order was accepted.");}
        catch(InvalidOperationException error){Check(error.Message.Contains("No battle is installed for this party order"),"Unexpected refusal: "+error.Message);}
        try{request.AssetKey(ordered,null);Check(false,"A per-order battle was opened without a campaign.");}
        catch(InvalidOperationException){assertions++;}
        Console.WriteLine($"XENO_PARTY_ORDER_BATTLE_PASS assertions={assertions}");
    }
}
