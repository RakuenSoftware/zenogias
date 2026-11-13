using System;
using System.Linq;
using Wol.Engine.Flow;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

internal static class GearShopPlayerContracts
{
    public static void Run(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        var catalogs = DiscMenuCatalogs.For(disc); int checks = 0;
        foreach (string scenario in new[] { "full", "hp", "fuel", "poor", "multiple" })
        {
            var world = XenoNewGame.Create(disc); world.Gold = scenario == "poor" ? 0u : 10000u;
            foreach (var pilot in world.Roster.Active.Concat(world.Roster.Inactive)) pilot.Available = pilot.Id == 0 || scenario == "multiple" && pilot.Id == 2;
            var state = new XenoFieldState(4, 0, catalogs).GearShop!;
            var receipt = new PresentationReceipt(601, 0, 1);
            if (!state.Request(world, receipt, 2)) throw new Exception("Service fixture could not open the original Gear merchant.");
            foreach (var pilot in state.Listed())
            {
                pilot.Gear.Hp = scenario == "full" ? pilot.Gear.MaxHp : pilot.Gear.MaxHp / 2;
                pilot.Gear.Fuel = scenario is "full" or "hp" ? pilot.Gear.MaxFuel : pilot.Gear.MaxFuel - 100;
            }
            var owner = new RouteBattlePlayer.GearShopPlayer(); uint before = world.Gold;
            int[] party = world.Roster.Active.Select(p => p.Id).ToArray(); int[] equipment = state.Listed().Select(p => p.Gear.EngineId).ToArray();
            if (owner.Step(state, true) != null) throw new Exception("The workshop player pressed during the opening.");
            for (int frame = 0; state.IsOpen && owner.Decision == "" && frame < 1000; frame++)
            {
                string? action = owner.Step(state, false); if (action == null) continue;
                int code = action switch { "ui_right" => 0, "ui_down" => 1, "ui_left" => 2, "ui_up" => 3, "ui_accept" => 4, "ui_cancel" => 5, "ui_page_down" => 9, _ => throw new Exception(action) };
                if (state.Refuelling) state.QuestionPress(code);
                else if (code == 9) state.CyclePilot(code);
                else if (code == 4 && !state.Options) { if (state.Selection == 0) state.Cancel(receipt); else state.OpenOptions(state.Selection == 3 ? 4 : 2); }
                else if (code == 4) { if (state.Selection != 3 || state.Option != 3) throw new Exception("Service policy opened equipment."); state.OpenFuel(); }
                else state.Move(code);
            }
            if (scenario == "poor")
            {
                if (owner.Decision == "" || !state.IsOpen || world.Gold != before || world.Roster.Get(0).Gear.Fuel == world.Roster.Get(0).Gear.MaxFuel) throw new Exception("An unaffordable service failed to preserve the decision.");
            }
            else
            {
                if (state.IsOpen || owner.Decision != "") throw new Exception($"Service policy did not leave {scenario}: {owner.Decision}");
                foreach (var pilot in world.Roster.Active.Concat(world.Roster.Inactive).Where(p => p.Available))
                    if (pilot.Gear.Hp != pilot.Gear.MaxHp || pilot.Gear.Fuel != pilot.Gear.MaxFuel) throw new Exception($"Service left pilot {pilot.Id} damaged.");
                uint expected = scenario is "full" or "hp" ? before : before - (scenario == "multiple" ? 20u : 10u);
                if (world.Gold != expected) throw new Exception($"Service {scenario} spent {before - world.Gold}, expected {before - expected}.");
            }
            if (!party.SequenceEqual(world.Roster.Active.Select(p => p.Id)) || !equipment.SequenceEqual(world.Roster.Active.Concat(world.Roster.Inactive).Where(p => p.Available).OrderBy(p => p.Id).Select(p => p.Gear.EngineId))) throw new Exception("Service altered party or equipment.");
            checks++;
        }
        Console.WriteLine($"XENO_GEAR_SERVICE_PLAYER checks={checks} failed=0");
    }
}
