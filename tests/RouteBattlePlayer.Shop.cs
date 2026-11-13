using System;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>One explicit medicine plan, played through the ordinary merchant controls. The caller chooses the item
    /// and desired inventory stock; this player never buys equipment, substitutes another item, or accepts a partial plan.</summary>
    public sealed class ShopPlayer
    {
        public int Item { get; }
        public int TargetStock { get; }
        public string Name { get; }
        public string Decision { get; private set; } = "";
        private int _frames;

        public ShopPlayer(MainMenuCatalog catalog, int item, int targetStock)
        {
            if (item is < 1 or > 47 || item >= catalog.Items.Length) throw new ArgumentOutOfRangeException(nameof(item), "Choose an original battle consumable, item 1..47.");
            var definition = catalog.Items[item];
            if ((definition.Availability & 0x40) == 0 || (definition.Flags & 0x8000) == 0 || definition.Factor <= 0 || definition.Debug)
                throw new ArgumentException("The chosen medicine must be usable in battle and restore HP.", nameof(item));
            if (targetStock is < 1 or > 99) throw new ArgumentOutOfRangeException(nameof(targetStock));
            Item=item;TargetStock=targetStock;Name=definition.Name;
        }

        public string? Step(ShopState state, bool opening)
        {
            if (!state.IsOpen || opening || Decision != "" || _frames++ % 4 != 0) return null;
            int row=-1;
            for(int index=0;index<state.Catalog.Stock.Length;index++)
            {
                if(state.Catalog.Stock[index].Item==Item)row=index;
                else if(state.Basket[index]!=0) { Decision="The merchant basket contains an item outside the explicit medicine plan.";return null; }
            }
            if(row<0) { Decision=$"Merchant {state.Catalog.Merchant} does not stock planned medicine {Item} ({Name}).";return null; }
            if(state.Result is not (ShopResult.None or ShopResult.Ok)) { Decision=$"Medicine purchase refused: {state.Result}; item={Item}, gold={state.MoneyOwned}.";return null; }
            int needed=Math.Max(0,TargetStock-state.Owned(row));
            uint cost=checked((uint)needed*state.Catalog.Stock[row].Price);
            if(cost>state.MoneyOwned) { Decision=$"Medicine plan item={Item} ({Name}) owned={state.Owned(row)} target={TargetStock} price={state.Catalog.Stock[row].Price} cost={cost} gold={state.MoneyOwned}: full planned stock is unaffordable.";return null; }
            if(state.Page==ShopPage.Main)
                return needed==0?"ui_cancel":state.Selection==2?"ui_accept":"ui_up";
            if(state.Page==ShopPage.Buy)
            {
                if(needed==0 && state.PurchaseTotal==0)return "ui_cancel";
                int cursor=state.Scroll+state.Cursor;
                if(cursor!=row)return cursor<row?"ui_down":"ui_up";
                if(state.Basket[row]<needed)
                {
                    if(!state.CanBuy(row)) { Decision=$"Medicine plan cannot select item={Item}, owned={state.Owned(row)}, selected={state.Basket[row]}, gold={state.MoneyOwned}.";return null; }
                    return "ui_right";
                }
                if(state.Basket[row]>needed)return "ui_left";
                return "ui_accept";
            }
            if(state.Page==ShopPage.BuyConfirm && needed>0 && state.Basket[row]==needed && state.PurchaseTotal==cost)
                return state.Confirmation?"ui_accept":"ui_left";
            Decision=$"Medicine plan reached an unexpected merchant page: {state.Page}.";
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
