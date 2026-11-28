// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>Explicit medicine plans, played through the ordinary merchant controls. The caller chooses each item
    /// and desired inventory stock; this player never buys equipment, substitutes another item, or accepts a partial plan.
    /// All planned items go into one basket and one confirmed purchase.</summary>
    public sealed class ShopPlayer
    {
        /// <summary>Battle-usable restoratives: HP (8000), EP (4000) or revival (0100).</summary>
        private const int Restorative = 0x8000 | 0x4000 | 0x100;
        public int Item => _plans[0].Item;
        public int TargetStock => _plans[0].Target;
        public string Name { get; }
        public string Decision { get; private set; } = "";
        private readonly (int Item, int Target, string Name)[] _plans;
        private int _frames;

        public ShopPlayer(MainMenuCatalog catalog, int item, int targetStock) : this(catalog, [(item, targetStock)]) { }

        public ShopPlayer(MainMenuCatalog catalog, (int Item, int Target)[] plans)
        {
            if (plans.Length == 0) throw new ArgumentException("At least one medicine plan is required.", nameof(plans));
            _plans = new (int, int, string)[plans.Length];
            for (int index = 0; index < plans.Length; index++)
            {
                var (item, targetStock) = plans[index];
                // Character equipment (encoded bank << 8 | id: 1 weapons, 2 accessories) is bought as the player picks it.
                if (item >> 8 is 1 or 2)
                {
                    int id = item & 255;
                    string gear = item >> 8 == 1 ? (id < catalog.Equipment.Weapons.Length ? catalog.Equipment.Weapons[id].Name : "") : (id < catalog.Equipment.Accessories.Length ? catalog.Equipment.Accessories[id].Name : "");
                    if (id == 0 || gear == "") throw new ArgumentException($"Equipment {item:x} is not in the original tables.", nameof(plans));
                    if (targetStock is < 1 or > 99) throw new ArgumentOutOfRangeException(nameof(plans));
                    for (int other = 0; other < index; other++)
                        if (_plans[other].Item == item) throw new ArgumentException("Each item may be planned once.", nameof(plans));
                    _plans[index] = (item, targetStock, gear); continue;
                }
                if (item is < 1 or > 47 || item >= catalog.Items.Length) throw new ArgumentOutOfRangeException(nameof(plans), "Choose an original battle consumable, item 1..47.");
                var definition = catalog.Items[item];
                // Any battle consumable: restoratives, and the status items a boss plan carries (Speed Star and the like).
                if ((definition.Availability & 0x40) == 0 || definition.Debug)
                    throw new ArgumentException("The chosen item must be a battle consumable.", nameof(plans));
                if (targetStock is < 1 or > 99) throw new ArgumentOutOfRangeException(nameof(plans));
                for (int other = 0; other < index; other++)
                    if (_plans[other].Item == item) throw new ArgumentException("Each medicine may be planned once.", nameof(plans));
                _plans[index] = (item, targetStock, definition.Name);
            }
            Name = string.Join("+", Array.ConvertAll(_plans, plan => plan.Name));
        }

        public string? Step(ShopState state, bool opening)
        {
            if (!state.IsOpen || opening || Decision != "" || _frames++ % 4 != 0) return null;
            var rows = new int[_plans.Length]; var needed = new int[_plans.Length]; uint cost = 0; bool any = false;
            for (int plan = 0; plan < _plans.Length; plan++)
            {
                rows[plan] = -1;
                for (int index = 0; index < state.Catalog.Stock.Length; index++) if (state.Catalog.Stock[index].Item == _plans[plan].Item) rows[plan] = index;
                if (rows[plan] < 0) { Decision = $"Merchant {state.Catalog.Merchant} does not stock planned medicine {_plans[plan].Item} ({_plans[plan].Name})."; return null; }
            }
            for (int index = 0; index < state.Catalog.Stock.Length; index++)
                if (state.Basket[index] != 0 && Array.IndexOf(rows, index) < 0) { Decision = "The merchant basket contains an item outside the explicit medicine plan."; return null; }
            if (state.Result is not (ShopResult.None or ShopResult.Ok)) { Decision = $"Medicine purchase refused: {state.Result}; items={Name}, gold={state.MoneyOwned}."; return null; }
            for (int plan = 0; plan < _plans.Length; plan++)
            {
                needed[plan] = Math.Max(0, _plans[plan].Target - state.Owned(rows[plan]));
                cost = checked(cost + (uint)needed[plan] * state.Catalog.Stock[rows[plan]].Price); any |= needed[plan] > 0;
            }
            if (cost > state.MoneyOwned) { Decision = $"Medicine plan items={Name} cost={cost} gold={state.MoneyOwned}: full planned stock is unaffordable."; return null; }
            if (state.Page == ShopPage.Main)
                return !any ? "ui_cancel" : state.Selection == 2 ? "ui_accept" : "ui_up";
            if (state.Page == ShopPage.Buy)
            {
                if (!any && state.PurchaseTotal == 0) return "ui_cancel";
                int cursor = state.Scroll + state.Cursor;
                for (int plan = 0; plan < _plans.Length; plan++)
                {
                    int row = rows[plan];
                    if (state.Basket[row] == needed[plan]) continue;
                    if (cursor != row) return cursor < row ? "ui_down" : "ui_up";
                    if (state.Basket[row] < needed[plan])
                    {
                        if (!state.CanBuy(row)) { Decision = $"Medicine plan cannot select item={_plans[plan].Item}, owned={state.Owned(row)}, selected={state.Basket[row]}, gold={state.MoneyOwned}."; return null; }
                        return "ui_right";
                    }
                    return "ui_left";
                }
                return "ui_accept";
            }
            bool matched = true;
            for (int plan = 0; plan < _plans.Length; plan++) matched &= state.Basket[rows[plan]] == needed[plan];
            if (state.Page == ShopPage.BuyConfirm && any && matched && state.PurchaseTotal == cost)
                return state.Confirmation ? "ui_accept" : "ui_left";
            Decision = $"Medicine plan reached an unexpected merchant page: {state.Page}.";
            return null;
        }

        /// <summary>The first plan whose stock is still below target after the merchant closed, or null.</summary>
        public string? Shortfall(Func<int, int> quantity)
        {
            foreach (var plan in _plans)
                if (quantity(plan.Item) < plan.Target) return $"item={plan.Item} ({plan.Name}) stock={quantity(plan.Item)} target={plan.Target}";
            return null;
        }
    }

    /// <summary>Sell only the surplus of one explicitly selected bag item, leaving the requested stock.
    /// The merchant's native price and transaction remain authoritative; equipped items are never selected.</summary>
    public sealed class ShopSalePlayer
    {
        public int Item { get; }
        public int KeepStock { get; }
        public bool Complete { get; private set; }
        public string Decision { get; private set; } = "";
        private int _frames;

        public ShopSalePlayer(int item, int keepStock)
        {
            if (item is < 1 or > 255) throw new ArgumentOutOfRangeException(nameof(item), "Choose one ordinary bag item, 1..255.");
            if (keepStock is < 0 or > 99) throw new ArgumentOutOfRangeException(nameof(keepStock));
            Item = item; KeepStock = keepStock;
        }

        public string? Step(ShopState state, bool opening)
        {
            if (!state.IsOpen || opening || Complete || Decision != "" || _frames++ % 4 != 0) return null;
            for (int row = 0; row < state.Basket.Length; row++)
                if (state.Basket[row] != 0) { Decision = "The sale plan encountered a pending purchase."; return null; }
            for (int row = 0; row < state.SaleQuantities.Length; row++)
                if (state.SaleQuantities[row] != 0 && (state.SellingEquipped || row >= state.SaleCount || state.SaleItems[row] != Item))
                { Decision = "The sale basket contains an item outside the explicit plan."; return null; }
            if (state.Result is not (ShopResult.None or ShopResult.Ok))
            { Decision = $"Item sale refused: {state.Result}."; return null; }
            int surplus = Math.Max(0, state.Campaign!.Inventory.Quantity(Item) - KeepStock);
            if (surplus == 0)
            {
                if (state.SaleTotal != 0) { Decision = "The completed sale plan still has a pending basket."; return null; }
                if (state.Page == ShopPage.Main) { Complete = true; return null; }
                return "ui_cancel";
            }
            var sale = state.Catalog.Sale(Item);
            if (!sale.Exists || !sale.Allowed || sale.Price == 0)
            { Decision = $"Merchant {state.Catalog.Merchant} cannot buy planned item {Item}."; return null; }
            if (state.Page == ShopPage.Main) return state.Selection == 1 ? "ui_accept" : "ui_down";
            if (state.Page == ShopPage.Categories) return state.Category == 3 ? "ui_accept" : "ui_down";
            if (state.Page is ShopPage.Sell or ShopPage.SellConfirm)
            {
                if (state.SellingEquipped || state.SaleCategory != 0) { Decision = "The item sale opened an unrelated equipment category."; return null; }
                int row = Array.IndexOf(state.SaleItems, Item, 0, state.SaleCount);
                if (row < 0) { Decision = "The planned item is absent from the sale list."; return null; }
                if (state.Page == ShopPage.Sell)
                {
                    int cursor = state.Scroll + state.Cursor;
                    if (cursor != row) return cursor < row ? "ui_down" : "ui_up";
                    if (state.SaleQuantities[row] < surplus) return "ui_right";
                    if (state.SaleQuantities[row] > surplus) return "ui_left";
                    return "ui_accept";
                }
                if (state.SaleQuantities[row] == surplus && state.SaleTotal == checked((uint)surplus * sale.Price))
                    return state.Confirmation ? "ui_accept" : "ui_left";
            }
            Decision = $"Item sale reached an unexpected merchant page: {state.Page}.";
            return null;
        }
    }
}
