using Godot;
using System;
using System.Text.Json;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Original merchant interaction, drawings and transactions over the real native field owner.</summary>
public partial class ValidateShopPresentation : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);loop.Shop.SetPhysicsProcess(false);
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? capture=null;
            if (assets.Failure!="") throw new InvalidOperationException(assets.Failure);
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--assets=",StringComparison.Ordinal))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var source=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var asset in source.RootElement.EnumerateObject()) assets.ResolvedAssets[asset.Name]=folder+"/"+asset.Value.GetProperty("file").GetString();
                }
                else if (argument.StartsWith("--event=",StringComparison.Ordinal))
                {
                    int split=argument.IndexOf('=',8);if (split<0) throw new ArgumentException("Use --event=asset=local-path.");assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..];
                }
                else if (argument.StartsWith("--capture-dir=",StringComparison.Ordinal)) capture=argument[14..];
            }
            if (capture!=null) System.IO.Directory.CreateDirectory(capture);
            loop.ChangeField(6,0);bool entered=false;
            for (int tick=0;tick<1200;tick++)
            {
                loop._PhysicsProcess(1d/30);if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                if (tick>120 && loop.FieldView?.ScriptState is { } initializedState && !loop.Paused && initializedState.InitializedCount==initializedState.Entities.Length && loop.FieldView.Field.ControlEnabled) { entered=true;break; }
            }
            if (!entered || loop.FieldId!=6) throw new InvalidOperationException("The native merchant room did not initialize.");
            var view=loop.FieldView!;var field=view.Field;var events=view.ScriptEvents!;var state=view.ScriptState!;var world=loop.Campaign!;var fei=world.Roster.Get(0);var shop=state.Shop??throw new InvalidOperationException("No native merchant resource is installed.");
            world.Gold=100;var originalInventory=world.Inventory.Categories[0];int item=shop.Catalog.Stock[0].Item,originalCount=world.Inventory.Quantity(item),accessory=fei.Accessories[0];
            uint price=shop.Catalog.Stock[0].Price,accessoryPrice=shop.Catalog.Sale(512+accessory).Price;
            if (price!=20 || accessory==0 || accessoryPrice==0) throw new InvalidOperationException("The merchant test does not have its original stock/equipment fixture.");
            var prepared=field.ScreenQuads["shop.menu"];long redrawBytes=0;
            for (int visit=0;visit<2;visit++)
            {
                bool approached=false;
                for (int tick=0;tick<1200 && !loop.Shop.IsOpen;tick++)
                {
                    if (field.Dialogues.Count>0) field.AdvanceDialogue();
                    else if (field.ControlEnabled)
                    {
                        var player=field.Actors[field.PlayerId].Position;var corner=new Vector3(-1.7f,0,-2.2f);
                        if (!approached && player.DistanceTo(corner)<.12f) approached=true;
                        var direction=(approached?field.Actors["11"].Position+field.ActorInteractionOffsets.GetValueOrDefault("11"):corner)-player;direction.Y=0;
                        field.MoveActor(direction.Normalized(),1d/30);
                        float reach=(field.ActorBounds.GetValueOrDefault("11")?.Radius??.25f)+(field.ActorBounds.GetValueOrDefault(field.PlayerId)?.Radius??.25f)+.5f;
                        if (approached && direction.Length()<reach) field.RequestInteraction();
                    }
                    loop._PhysicsProcess(1d/30);if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                    if (loop.FieldId!=6) throw new InvalidOperationException("The native merchant approach exited its room.");
                    if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                }
                if (!loop.Shop.IsOpen || !loop.Paused || field.IsPhysicsProcessing() || !ReferenceEquals(loop.Shop.State,shop) || !ReferenceEquals(shop.Campaign,world)) throw new InvalidOperationException("Opening the merchant replaced its owner or left the field running.");
                if(state.Variables.Read(1030,false)!=1 || state.Requests[11*32+2].Requested!=visit+1 || state.Requests[11*32+2].Completed!=visit || !state.MenuOpen)throw new InvalidOperationException("The original first/repeat merchant greeting did not retain its awaited invocation.");
                var receipt=shop.Receipt!.Value;long fieldTick=events.Tick;double accumulator=loop.SceneTickAccumulator;long hp=fei.Hp;uint gold=world.Gold;
                for (int tick=0;tick<120;tick++) { loop._PhysicsProcess(1d/30);loop.Shop._PhysicsProcess(1d/60); }
                if (events.Tick!=fieldTick || loop.SceneTickAccumulator!=accumulator || world.Gold!=gold || fei.Hp!=hp || !ReferenceEquals(prepared,field.ScreenQuads["shop.menu"])) throw new InvalidOperationException("The merchant advanced or copied its retained campaign/field.");
                if (capture!=null && visit==0)
                {
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if (GetViewport().UseHdr2D) image.LinearToSrgb();image.SavePng(capture+"/native-shop-main.png");
                }
                if (visit==0)
                {
                    if (loop.Shop.Press(4)!=Error.Ok || shop.Page!=ShopPage.Buy) throw new InvalidOperationException("Original buy input did not open the list.");
                    // Buy's entry (the portraits, the zoom) loses presses until its loop runs.
                    for (int frame=0;loop.Shop.Opening && frame<600;frame++) loop.Shop._PhysicsProcess(1d/60);
                    if (loop.Shop.Press(0)!=Error.Ok || shop.Basket[0]!=1 || shop.PurchaseTotal!=20) throw new InvalidOperationException("Original buy/right input did not edit the native basket.");
                    if (capture!=null)
                    {
                        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if (GetViewport().UseHdr2D) image.LinearToSrgb();image.SavePng(capture+"/native-shop-buy.png");
                    }
                    // Quantity digits and cursor drawings change count while the same prepared controls remain alive.
                    for (int stage=0;stage<2;stage++)
                    {
                        long before=GC.GetAllocatedBytesForCurrentThread();
                        for (int repeat=0;repeat<1024;repeat++)
                        {
                            if (loop.Shop.Press(2)!=Error.Ok || loop.Shop.Press(0)!=Error.Ok) throw new InvalidOperationException("A native quantity redraw failed.");
                            loop.Shop._PhysicsProcess(1d/60);
                        }
                        redrawBytes=GC.GetAllocatedBytesForCurrentThread()-before;
                    }
                    if (redrawBytes!=0 || events.Tick!=fieldTick || world.Gold!=100 || world.Inventory.Quantity(item)!=originalCount) throw new InvalidOperationException("Merchant input redraws allocate or mutate campaign goods before checkout: "+redrawBytes);
                    if (loop.Shop.Press(4)!=Error.Ok || shop.Page!=ShopPage.BuyConfirm || shop.Confirmation) throw new InvalidOperationException("Checkout did not preserve the original default No selection.");
                    if (capture!=null)
                    {
                        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if (GetViewport().UseHdr2D) image.LinearToSrgb();image.SavePng(capture+"/native-shop-confirm.png");
                    }
                    loop.Shop.Press(2);loop.Shop.Press(4);
                    if (shop.Page!=ShopPage.Main || world.Gold!=80 || world.Inventory.Quantity(item)!=originalCount+1 || !ReferenceEquals(originalInventory,world.Inventory.Categories[0])) throw new InvalidOperationException("Native checkout failed to update the actual ordered inventory.");
                }
                else
                {
                    if (loop.Shop.Press(1)!=Error.Ok || loop.Shop.Press(4)!=Error.Ok) throw new InvalidOperationException("Original sell-category drawing failed.");
                    // 801cc278: the categories unfold first; presses meanwhile are lost.
                    for (int frame=0;loop.Shop.Opening && frame<600;frame++) loop.Shop._PhysicsProcess(1d/60);
                    for (int down=0;down<3;down++) if (loop.Shop.Press(1)!=Error.Ok) throw new InvalidOperationException("Original sell-category cursor drawing failed.");
                    var equippedDrawing=loop.Shop.Press(4);if (equippedDrawing!=Error.Ok) throw new InvalidOperationException("Original equipment-selector drawing failed: "+equippedDrawing);
                    if (shop.Page!=ShopPage.Equipped || shop.EquippedCount!=2 || !ReferenceEquals(shop.EquippedChoices[0],fei) || !ReferenceEquals(shop.EquippedChoices[1],world.Roster.Get(2))) throw new InvalidOperationException("Equipped selection does not refer to the active character.");
                    if (capture!=null)
                    {
                        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if (GetViewport().UseHdr2D) image.LinearToSrgb();image.SavePng(capture+"/native-shop-equipped.png");
                    }
                    if (loop.Shop.Press(4)!=Error.Ok) throw new InvalidOperationException("Original equipped-item list drawing failed.");int row=-1;for (int index=0;index<shop.SaleCount;index++) { if(shop.SaleItems[index]<512)throw new InvalidOperationException("The accessory selector included an equipped weapon.");if (shop.SaleSlots[index]==0) row=index; }
                    if (row<0) throw new InvalidOperationException("The original first accessory is absent from its sale list.");
                    shop.Cursor=row;
                    if (loop.Shop.Press(0)!=Error.Ok || loop.Shop.Press(4)!=Error.Ok || loop.Shop.Press(2)!=Error.Ok || loop.Shop.Press(4)!=Error.Ok) throw new InvalidOperationException("Original equipped-sale/confirmation drawing failed.");
                    if (shop.Page!=ShopPage.Categories || fei.Accessories[0]!=0 || world.Gold!=80+accessoryPrice) throw new InvalidOperationException("Equipped sale missed its canonical character/currency.");
                    loop.Shop.Press(5);
                }
                if (loop.Shop.Press(5)!=Error.Ok || loop.Shop.IsOpen || loop.Paused || shop.Receipt.HasValue || shop.Campaign!=null || !field.IsPhysicsProcessing() || field.ScreenQuads["shop.menu"].Control.Visible || field.ScreenQuads["shop.backdrop"].Control.Visible) throw new InvalidOperationException("Closing the merchant retained its invocation or rebuilt/destroyed the prepared canvas.");
                field._Process(0);
                if (field.ScreenQuads["shop.menu"].Control.Visible || field.ScreenQuads["shop.backdrop"].Control.Visible) throw new InvalidOperationException("A retired merchant canvas reappeared during presentation interpolation.");
                if (shop.Cancel(receipt) || !ReferenceEquals(fei,world.Roster.Get(0)) || !ReferenceEquals(world,events.World)) throw new InvalidOperationException("An old merchant invocation stole a later owner or replaced a character.");
                for (int tick=0;tick<600;tick++)
                {
                    if (field.Dialogues.Count>0) field.AdvanceDialogue();loop._PhysicsProcess(1d/30);if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                    if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if (state.Requests[11*32+2].Completed==visit+1 && field.ControlEnabled) break;
                }
                if (state.MenuOpen || state.Requests[11*32+2].Completed!=visit+1 || state.Variables.Read(1030,false)!=1 || world.Inventory.Quantity(item)!=originalCount+1 || !ReferenceEquals(prepared,field.ScreenQuads["shop.menu"])) throw new InvalidOperationException("The original merchant continuation did not resume on its retained source field.");
            }
            GD.Print("XENO_NATIVE_SHOP_PASS visits=2 physical_counter_approach=1 original_dialogue=1 native_receipt=1 field_frozen=1 purchase=1 equipped_sale=1 canonical_inventory=1 canonical_roster=1 stale_rejected=1 retained_canvas=1 redraw_bytes=",redrawBytes," original_continuation=1 state_drafts=0");
            loop.Paused=true;view.RetireTypedEvents();GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString());GetTree().Quit(1); }
    }
}
