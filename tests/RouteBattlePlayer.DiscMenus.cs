// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>Deliberate normal-pad choices for the field's owned menus: keep the displayed name and party,
    /// and use the shared affordable Gear service player. Item merchants follow explicit purchase or surplus-sale plans.</summary>
    public sealed class DiscMenuPlayer
    {
        private readonly (int Item, int Target)[] _medicine;
        private readonly int _enginePilot, _engineTarget, _sellItem, _sellKeep, _armorPilot, _armorTarget, _framePilot, _frameTarget;
        private int _frames;
        private GearShopPlayer? _gear;
        private readonly (int Item, int Target)[] _gearAccessories;
        private ShopPlayer? _shop;
        private ShopSalePlayer? _sale;
        private NameEntryState? _name;
        private string _originalName = "";
        private int[]? _party;
        private int[]? _partyPlan;
        private readonly System.Collections.Generic.Queue<int[]?>? _partyPlans;
        private int _partyTries;
        public string Description { get; private set; } = "";
        public string Decision { get; private set; } = "";
        public int GearPilotsChecked => _gear?.PilotsChecked ?? 0;

        public DiscMenuPlayer((int Item, int Target)[]? medicine = null, int enginePilot = -1, int engineTarget = 0, int sellItem = 0, int sellKeep = 0, int armorPilot = -1, int armorTarget = 0, int framePilot = -1, int frameTarget = 0, System.Collections.Generic.Queue<int[]?>? partyPlans = null, (int Item, int Target)[]? gearAccessories = null)
        {
            _gearAccessories = gearAccessories ?? [];
            _partyPlans = partyPlans;
            _medicine = medicine ?? []; _enginePilot = enginePilot; _engineTarget = engineTarget;
            _sellItem = sellItem; _sellKeep = sellKeep; _armorPilot = armorPilot; _armorTarget = armorTarget; _framePilot = framePilot; _frameTarget = frameTarget;
        }

        public string? Step(TitleLoop loop)
        {
            int frame = _frames++;
            if (loop.NameEntry.IsOpen)
            {
                if (_name == null)
                {
                    _name = loop.NameEntry.State!; _originalName = new string(_name.Text);
                    Description = $"name slot={_name.Target.Index} keep=\"{_originalName}\"";
                }
                if (loop.GetViewport().GuiGetFocusOwner()?.Name.ToString() != "End")
                {
                    if (frame > 30) Decision = "Name entry did not focus its default End button.";
                    return null;
                }
                return frame % 4 == 0 ? "ui_accept" : null;
            }
            if (loop.PartyOrganization.IsOpen)
            {
                var state = loop.PartyOrganization.State!;
                if (_party == null)
                {
                    _party = state.Party.ToArray();
                    // --party: each organisation screen takes the next plan in order (null keeps the shown party).
                    _partyPlan = _partyPlans is { Count: > 0 } ? _partyPlans.Dequeue() : null;
                    Description = (_partyPlan == null ? "party keep=" : $"party plan={string.Join("+", _partyPlan)} shown=") + string.Join(",", _party) + " reserve=" + string.Join(",", state.Reserve.ToArray());
                    if (state.Changed) Decision = "The party was already exchanged before its input owner started.";
                }
                if (Decision != "" || frame % 4 != 0) return null;
                // --party: exchange (801cab48) each shown member outside the plan with a planned reserve member, as a player
                // does: the party column's slot (left, up/down), confirm, the reserve row (down), confirm.
                if (_partyPlan != null && PartyStep(state) is { } exchange) return exchange;
                // Cancel first releases any picked entry, then leaves with the displayed order (801cae4c).
                return Decision == "" ? "ui_cancel" : null;
            }
            if (loop.GearShop.IsOpen)
            {
                if (_gear == null)
                {
                    // One line per listed pilot and stocked part: the numbers a player compares on the Tune-up / Buy lists.
                    var shop = loop.GearShop.State!; var eq = shop.Equipment;
                    foreach (var pilot in shop.Listed()) Godot.GD.Print($"DISC_OPENING gear_pilot id={pilot.Id} frame={pilot.Gear.FrameId}:{eq.Frames[pilot.Gear.FrameId].Name}/hp{eq.Frames[pilot.Gear.FrameId].MaxHp} engine={pilot.Gear.EngineId}:{eq.Engines[pilot.Gear.EngineId].Name}/out{eq.Engines[pilot.Gear.EngineId].Output}/fuel{eq.Engines[pilot.Gear.EngineId].MaxFuel} armour={pilot.Gear.ArmourId}:{eq.Armour[pilot.Gear.ArmourId].Name}/def{eq.Armour[pilot.Gear.ArmourId].Defence}/edef{eq.Armour[pilot.Gear.ArmourId].EtherDefence} accessories={string.Join(',', pilot.Gear.Accessories)}");
                    foreach (var e in shop.Merchant.Stock.ToArray()) Godot.GD.Print($"DISC_OPENING gear_stock {e.Kind}:{e.Item} {shop.Name(e.Kind, e.Item)} price={shop.Price(e.Kind, e.Item)} " + e.Kind switch { GearPartKind.Frame => $"hp{eq.Frames[e.Item].MaxHp} flags{eq.Frames[e.Item].Flags:x}", GearPartKind.Engine => $"out{eq.Engines[e.Item].Output} fuel{eq.Engines[e.Item].MaxFuel} flags{eq.Engines[e.Item].Flags:x}", GearPartKind.Armour => $"def{eq.Armour[e.Item].Defence} edef{eq.Armour[e.Item].EtherDefence} flags{eq.Armour[e.Item].Flags:x}", GearPartKind.Accessory => $"power{eq.Accessories[e.Item].Power} def{eq.Accessories[e.Item].Defence} effect{eq.Accessories[e.Item].Effect}:{eq.Accessories[e.Item].EffectValue} flags{eq.Accessories[e.Item].Flags:x}", _ => "" });
                }
                _gear ??= new GearShopPlayer(_enginePilot,_engineTarget,_armorPilot,_armorTarget,_framePilot,_frameTarget,_gearAccessories);
                Description = $"Gear service merchant={loop.GearShop.State!.Merchant.Merchant}" + (_enginePilot<0?"":$" engine pilot={_enginePilot} target={_engineTarget}") + (_armorPilot<0?"":$" armor pilot={_armorPilot} target={_armorTarget}") + (_framePilot<0?"":$" frame pilot={_framePilot} target={_frameTarget}") + (_gearAccessories.Length==0?"":" accessories="+string.Join(',', Array.ConvertAll(_gearAccessories, plan => $"{plan.Item}:{plan.Target}"))) + " stock="+string.Join(' ', System.Linq.Enumerable.Select(loop.GearShop.State!.Merchant.Stock.ToArray(), e => $"{e.Kind}:{e.Item}"));
                var action = _gear.Step(loop.GearShop.State!, loop.GearShop.Opening);
                Decision = _gear.Decision; return action;
            }
            if (loop.Shop.IsOpen)
            {
                var state = loop.Shop.State!;
                if (_sellItem != 0)
                {
                    _sale ??= new ShopSalePlayer(_sellItem, _sellKeep);
                    if (!_sale.Complete)
                    {
                        Description = $"sell surplus item={_sellItem} keep={_sellKeep} merchant={state.Catalog.Merchant}";
                        string? action = _sale.Step(state, loop.Shop.Opening); Decision = _sale.Decision; return action;
                    }
                }
                if (_medicine.Length == 0 && _sale?.Complete == true) return frame % 4 == 0 ? "ui_cancel" : null;
                if (_medicine.Length == 0) Decision = $"Merchant {state.Catalog.Merchant} opened with gold={state.MoneyOwned}; a deliberate trade plan is required.";
                else
                {
                    // Each merchant serves the planned items it stocks; plans for other merchants wait for theirs.
                    if (_shop == null)
                    {
                        var stocked = Array.FindAll(_medicine, plan => Array.Exists(state.Catalog.Stock.ToArray(), entry => entry.Item == plan.Item));
                        if (stocked.Length == 0) { Description = $"no planned item at merchant={state.Catalog.Merchant}"; return frame % 4 == 0 && !loop.Shop.Opening ? "ui_cancel" : null; }
                        _shop = new ShopPlayer(DiscMenuCatalogs.For(loop.Disc).MainMenu, stocked);
                    }
                    Description = $"medicine {string.Join(',', Array.ConvertAll(_medicine, plan => $"{plan.Item}:{plan.Target}"))} ({_shop.Name}) merchant={state.Catalog.Merchant}";
                    string? action = _shop.Step(state, loop.Shop.Opening); Decision = _shop.Decision; return action;
                }
            }
            else if (Description == "") Decision = "The field opened a menu without a normal-pad player.";
            return null;
        }

        /// <summary>The next press toward the planned membership, or null once the shown party holds exactly the plan.</summary>
        private string? PartyStep(PartyOrganizationState state)
        {
            var party = state.Party; var reserve = state.Reserve;
            int slot = -1, row = -1;
            for (int s = 0; s < party.Length && slot < 0; s++) if (Array.IndexOf(_partyPlan!, party[s]) < 0) slot = s;
            foreach (int wanted in _partyPlan!)
                if (party.IndexOf(wanted) < 0) { row = reserve.IndexOf(wanted); if (row < 0 || row >= PartyOrganizationState.ReserveRows) { Decision = $"Planned member {wanted} is not in the first {PartyOrganizationState.ReserveRows} reserve rows ({string.Join(",", reserve.ToArray())})."; return null; } break; }
            if (slot < 0 && row < 0) return state.Picked ? "ui_cancel" : null;
            if (slot < 0 || row < 0) { Decision = $"The plan {string.Join("+", _partyPlan!)} does not match the shown party size ({string.Join(",", party.ToArray())}): the screen only exchanges members."; return null; }
            if (party[slot] < 0 || state.Locked(party[slot]) || state.Locked(reserve[row])) { Decision = $"Party slot {slot} ({party[slot]}) or reserve {reserve[row]} is empty or locked; the screen refuses that exchange."; return null; }
            if (++_partyTries > 200) { Decision = "The party plan did not complete within 200 presses."; return null; }
            if (!state.Picked)
            {
                if (state.Side != PartySide.Party) return "ui_left";
                if (state.Row != slot) return (slot - state.Row + PartyOrganizationState.PartySlots) % PartyOrganizationState.PartySlots == 1 ? "ui_down" : "ui_up";
                return "ui_accept";
            }
            if (state.PickedSide != PartySide.Party || state.PickedRow != slot) return "ui_cancel";
            if (state.Row != row) return state.Row < row ? "ui_down" : "ui_up";
            return "ui_accept";
        }

        public void Finish(TitleLoop loop)
        {
            if (_name != null && new string(_name.Text) != _originalName) Decision = "The default-name input changed the displayed name.";
            if (_party != null && _partyPlan != null)
            {
                var active = loop.Campaign?.Roster.Active;
                if (active == null || active.Count != _partyPlan.Length || System.Linq.Enumerable.Any(_partyPlan, id => !System.Linq.Enumerable.Any(active, member => member.Id == id)))
                    Decision = "The party input did not reach the planned membership.";
                else Description += " now=" + string.Join(",", System.Linq.Enumerable.Select(active, member => member.Id));
            }
            else if (_party != null)
            {
                int slot = 0;
                foreach (int member in _party)
                    if (member >= 0 && (loop.Campaign == null || slot >= loop.Campaign.Roster.Active.Count || loop.Campaign.Roster.Active[slot++].Id != member))
                        Decision = "The party input did not preserve the displayed order.";
                if (loop.Campaign == null || slot != loop.Campaign.Roster.Active.Count) Decision = "The party input did not preserve the displayed membership.";
            }
            if (_gear != null && _enginePilot>=0 && (loop.Campaign==null || !loop.Campaign.Roster.TryGet(_enginePilot,out var planned) || planned.Gear.EngineId!=_engineTarget))
                Decision="The Gear menu closed before the explicit engine plan completed.";
            if (_gear != null && _armorPilot>=0 && (loop.Campaign==null || !loop.Campaign.Roster.TryGet(_armorPilot,out var armored) || armored.Gear.ArmourId!=_armorTarget))
                Decision="The Gear menu closed before the explicit armor plan completed.";
            if (_gear != null && _framePilot>=0 && (loop.Campaign==null || !loop.Campaign.Roster.TryGet(_framePilot,out var framed) || framed.Gear.FrameId!=_frameTarget))
                Decision="The Gear menu closed before the explicit frame plan completed.";
            if (_shop != null)
            {
                var campaign = loop.Campaign;
                if (campaign == null) Decision = "The medicine menu closed without a campaign.";
                else if (_shop.Shortfall(item => campaign.Inventory.Quantity(item)) is { } shortfall) Decision = "The medicine menu closed below the explicit stock target: " + shortfall;
            }
            if (_sale != null && (!_sale.Complete || loop.Campaign == null || loop.Campaign.Inventory.Quantity(_sellItem) > _sellKeep))
                Decision = "The merchant closed before the explicit surplus sale completed.";
        }
    }
}
