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
        private ShopPlayer? _shop;
        private ShopSalePlayer? _sale;
        private NameEntryState? _name;
        private string _originalName = "";
        private int[]? _party;
        public string Description { get; private set; } = "";
        public string Decision { get; private set; } = "";
        public int GearPilotsChecked => _gear?.PilotsChecked ?? 0;

        public DiscMenuPlayer((int Item, int Target)[]? medicine = null, int enginePilot = -1, int engineTarget = 0, int sellItem = 0, int sellKeep = 0, int armorPilot = -1, int armorTarget = 0, int framePilot = -1, int frameTarget = 0)
        {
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
                    Description = "party keep=" + string.Join(",", _party);
                    if (state.Changed) Decision = "The party was already exchanged before its input owner started.";
                }
                // Cancel first releases any picked entry, then leaves with the displayed order.
                return Decision == "" && frame % 4 == 0 ? "ui_cancel" : null;
            }
            if (loop.GearShop.IsOpen)
            {
                _gear ??= new GearShopPlayer(_enginePilot,_engineTarget,_armorPilot,_armorTarget,_framePilot,_frameTarget);
                Description = $"Gear service merchant={loop.GearShop.State!.Merchant.Merchant}" + (_enginePilot<0?"":$" engine pilot={_enginePilot} target={_engineTarget}") + (_armorPilot<0?"":$" armor pilot={_armorPilot} target={_armorTarget}") + (_framePilot<0?"":$" frame pilot={_framePilot} target={_frameTarget}");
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

        public void Finish(TitleLoop loop)
        {
            if (_name != null && new string(_name.Text) != _originalName) Decision = "The default-name input changed the displayed name.";
            if (_party != null)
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
