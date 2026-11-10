using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindShop(JsonElement command)
    {
        if (!command.TryGetProperty("await",out var wait) || !wait.GetBoolean()) throw new ArgumentException("A merchant needs an owned source invocation.");
        if (command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Merchant identities bind at installation.");
        var args=command.GetProperty("args");foreach (var property in args.EnumerateObject()) if (property.Name!="merchant") throw new ArgumentException("Unbound merchant argument: "+property.Name);
        var shop=Field.Shop??throw new ArgumentException("The original merchant price catalog is missing.");
        int merchant=args.GetProperty("merchant").GetInt32();bool installed=false;foreach(var catalog in shop.Catalogs)installed|=catalog.Merchant==merchant;
        if (!installed) throw new ArgumentException("The source invocation selects an uninstalled merchant.");
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt receipt)=>shop.Request(world,receipt,merchant)?Error.Ok:Error.Busy,OwnsCompletion:true);return _=>prepared;
    }

    private Func<XenoWorld,XenoPresentation> BindGearShop(JsonElement command)
    {
        if(!command.TryGetProperty("await",out var wait) || !wait.GetBoolean())throw new ArgumentException("A Gear merchant needs an owned source invocation.");
        if(command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext())throw new ArgumentException("Gear merchant identities bind at installation.");
        var args=command.GetProperty("args");foreach(var property in args.EnumerateObject())if(property.Name!="merchant")throw new ArgumentException("Unbound Gear merchant argument: "+property.Name);
        var shop=Field.GearShop??throw new ArgumentException("Missing original Gear merchant catalog.");int merchant=args.GetProperty("merchant").GetInt32();
        bool installed=false;foreach(var catalog in shop.Merchants)installed|=catalog.Merchant==merchant;
        if(!installed)throw new ArgumentException("The source selects an uninstalled Gear merchant.");
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt receipt)=>shop.Request(world,receipt,merchant)?Error.Ok:Error.Busy,OwnsCompletion:true);return _=>prepared;
    }

    private Func<XenoWorld,XenoPresentation> BindPartyOrganization(JsonElement command)
    {
        if(!command.TryGetProperty("await",out var wait) || !wait.GetBoolean())throw new ArgumentException("Party organisation needs an owned source invocation.");
        if(command.GetProperty("args").EnumerateObject().MoveNext() || command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext())throw new ArgumentException("Party organisation has no source operands.");
        var organization=Field.PartyOrganization;if(!organization.Installed)throw new ArgumentException("The original character names are missing.");
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt receipt)=>organization.Request(world,receipt)?Error.Ok:Error.Busy,OwnsCompletion:true);return _=>prepared;
    }

    private Func<XenoWorld,XenoPresentation> BindNameEntry(JsonElement command)
    {
        if(!command.TryGetProperty("await",out var wait) || !wait.GetBoolean())throw new ArgumentException("Name entry needs an owned source invocation.");
        if(command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext())throw new ArgumentException("Name slots bind at installation.");
        var args=command.GetProperty("args");foreach(var property in args.EnumerateObject())if(property.Name!="index")throw new ArgumentException("Unbound name-entry argument: "+property.Name);
        var names=Field.NameEntry??throw new ArgumentException("The original name table is missing.");int index=args.GetProperty("index").GetInt32();
        if(!names.Installed(index))throw new ArgumentException("The source edits an uninstalled name slot.");
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt receipt)=>names.Request(world,receipt,index)?Error.Ok:Error.Busy,OwnsCompletion:true);return _=>prepared;
    }

    private Func<XenoWorld,XenoPresentation> BindFieldMenu(JsonElement command)
    {
        if (!command.TryGetProperty("await",out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("A field menu requires an owned source invocation.");
        var args=command.GetProperty("args"); Func<XenoWorld,long>? mode=null;
        foreach (var property in args.EnumerateObject())
            if (property.Name=="mode") mode=IntegerLiteral(property.Value); else throw new ArgumentException("Unbound field menu argument: "+property.Name);
        if (command.TryGetProperty("args_from",out var operands)) foreach (var property in operands.EnumerateObject())
            if (property.Name=="mode") mode=IntegerPath(property.Value); else throw new ArgumentException("Unbound field menu operand: "+property.Name);
        if (mode==null) throw new ArgumentException("A field menu needs its source mode.");
        var menu=Field.Menu; var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt receipt)=>menu.Request(checked((int)mode(world)),receipt)?Error.Ok:Error.Busy,OwnsCompletion:true);
        return _=>prepared;
    }
}
