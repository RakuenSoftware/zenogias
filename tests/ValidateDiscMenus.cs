// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// The disc path's menus with real input: enters --field=N from New Game's campaign, presses the menu button (Triangle,
/// pad 0x10) once the player has control, walks the main menu to Items, Equip and Status and out, then has --talk=A's
/// entry 2 requested (analysis only: the request a talk to that actor makes, so the merchant's own script runs its dialogue
/// and fe 59) and buys in the merchant screen. Captures each screen. Reports the menu words and the reruns.
/// Args: --disc-root=PATH --field=N --talk=A [--capture-prefix=P]
/// </summary>
public partial class ValidateDiscMenus : Node
{
    private string _prefix = "user://disc-menus";
    private int _captures;
    private bool _gearService;
    private int _enginePilot=-1,_engineTarget,_armorPilot=-1,_armorTarget;
    private readonly System.Collections.Generic.List<(int Item,int Target)> _gearAccessories=new();
    private int _medicineItem=-1,_medicineTarget;
    private int _sellItem=-1,_sellKeep;

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            int field = 6, talk = -1, at = -1; bool menu = true, menuAfterShop = false; string[] skips = []; string worldCard="";
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                string Value() => arg[(arg.IndexOf('=') + 1)..];
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(Value());
                else if (arg.StartsWith("--talk=", StringComparison.Ordinal)) talk = int.Parse(Value());
                else if (arg.StartsWith("--capture-prefix=", StringComparison.Ordinal)) _prefix = Value();
                else if (arg == "--no-menu") menu = false;
                else if (arg == "--menu-after-shop") menuAfterShop = true;
                else if (arg == "--gear-service") _gearService = true;
                // --gear-accessory=ITEM:TARGET_STOCK: the Gear service also buys that Gear accessory on Buy / Parts (as --buy-gear-accessory).
                else if(arg.StartsWith("--gear-accessory=",StringComparison.Ordinal)){var parts=Value().Split(':');if(parts.Length!=2)throw new ArgumentException("--gear-accessory=ITEM:TARGET_STOCK");_gearAccessories.Add((int.Parse(parts[0]),int.Parse(parts[1])));_gearService=true;}
                else if(arg.StartsWith("--gear-armor=",StringComparison.Ordinal)){var parts=Value().Split(':');if(parts.Length!=2)throw new ArgumentException("--gear-armor=PILOT:ARMOR");_armorPilot=int.Parse(parts[0]);_armorTarget=int.Parse(parts[1]);_gearService=true;}
                else if(arg.StartsWith("--gear-engine=",StringComparison.Ordinal)){var parts=Value().Split(':');if(parts.Length!=2)throw new ArgumentException("--gear-engine=PILOT:ENGINE");_enginePilot=int.Parse(parts[0]);_engineTarget=int.Parse(parts[1]);_gearService=true;}
                else if (arg.StartsWith("--buy-medicine=", StringComparison.Ordinal)) { var parts=Value().Split(':'); if(parts.Length!=2)throw new ArgumentException("--buy-medicine=ITEM:TARGET_STOCK");_medicineItem=int.Parse(parts[0]);_medicineTarget=int.Parse(parts[1]); }
                else if (arg.StartsWith("--sell-surplus=", StringComparison.Ordinal)) { var parts=Value().Split(':'); if(parts.Length!=2)throw new ArgumentException("--sell-surplus=ITEM:KEEP_STOCK");_sellItem=int.Parse(parts[0]);_sellKeep=int.Parse(parts[1]); }
                else if (arg.StartsWith("--world-card=", StringComparison.Ordinal)) worldCard=Value();
                else if (arg.StartsWith("--at=", StringComparison.Ordinal)) at = Convert.ToInt32(Value(), 16);
                else if (arg.StartsWith("--skip=", StringComparison.Ordinal)) skips = Value().Split(',');
            }
            if (_sellItem >= 0) _ = new RouteBattlePlayer.ShopSalePlayer(_sellItem, _sellKeep);
            // --skip (analysis only, as ValidateDiscPictures): opcodes other lanes own are stepped over by their length and reported.
            var skipped = new System.Collections.Generic.SortedDictionary<string, int>();
            DiscFieldView.InterpreterCreated = vm =>
            {
                foreach (var info in FieldOpcodes.All)
                    if ((skips.Contains(info.Name) || skips.Contains("all")) && !vm.IsImplemented(info.Code) && info.Flow == OpcodeFlow.Next)
                    {
                        string name = info.Name;
                        vm.Register(info.Code, machine => { skipped[name] = skipped.GetValueOrDefault(name) + 1; machine.Advance(FieldOpcodes.Decode(machine.Code, machine.Entity.Pc).Length); });
                    }
            };
            var loop = GetNode<TitleLoop>("/root/TitleLoop");
            if(worldCard!="")loop.Campaign=TitleLoop.ReadCard(System.IO.File.ReadAllBytes(worldCard),DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            loop.ChangeField(field);
            while (!IsInstanceValid(loop.DiscField) || loop.DiscField!.Interpreter == null) { await Frame(); if (loop.Failure != "") throw new Exception(loop.Failure); }
            var view = loop.DiscField!; var menus = view.State.Menus;
            // The player has control once a controlled body took its control step (800adb68) with the hold clear.
            // Dialogue on the way is confirmed with the accept button, as a player does.
            ulong waitEnd = Time.GetTicksMsec() + 90000; int taps = 0;
            while (Time.GetTicksMsec() < waitEnd && !(view.Host.PlayerControlTicked && view.Host.Control.PlayerHold == 0 && !view.State.MenuDisabled))
            {
                if (view.Host.DialogueWindows.Windows.Any(w => w.Closing == 0)) { await Tap("ui_accept"); taps++; } else await Seconds(0.2);
                Fail(loop);
            }
            GD.Print($"DISC_MENUS confirmations={taps}");
            GD.Print($"DISC_MENUS field={field} control={view.Host.PlayerControlTicked} controlled={view.Host.ControlledActor} disabled={view.State.MenuDisabled}");
            await Seconds(0.5);
            if (menu) {
            await Tap("battle_medium");
            for (int frame = 0; frame < 60 && !loop.MainMenu.IsOpen; frame++) { await Frame(); Fail(loop); }
            if (!loop.MainMenu.IsOpen) throw new Exception($"The menu button did not open the main menu (800adb64={menus.Request:x2}).");
            // The opening (arc unfold, panels sliding, windows): presses are lost until it ends; a few of its frames captured.
            for (int frame = 0; loop.MainMenu.Opening; frame++) { if (frame is 6 or 14 or 24 or 36) await Capture($"opening-{frame}"); await Frame(); if (frame > 600) throw new Exception("The menu's opening never ended."); }
            GD.Print($"DISC_MENUS main_menu open request=80 parameter={menus.Parameter} cursor={loop.MainMenu.State.Cursor} members={loop.MainMenu.State.Members} leader={loop.MainMenu.Catalog!.Names[loop.MainMenu.State.Party[0]]}");
            await Capture("main");
            async Task Enter(MainMenuEntry entry, string name, int[]? at = null)
            {
                while (loop.MainMenu.State.Cursor != (int)entry) await Tap("ui_up");
                await Tap("ui_accept");
                // The entry's opening (MenuEntry: the build, the slide-out, the zoom, the options' unfold): presses are lost.
                // Captured at entry frames 5, 12 and 30 (the oracle's entry frames: the slide-out, then the zoom alone).
                int[] shots = at ?? [5, 12, 16, 20, 30]; int shot = 0;
                for (int frame = 0; loop.MainMenu.Entering; frame++) { if (shot < shots.Length && loop.MainMenu.EntryFrame >= shots[shot]) { shot++; await Capture(() => $"{name}-entering-{loop.MainMenu.EntryFrame}"); } await Frame(); if (frame > 600) throw new Exception("The entry's opening never ended."); }
                await Seconds(0.3);
                GD.Print($"DISC_MENUS {name} status=\"{loop.MainMenu.Status.Replace('\n', ' ')}\"");
                await Capture(name);
                // Equip's list over the third row (Martial Cap: the blank row that removes it previewed against the snapshot).
                // Status's options: Down twice (Equip), Confirm: Equip's one opening frame, then its loop on the member.
                if (entry == MainMenuEntry.Status) { await Tap("ui_down"); await Tap("ui_down"); await Tap("ui_accept"); for (int frame = 0; loop.MainMenu.Entering && frame < 60; frame++) await Frame(); await Seconds(0.3); GD.Print($"DISC_MENUS status_equip open={loop.MainMenu.Equip != null}"); await Capture("status-equip"); await Tap("ui_cancel"); await Seconds(0.3); }
                if (entry == MainMenuEntry.Equip) { await Tap("ui_down"); await Tap("ui_down"); await Tap("ui_accept"); await Seconds(0.3); GD.Print($"DISC_MENUS equip_list open={loop.MainMenu.Equip?.ListOpen} row={loop.MainMenu.Equip?.Row} compared={loop.MainMenu.Equip?.Compared}"); await Capture("equip-accessory"); await Tap("ui_cancel"); await Seconds(0.2); }
                for (int i = 0; i < 4 && loop.MainMenu.IsOpen && !(loop.MainMenu.State.Cursor == (int)entry && loop.MainMenu.Status == "" && loop.MainMenu.State.IsOpen && TopLevel(loop.MainMenu)); i++) await Tap("ui_cancel");
                // The entry's closing (the zoom out, the panels sliding back) loses presses until it ends.
                bool closingShot = false;
                for (int frame = 0; loop.MainMenu.Closing; frame++) { if (!closingShot && loop.MainMenu.CloseFrame >= 8) { closingShot = true; await Capture(() => $"{name}-closing-{loop.MainMenu.CloseFrame}"); } await Frame(); if (frame > 600) throw new Exception("The entry's closing never ended."); }
            }
            await Enter(MainMenuEntry.Items, "items");
            await Enter(MainMenuEntry.Equip, "equip");
            await Enter(MainMenuEntry.Status, "status");
            await Enter(MainMenuEntry.Abilities, "abilities");
            // File: the zoom, the options' unfold, the card check's window growing (801d3b00), its text, the scan's result.
            await Enter(MainMenuEntry.File, "file", [5, 12, 25, 33, 35, 38, 42, 45]);
            long before = view.Interpreter.Executed;
            while (loop.MainMenu.IsOpen) { await Tap("ui_cancel"); Fail(loop); }
            await Seconds(0.3); Fail(loop);
            GD.Print($"DISC_MENUS main_menu closed request={menus.Request:x2} pending={menus.Pending} paused={loop.Paused} field_runs={view.Interpreter.Executed > before}");
            }
            if (talk >= 0) {

            // The merchant: entry 2 of --talk (what a talk requests), its dialogue confirmed with the accept button.
            var target = view.Interpreter.Entities[talk];
            var slot = target.Slots.First(s => s.IsFree && !s.Reserved);
            // --at (analysis only): the request starts at that instruction of the talk script (its fe 59), past the
            // dialogue whose 9c ends a talk to an actor off screen (+4 bit 0x200): the player is not walked there.
            slot.Pc = (ushort)(at >= 0 ? at : view.Interpreter.Script.Entry(talk, 2)); slot.Priority = 3; slot.Script = 2;
            GD.Print($"DISC_MENUS talk (analysis only) actor={talk} entry=2 pc={slot.Pc:x4}");
            int lastPc = -1, lastRequest = -1;
            for (int frame = 0; frame < 900 && !loop.Shop.IsOpen && !loop.GearShop.IsOpen; frame++)
            {
                if (frame % 20 == 10) await Tap("ui_accept"); else await Frame(); Fail(loop);
                if (target.Pc != lastPc || menus.Request != lastRequest) { lastPc = target.Pc; lastRequest = menus.Request; GD.Print($"DISC_MENUS trace frame={frame} actor_pc={target.Pc:x4} slot={target.CurrentSlot} request={menus.Request:x2} pending={menus.Pending} menu_open={loop.DiscMenuOpen} windows={string.Join("", view.Host.DialogueWindows.Windows.Select(w => w.Closing == 0 ? "o" : "-"))}"); }
            }
            if (loop.GearShop.IsOpen) { await GearMerchant(loop, menus); goto talked; }
            if (!loop.Shop.IsOpen) throw new Exception($"The merchant did not open (800adb64={menus.Request:x2}, 8004f350={menus.Pending}; actor {talk} object={target.ObjectFlags:x4} flags4={target.Flags4:x8} pc={target.Pc:x4} current={target.CurrentSlot} slots={string.Join(",", target.Slots.Select(s => $"{s.Priority}@{s.Pc:x4}"))}).");
            if(_medicineItem>=0 || _sellItem>=0) { await TradeItems(loop); goto talked; }
            var shop = loop.Shop.State!;
            GD.Print($"DISC_MENUS shop open merchant={shop.Catalog.Merchant} stock={shop.Catalog.Stock.Length} gold={shop.MoneyOwned} parameter={menus.Parameter} pending={menus.Pending}");
            for (int frame = 0; loop.Shop.Opening; frame++) { if (frame == 3) await Capture("shop-opening-3"); await Frame(); if (frame > 600) throw new Exception("The merchant's opening never ended."); }
            await Seconds(0.3); await Capture("shop");
            GD.Print($"DISC_MENUS shop_frame page=main lines={loop.Shop.DrawnFrame?.Drawn().Sum(static p => p.Lines().Count()) ?? -1}");
            // Buy's entry (the portraits, the zoom) loses presses until its loop runs.
            await Tap("ui_accept"); for (int frame = 0; loop.Shop.Opening; frame++) { if (frame == 20) await Capture("shop-buy-entering"); await Frame(); if (frame > 600) throw new Exception("Buy's entry never ended."); }
            await Seconds(0.3); await Capture("shop-buy");
            GD.Print($"DISC_MENUS shop_frame page=buy lines={loop.Shop.DrawnFrame?.Drawn().Sum(static p => p.Lines().Count()) ?? -1} drawn_by={(loop.Shop.DrawnFrame != null ? "menu_program" : "field_drawings")}");
            // Cancel leaves Buy's list (its one leaving frame), the first screen's arc undimmed; then Buy again.
            await Tap("ui_cancel"); for (int frame = 0; loop.Shop.Opening; frame++) { await Frame(); if (frame > 60) throw new Exception("Buy's leaving frame never ended."); }
            await Seconds(0.2); await Capture("shop-buy-closed"); GD.Print($"DISC_MENUS shop_frame page={shop.Page} after_buy_cancel lines={loop.Shop.DrawnFrame?.Drawn().Sum(static p => p.Lines().Count()) ?? -1}");
            await Tap("ui_accept"); for (int frame = 0; loop.Shop.Opening; frame++) { await Frame(); if (frame > 600) throw new Exception("Buy's entry never ended."); }
            await Seconds(0.2);
            uint gold = shop.MoneyOwned; int item = shop.Catalog.Stock[0].Item, owned = shop.Owned(0);
            await Tap("ui_right"); await Tap("ui_accept"); await Tap("ui_left"); await Seconds(0.2); await Capture("shop-confirm");
            GD.Print($"DISC_MENUS shop_frame page={shop.Page} lines={loop.Shop.DrawnFrame?.Drawn().Sum(static p => p.Lines().Count()) ?? -1} drawn_by={(loop.Shop.DrawnFrame != null ? "menu_program" : "field_drawings")}");
            await Tap("ui_accept");
            await Seconds(0.3);
            var world = loop.Campaign!;
            GD.Print($"DISC_MENUS shop bought item={item} owned={owned}->{world.Inventory.Quantity(item)} gold={gold}->{world.Gold}");
            // Sell what was bought: Sell (Down from Buy), Items, one chosen, the total question, Yes; then the Equipment
            // category's member choice. Each page as the merchant program draws it.
            string ShopFrame(string page) => $"DISC_MENUS shop_frame page={page} state={shop.Page} lines={loop.Shop.DrawnFrame?.Drawn().Sum(static p => p.Lines().Count()) ?? -1} drawn_by={(loop.Shop.DrawnFrame != null ? "menu_program" : "none")}";
            while (shop.Selection != 1) await Tap("ui_down");
            await Tap("ui_accept"); await Seconds(0.3); await Capture("shop-sell-categories"); GD.Print(ShopFrame("sell_categories"));
            // Sell's list entry (801d0e68: the portraits, the zoom) loses presses until its loop runs.
            await Tap("ui_accept"); for (int frame = 0; loop.Shop.Opening; frame++) { if (frame is 6 or 20) await Capture($"shop-sell-entering-{frame}"); await Frame(); if (frame > 600) throw new Exception("Sell's entry never ended."); }
            await Seconds(0.3); await Capture("shop-sell"); GD.Print(ShopFrame("sell"));
            await Tap("ui_right"); await Seconds(0.2); await Capture("shop-sell-chosen"); GD.Print(ShopFrame("sell_chosen"));
            uint beforeSale = world.Gold; int held = world.Inventory.Quantity(item);
            await Tap("ui_accept"); await Seconds(0.2); await Tap("ui_left"); await Seconds(0.2); await Capture("shop-sell-confirm"); GD.Print(ShopFrame("sell_confirm"));
            await Tap("ui_accept"); await Seconds(0.3);
            GD.Print($"DISC_MENUS shop sold item={item} held={held}->{world.Inventory.Quantity(item)} gold={beforeSale}->{world.Gold} page={shop.Page}");
            while (shop.Category != 0) await Tap("ui_down");
            await Tap("ui_accept"); await Seconds(0.3); await Capture("shop-sell-equipped"); GD.Print(ShopFrame("sell_equipped"));
            await Tap("ui_accept"); await Seconds(0.3); await Capture("shop-sell-worn"); GD.Print(ShopFrame("sell_worn"));
            while (loop.Shop.IsOpen) { await Tap("ui_cancel"); Fail(loop); }
            for (int frame = 0; frame < 30; frame++) { await Frame(); Fail(loop); }
            GD.Print($"DISC_MENUS shop closed request={menus.Request:x2} pending={menus.Pending} paused={loop.Paused} slot_pc={slot.Pc:x4}");
            talked:
            if (menuAfterShop)
            {
                // --menu-after-shop: the menu button again, Items over the bought bag, then out.
                await Seconds(0.5); await Tap("battle_medium");
                for (int frame = 0; frame < 60 && !loop.MainMenu.IsOpen; frame++) { await Frame(); Fail(loop); }
                if (!loop.MainMenu.IsOpen) throw new Exception("The menu button did not open the main menu after the merchant.");
                while (loop.MainMenu.Opening) await Frame();
                while (loop.MainMenu.State.Cursor != (int)MainMenuEntry.Items) await Tap("ui_up");
                await Tap("ui_accept"); for (int frame = 0; loop.MainMenu.Entering && frame < 600; frame++) await Frame(); await Seconds(0.5); await Capture("items-bag");
                await Tap("ui_right"); await Seconds(0.3); await Capture("items-bag-right");
                while (loop.MainMenu.IsOpen) { await Tap("ui_cancel"); Fail(loop); }
                GD.Print($"DISC_MENUS items after shop drawn={loop.MainMenu.DrawnFrame?.Drawn().Count() ?? 0}");
            }
            }
            if (skipped.Count > 0) GD.Print("DISC_MENUS skipped (analysis only): " + string.Join(" ", skipped.Select(kv => $"{kv.Key}x{kv.Value}")));
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("DISC_MENUS error " + error); }
        GetTree().Quit(code);
    }

    /// <summary>
    /// A Gear merchant (fe 5a): the first screen, the cursor moved Up and Down, Buy's options and Cancel back (the undimmed
    /// arc), Tune-up's options moved, then Cancel out; each frame as the Gear merchant program draws it.
    /// </summary>
    private async Task GearMerchant(TitleLoop loop, FieldMenus menus)
    {
        var shop = loop.GearShop.State!;
        if (_gearService)
        {
            var player = new RouteBattlePlayer.DiscMenuPlayer(enginePilot:_enginePilot,engineTarget:_engineTarget,armorPilot:_armorPilot,armorTarget:_armorTarget,gearAccessories:_gearAccessories.ToArray());
            var accessoriesBefore=_gearAccessories.ConvertAll(plan=>loop.Campaign!.Inventory.Quantity(4<<8|plan.Item));bool capturedPart=false;
            uint beforeGold=loop.Campaign!.Gold;int beforeEngine=_enginePilot<0?-1:loop.Campaign.Roster.Get(_enginePilot).Gear.EngineId;int beforeArmor=_armorPilot<0?-1:loop.Campaign.Roster.Get(_armorPilot).Gear.ArmourId;bool capturedUpgrade=false;
            await Capture("gear-service-start");
            for (int frame = 0; loop.GearShop.IsOpen; frame++)
            {
                if (frame >= 2400) throw new Exception("Normal-pad Gear service exceeded 2400 frames.");
                string? action = player.Step(loop);
                if (player.Decision != "") throw new Exception(player.Decision);
                if(!capturedUpgrade && (_enginePilot>=0 || _armorPilot>=0) && shop.Question is { Answer:GearShopAnswer.Purchase }){await Capture("gear-upgrade-confirm");capturedUpgrade=true;}
                if(!capturedPart && _gearAccessories.Count>0 && shop.List is { Tune:false } && shop.Question is { Answer:GearShopAnswer.Purchase }){await Capture("gear-part-confirm");capturedPart=true;}
                if (action != null) RouteBattlePlayer.PressInput(action,true);
                await Frame();
                if (action != null) RouteBattlePlayer.PressInput(action,false);
                Fail(loop);
            }
            player.Finish(loop);if(player.Decision!="")throw new Exception(player.Decision);
            await Capture("gear-service-closed");
            if(_enginePilot>=0)GD.Print($"DISC_MENUS gear_engine pilot={_enginePilot} engine={beforeEngine}->{loop.Campaign!.Roster.Get(_enginePilot).Gear.EngineId} gold={beforeGold}->{loop.Campaign.Gold}");
            if(_armorPilot>=0)GD.Print($"DISC_MENUS gear_armor pilot={_armorPilot} armor={beforeArmor}->{loop.Campaign!.Roster.Get(_armorPilot).Gear.ArmourId} gold={beforeGold}->{loop.Campaign.Gold}");
            for(int index=0;index<_gearAccessories.Count;index++)GD.Print($"DISC_MENUS gear_accessory item={_gearAccessories[index].Item} ({shop.Name(GearPartKind.Accessory,_gearAccessories[index].Item)}) stock={accessoriesBefore[index]}->{loop.Campaign!.Inventory.Quantity(4<<8|_gearAccessories[index].Item)} target={_gearAccessories[index].Target}");
            GD.Print($"DISC_MENUS gear_service closed pilots={player.GearPilotsChecked} gold={loop.Campaign!.Gold} request={menus.Request:x2} pending={menus.Pending}");
            return;
        }
        string GearFrame(string page) => $"DISC_MENUS gear_frame page={page} entry={shop.Selection} options={shop.Options} option={shop.Option} pilot={shop.Pilot!.Id} lines={loop.GearShop.DrawnFrame?.Drawn().Sum(static p => p.Lines().Count()) ?? -1} drawn_by={(loop.GearShop.DrawnFrame != null ? "menu_program" : "none")}";
        GD.Print($"DISC_MENUS gear_shop open merchant={shop.Merchant.Merchant} parameter={menus.Parameter} pilot={shop.Pilot!.Id} gear={shop.Pilot.Gear.Id}");
        // The opening (the arc unfolding, the marks): presses are lost until it ends.
        for (int frame = 0; loop.GearShop.Opening; frame++) { if (frame is 2 or 6) await Capture($"gear-opening-{frame}"); await Frame(); if (frame > 600) throw new Exception("The Gear merchant's opening never ended."); }
        await Seconds(0.3); await Capture("gear-main"); GD.Print(GearFrame("main"));
        await Tap("ui_up"); await Seconds(0.2); await Capture("gear-main-up"); GD.Print(GearFrame("main_up"));
        await Tap("ui_down"); await Tap("ui_down"); await Seconds(0.2); await Capture("gear-main-down"); GD.Print(GearFrame("main_down"));
        await Tap("ui_up"); await Tap("ui_accept"); await Seconds(0.3); await Capture("gear-buy"); GD.Print(GearFrame("buy"));
        await Tap("ui_cancel"); await Seconds(0.3); await Capture("gear-buy-back"); GD.Print(GearFrame("buy_back"));
        await Tap("ui_up"); await Tap("ui_accept"); await Seconds(0.3); await Capture("gear-tune"); GD.Print(GearFrame("tune"));
        await Tap("ui_down"); await Seconds(0.2); await Capture("gear-tune-moved"); GD.Print(GearFrame("tune_moved"));
        // The sub-screens behind the options: Tune-up's Engine (the list), back; Buy's Parts with Confirm on nothing chosen; Sell's
        // Parts; Fuel's question.
        await Tap("ui_accept"); await Seconds(1.5); await Capture("gear-tune-engine"); GD.Print(GearFrame("tune_engine") + $" list={shop.List?.Kind}");
        await Tap("ui_cancel"); await Seconds(0.8); await Tap("ui_cancel"); await Seconds(0.3);
        await Tap("ui_down"); await Tap("ui_accept"); await Seconds(0.3); await Tap("ui_accept"); await Seconds(1.5); await Capture("gear-buy-parts"); GD.Print(GearFrame("buy_parts") + $" list={shop.List?.Kind} rows={shop.List?.Items.Length}");
        await Tap("ui_cancel"); await Seconds(0.8); await Tap("ui_cancel"); await Seconds(0.3);
        await Tap("ui_down"); await Tap("ui_accept"); await Seconds(0.3); await Tap("ui_accept"); await Seconds(1.5); await Capture("gear-sell-parts"); GD.Print(GearFrame("sell_parts") + $" sale={shop.Sale?.Items.Length}");
        await Tap("ui_cancel"); await Seconds(0.8); await Tap("ui_cancel"); await Seconds(0.3);
        await Tap("ui_up"); await Tap("ui_up"); await Tap("ui_accept"); await Seconds(0.3); await Tap("ui_accept"); await Seconds(1.0); await Capture("gear-fuel"); GD.Print(GearFrame("fuel") + $" question={shop.Question?.Message:x2}");
        while (loop.GearShop.IsOpen) { await Tap("ui_cancel"); Fail(loop); }
        for (int frame = 0; frame < 30; frame++) { await Frame(); Fail(loop); }
        GD.Print($"DISC_MENUS gear_shop closed request={menus.Request:x2} pending={menus.Pending} paused={loop.Paused}");
    }

    private async Task TradeItems(TitleLoop loop)
    {
        var state=loop.Shop.State!;
        var player=new RouteBattlePlayer.DiscMenuPlayer(_medicineItem>0?[(_medicineItem,_medicineTarget)]:null,sellItem:Math.Max(0,_sellItem),sellKeep:_sellKeep);
        int item=_medicineItem>=0?_medicineItem:_sellItem;
        var world=state.Campaign!;int before=world.Inventory.Quantity(item);uint gold=world.Gold;
        if(_sellItem>=0 && world.Inventory.Quantity(_sellItem)<=_sellKeep)throw new Exception("The sale UI fixture needs an actual owned surplus to exercise its transaction.");
        string label=_sellItem>=0?"sale":"medicine";
        GD.Print($"DISC_MENUS {label}_plan merchant={state.Catalog.Merchant} item={item} owned={before} target={(_sellItem>=0?_sellKeep:_medicineTarget)} gold={gold}");
        await Capture(label+"-start");bool question=false;
        for(int frame=0;loop.Shop.IsOpen;frame++)
        {
            if(frame>=2400)throw new Exception("Normal-pad trade plan exceeded 2400 frames.");
            if(!question && state.Page is ShopPage.BuyConfirm or ShopPage.SellConfirm){question=true;await Capture(label+"-total");}
            string? action=player.Step(loop);
            if(player.Decision!="")throw new Exception(player.Decision);
            if(action!=null)RouteBattlePlayer.PressInput(action,true);
            await Frame();
            if(action!=null)RouteBattlePlayer.PressInput(action,false);
            Fail(loop);
        }
        player.Finish(loop);if(player.Decision!="")throw new Exception(player.Decision);
        if(_medicineItem>=0 && world.Inventory.Quantity(_medicineItem)<_medicineTarget)throw new Exception("Merchant closed without the planned medicine stock.");
        if(_sellItem>=0 && world.Inventory.Quantity(_sellItem)>_sellKeep)throw new Exception("Merchant closed without the planned surplus sale.");
        if(_sellItem>=0 && _medicineItem<0 && world.Gold!=(uint)Math.Min(9999999L,gold+(long)(before-world.Inventory.Quantity(item))*state.Catalog.Sale(item).Price))throw new Exception("The sale proceeds differ from the native price.");
        await Capture(label+"-closed");
        string receipt=_sellItem>=0?"sale_traded":"medicine_bought";
        GD.Print($"DISC_MENUS {receipt} item={item} owned={before}->{world.Inventory.Quantity(item)} gold={gold}->{world.Gold} native_input=1");
    }

    private static bool TopLevel(MainMenu menu) => menu.IsOpen && menu.Abilities == null && menu.GetType().GetField("_items", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(menu) == null
        && menu.GetType().GetField("_equip", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(menu) == null
        && menu.GetType().GetField("_statusScreen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(menu) == null;
    private static void Fail(TitleLoop loop) { if (loop.Failure != "") throw new Exception(loop.Failure.Split('\n')[0]); }
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Seconds(double seconds) { ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000); while (Time.GetTicksMsec() < end) await Frame(); }
    private async Task Tap(string action)
    {
        RouteBattlePlayer.PressInput(action,true);
        await Seconds(0.1);
        RouteBattlePlayer.PressInput(action,false);
        await Seconds(0.1);
    }
    private Task Capture(string name) => Capture(() => name);
    /// <summary>The capture is named after the waits (an entry's frame on show when the picture is taken).</summary>
    private async Task Capture(Func<string> named)
    {
        await Frame(); await Frame(); string name = named();
        var image = GetViewport().GetTexture().GetImage();
        string path = $"{_prefix}-{_captures++}-{name}.png";
        if (image != null && !image.IsEmpty()) image.SavePng(path);
        GD.Print($"DISC_MENUS capture {path}");
    }
}
