using System;
using Godot;
using Wol.Engine.Flow;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The disc field's menu modules (800799d4 loads module (request &amp; 0x7f) + 5 and runs it to its end): each request opens
/// its typed screen over the one campaign and the field waits (the module runs inside the field frame in retail); when the
/// screen closes the service's tail runs (<see cref="FieldMenuDispatch.End"/>: the rerun of actor 0's entry 3, or the party
/// reload) and the field continues. A request whose screen does not run on the disc path yet stops with its request.
/// </summary>
public partial class TitleLoop
{
    private DiscFieldView? _discMenuOwner;
    private long _discMenuSequence;
    public bool DiscMenuOpen => _discMenuOwner != null;

    /// <summary>800789b8: called by the disc field after its frame when <see cref="FieldMenus.Dispatchable"/> holds.</summary>
    public void ServeDiscMenu(DiscFieldView view)
    {
        if (_discMenuOwner != null) throw new InvalidOperationException("A disc menu was served while another runs.");
        var state = view.State; var menus = state.Menus; var world = Campaign ?? throw new InvalidOperationException("The disc menu needs the live campaign.");
        if (!FieldMenuDispatch.Begin(view.Interpreter)) return;
        int request = menus.Request;
        _discMenuOwner = view; Paused = true;
        var receipt = new PresentationReceipt(-1, 0, ++_discMenuSequence);
        switch (request)
        {
            case FieldMenus.MainMenu or FieldMenus.ScriptedMainMenu:
            {
                MainMenu.Prepare(DiscMenuCatalogs.For(DiscFieldView.Discs(DiscRoot).Disc(1)).MainMenu);
                int controlled = view.Host.ControlledActor; var entities = view.Interpreter.Entities;
                bool body = (uint)controlled < (uint)entities.Length;
                int variant = MainMenuState.Variant(menus.Override, body, body ? entities[controlled].Flags4 : 0);    // 800798bc
                if (MainMenu.Present(world, variant, menus.Parameter & 0xff, () => DiscMenuClosed(view)) != Error.Ok) throw new InvalidOperationException($"The main menu (request {request:x2}) did not open.");
                break;
            }
            case FieldMenus.Shop:
            {
                var shop = state.Shop ?? throw new InvalidOperationException("The disc field has no merchant owner.");
                if (!shop.Request(world, receipt, menus.Parameter)) throw new InvalidOperationException($"fe 59: merchant {menus.Parameter} did not open.");
                var opened = Shop.OpenDisc(view.Field, shop, receipt, () => DiscMenuClosed(view));
                if (opened != Error.Ok) throw new InvalidOperationException($"fe 59: the merchant screen did not open: {opened}.");
                break;
            }
            case FieldMenus.PartyOrganization:
            {
                var organization = state.PartyOrganization;
                if (!organization.Request(world, receipt)) throw new InvalidOperationException("Party organisation (request 1) did not open: no listed member or no installed names.");
                var opened = PartyOrganization.OpenDisc(organization, receipt, () => DiscMenuClosed(view));
                if (opened != Error.Ok) throw new InvalidOperationException($"Party organisation did not open: {opened}.");
                GD.Print($"DISC_MENUS party_organization open party={string.Join(",", organization.Party.ToArray())} reserve={string.Join(",", organization.Reserve.ToArray())}");
                break;
            }
            case FieldMenus.NameEntry:
            {
                var names = state.NameEntry ?? throw new InvalidOperationException("The disc field has no name-entry owner.");
                if (!names.Request(world, receipt, menus.Parameter)) throw new InvalidOperationException($"fe 58: name slot {menus.Parameter} has no name-entry target.");
                var opened = NameEntry.OpenDisc(names, receipt, () => DiscMenuClosed(view));
                if (opened != Error.Ok) throw new InvalidOperationException($"Name entry did not open: {opened}.");
                GD.Print($"DISC_MENUS name_entry open slot={menus.Parameter} name=\"{new string(names.Text)}\"");
                break;
            }
            case FieldMenus.GearShop:
            {
                var shop = state.GearShop ?? throw new InvalidOperationException("The disc field has no Gear merchant owner.");
                var catalogs = DiscMenuCatalogs.For(DiscFieldView.Discs(DiscRoot).Disc(1));
                if (menus.Parameter < catalogs.GearMerchantErrors.Length && catalogs.GearMerchantErrors[menus.Parameter] is { } refused) throw new InvalidOperationException("fe 5a: " + refused);
                if (!shop.Request(world, receipt, menus.Parameter)) throw new InvalidOperationException($"fe 5a: Gear merchant {menus.Parameter} did not open (no pilot with a Gear).");
                var opened = GearShop.OpenDisc(shop, receipt, () => DiscMenuClosed(view));
                if (opened != Error.Ok) throw new InvalidOperationException($"The Gear merchant did not open: {opened}.");
                GD.Print($"DISC_MENUS gear_shop open merchant={menus.Parameter} pilot={shop.Pilot!.Id} gold={world.Gold}");
                break;
            }
            case FieldMenus.SavePrompt:
            {
                var plan = DiscMenuCatalogs.For(DiscFieldView.Discs(DiscRoot).Disc(1)).SavePrompt;
                OpenDiscSavePrompt(plan, () => DiscMenuClosed(view));
                GD.Print($"DISC_MENUS save_prompt open question=\"{string.Join(" ", plan.Question.Lines)}\"");
                break;
            }
            case FieldMenus.Load:
                OpenDiscLoadScreen(view);
                break;
            default:
                _discMenuOwner = null;
                throw new NotSupportedException($"Menu request {request:x2} (module {FieldMenus.Module(request)}, parameter {menus.Parameter}) has no screen on the disc path yet.");
        }
    }

    /// <summary>The module returned: 80079ea8..8007a414, then the field loop continues with the pad as it stands.</summary>
    private void DiscMenuClosed(DiscFieldView view)
    {
        if (_discMenuOwner != view) return;
        _discMenuOwner = null;
        try
        {
            if (!IsInstanceValid(view) || DiscField != view) return;
            FieldMenuDispatch.End(view.Interpreter);
            // Buttons held through the menu were already down on the previous pad read: they are not new presses.
            view.State.Input.Raw = SourceButtons();
            if (Failure == "") Paused = false;
        }
        catch (Exception error) { FieldFailed("Disc menu completion failed: " + error); }
    }
}
