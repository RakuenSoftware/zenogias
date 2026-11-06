using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Wol.Engine.Events;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>Projects the original shop menu graphics through shared screen quads.</summary>
public partial class ShopMenu : Node
{
    private GDictionary _interface = new();
    private readonly Dictionary<string, Texture2D> _textures = new();

    public WorldEventRuntime? Runtime;
    public GDictionary State = new();
    public bool IsOpen => _commandId != "";
    private TitleLoop? _loop;
    private string _commandId = "";
    private bool _fieldProcessing, _wasPaused;
    private double _accumulator;
    private int _sourceTick, _renderedCursorFrame;

    public Error Open(string commandId)
    {
        if (IsOpen || commandId == "") return Error.AlreadyInUse;
        _loop = GetNode<TitleLoop>("/root/TitleLoop");
        if (_loop.Runtime == null || !IsInstanceValid(_loop.FieldView) || _loop.Runtime.ClockTask != null) return Error.Unavailable;
        _interface.Dispose(); _interface = new(); _textures.Clear();
        using var catalog = new GArray(); using var actions = new GDictionary();
        foreach (var value in _loop.Runtime.Catalog) if (value.AsGodotDictionary()["id"].AsString().StartsWith("shop.", StringComparison.Ordinal)) catalog.Add(value);
        foreach (var entry in _loop.Runtime.Actions) if (entry.Key.AsString().StartsWith("shop.", StringComparison.Ordinal)) actions[entry.Key] = entry.Value;
        if (catalog.Count == 0 || actions.Count == 0) return Error.FileMissingDependencies;
        Runtime = new WorldEventRuntime(catalog, actions, partyCapacity: 3, configuration: new() { ["transition_budget"] = _loop.Runtime.TransitionBudget, ["journal_lifecycle"] = false, ["reference_roots"] = new GArray { new GArray { "actors", "character_stats" } } });
        if (Runtime.Errors.Count > 0) return Error.InvalidData;
        using var fieldWorld = _loop.State["world"].AsGodotDictionary(); using var world = new GDictionary { ["shop"] = fieldWorld["shop"].AsGodotDictionary().Duplicate(true) };
        string transfer = WorldRules.MoveRoots(fieldWorld, world, TitleLoop.PersistentWorldRoots); if (transfer != "") return Error.InvalidData;
        State = Runtime.InitialState(world); _commandId = commandId; _wasPaused = _loop.Paused; _fieldProcessing = _loop.FieldView!.Field.IsPhysicsProcessing();
        _loop.Paused = true; _loop.FieldView.Field.SetPhysicsProcess(false); _loop.FieldInteractions.Clear(); _loop.FieldInputEdges.Clear(); _accumulator = 0; _sourceTick = 0; _renderedCursorFrame = 0;
        var backdrop = _loop.FieldView.Field.PresentCommand(new() { ["type"] = "screen.quads.show", ["args"] = new GDictionary { ["key"] = "shop.backdrop", ["screen_position"] = new GArray { 0, 0 }, ["quads"] = new GArray { new GDictionary { ["offset"] = new GArray { 0, 0 }, ["size"] = new GArray { 320, 224 }, ["color"] = new GArray { 0, 0, 0, 1 } } } } });
        return backdrop == Error.Ok ? Show(_loop.FieldView.Field, State["world"].AsGodotDictionary()["shop"].AsGodotDictionary()) : backdrop;
    }

    public Error Press(int button)
    {
        if (!IsOpen || Runtime == null || _loop?.FieldView == null || button < 0 || button > 5) return Error.InvalidParameter;
        using var shop = State["world"].AsGodotDictionary()["shop"].AsGodotDictionary(); if (shop.GetValueOrDefault("busy", false).AsBool()) return Error.Ok;
        string page = shop["page"].AsString();
        if (page is "main" or "sell" && button is 0 or 2) return Error.Ok;
        string action = page switch { "main" => "shop.main_input", "sell" => "shop.sell_category_input", "buy" => "shop.buy_input", "sell_items" => "shop.sell_input", "sell_equipped" => "shop.equipped_input", "buy_confirm" or "buy_cancel" or "sell_confirm" or "sell_cancel" => "shop.confirm_input", _ => "" };
        if (action == "") return Error.Unavailable;
        using var result = Runtime.Dispatch(State, action, new() { ["button"] = button }); if (!result["ok"].AsBool()) return Error.Failed;
        var previous = State; State = Runtime.CurrentState!; previous.Dispose();
        using var current = State["world"].AsGodotDictionary()["shop"].AsGodotDictionary();
        if (current["close_requested"].AsBool()) { Close(); return Error.Ok; }
        var presentation = Show(_loop.FieldView.Field, current, _sourceTick); _renderedCursorFrame = (_sourceTick + 1) / 6 % 5; return presentation;
    }

    public void Close()
    {
        if (!IsOpen || _loop == null) return;
        using var world = State["world"].AsGodotDictionary(); using var fieldWorld = _loop.State["world"].AsGodotDictionary();
        string transfer = WorldRules.MoveRoots(world, fieldWorld, TitleLoop.PersistentWorldRoots); if (transfer != "") { _loop.FieldFailed(transfer); return; }
        fieldWorld["shop"] = world["shop"].AsGodotDictionary().Duplicate(true);
        // Campaign roots changed outside the retained field transaction.
        // Validate the returned state before its clock can trust it again.
        if (!_loop.Runtime!.ValidState(_loop.State)) { _loop.FieldFailed("Shop returned an invalid field event state."); return; }
        if (IsInstanceValid(_loop.FieldView))
        {
            foreach (string key in new[] { "shop.menu", "shop.backdrop" }) _loop.FieldView!.Field.PresentCommand(new() { ["type"] = "screen.quads.close", ["args"] = new GDictionary { ["key"] = key } });
            _loop.FieldView!.Field.SetPhysicsProcess(_fieldProcessing);
        }
        string commandId = _commandId; _commandId = ""; _loop.FieldInputEdges.Clear(); _loop.FieldInteractions.Clear(); _loop.FieldCommandCompleted(commandId, new()); _loop.Paused = _wasPaused;
        State.Dispose(); State = new(); Runtime = null;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!IsOpen || Runtime == null || _loop?.FieldView == null || _loop.Failure != "") return;
        using var shop = State["world"].AsGodotDictionary()["shop"].AsGodotDictionary();
        if (shop["page"].AsString() is not ("buy" or "sell_items")) return;
        // The source row cursor advances per menu draw. Shop rules have no
        // timed transitions: native Dispatch settles every input and derived
        // view, so idle frames need neither event-state copies nor UI rebuilds.
        _accumulator += delta * 60;
        while (_accumulator >= 1 - .000001) { _accumulator -= 1; _sourceTick++; }
        int frame = (_sourceTick + 1) / 6 % 5; if (frame == _renderedCursorFrame) return;
        _renderedCursorFrame = frame;
        var error = Show(_loop.FieldView.Field, shop, _sourceTick);
        if (error != Error.Ok) _loop.FieldFailed("Shop presentation: " + error);
    }

    public override void _Input(InputEvent @event)
    {
        if (!IsOpen) return;
        int button = @event.IsAction("ui_right") ? 0 : @event.IsAction("ui_down") ? 1 : @event.IsAction("ui_left") ? 2 : @event.IsAction("ui_up") ? 3 : @event.IsAction("ui_accept") ? 4 : @event.IsAction("ui_cancel") ? 5 : -1;
        if (button < 0) return;
        GetViewport().SetInputAsHandled(); if (!@event.IsPressed() || @event.IsEcho()) return;
        var error = Press(button); if (error != Error.Ok) _loop?.FieldFailed("Shop input: " + error);
    }

    public Error Show(FieldScene field, GDictionary shop, int sourceTick = 0)
    {
        if (!IsInstanceValid(field) || sourceTick < 0) return Error.InvalidParameter;
        string page = shop.GetValueOrDefault("page", "").AsString();
        bool confirmationPage = page is "buy_confirm" or "buy_cancel" or "sell_confirm" or "sell_cancel";
        if (page is not ("main" or "buy" or "sell" or "sell_items" or "sell_equipped") && !confirmationPage) return Error.Unavailable;
        int selection = 0;
        if (page is "main" or "sell")
        {
            var value = shop.GetValueOrDefault(page == "sell" ? "sell_category" : "selection");
            if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble()) || value.AsDouble() < 0 || value.AsDouble() > (page == "sell" ? 3 : 2)) return Error.InvalidParameter;
            selection = value.AsInt32();
        }
        var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
        if (_interface.Count == 0)
        {
            string path = assets.ResolvedAssets.GetValueOrDefault("shop.interface", "").AsString();
            if (path == "") return Error.FileMissingDependencies;
            using var parsed = Json.ParseString(FileAccess.GetFileAsString(path));
            if (parsed.VariantType != Variant.Type.Dictionary) return Error.FileCorrupt;
            _interface = parsed.AsGodotDictionary().Duplicate(true);
            if (_interface.GetValueOrDefault("glyphs").VariantType != Variant.Type.Dictionary || _interface.GetValueOrDefault("main_menu").VariantType != Variant.Type.Dictionary) return Error.FileCorrupt;
        }
        using var menu = _interface[page == "sell" ? "sell_menu" : "main_menu"].AsGodotDictionary(); using var glyphs = _interface["glyphs"].AsGodotDictionary();
        using var entries = menu["entries"].AsGodotArray(); using var origin = menu["origin"].AsGodotArray();
        var layout = new List<(int Glyph, float X, float Y, int Layer, float Scale)>();
        if (page is "main" or "sell")
        {
            for (int index = 0; index < entries.Count; index++)
            {
                using var entry = entries[index].AsGodotDictionary();
                layout.Add((entry["orb"].AsInt32() + (index == selection ? menu["selected_orb_offset"].AsInt32() : 0), origin[0].AsSingle(), origin[1].AsSingle(), 0, 1));
                layout.Add((entry["label"].AsInt32(), origin[0].AsSingle(), origin[1].AsSingle(), 1, 1));
            }
            using var cursors = menu["cursors"].AsGodotArray(); using var cursor = cursors[selection].AsGodotArray();
            layout.Add((menu["cursor_glyph"].AsInt32(), cursor[0].AsSingle(), cursor[1].AsSingle(), 2, 1));
        }
        int rowSelection = 0;
        if (page is "buy" or "sell_items")
        {
            var cursorValue = shop.GetValueOrDefault("cursor");
            if (cursorValue.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(cursorValue.AsDouble()) || cursorValue.AsDouble() != Math.Truncate(cursorValue.AsDouble()) || cursorValue.AsDouble() < 0 || cursorValue.AsDouble() > 7) return Error.InvalidParameter;
            rowSelection = cursorValue.AsInt32();
            using var rows = _interface[page == "buy" ? "buy_rows" : "sell_rows"].AsGodotDictionary();
            using var cursor = rows["cursor"].AsGodotDictionary(); using var cursorOrigin = cursor["origin"].AsGodotArray(); using var frames = cursor["glyphs"].AsGodotArray();
            int frame = (int)(((long)sourceTick + (cursor["advance_before_draw"].AsBool() ? 1 : 0)) / cursor["frame_ticks"].AsInt32() % frames.Count);
            layout.Add((frames[frame].AsInt32(), cursorOrigin[0].AsSingle(), cursorOrigin[1].AsSingle() + cursorValue.AsInt32() * rows["row_height"].AsSingle(), 2, 1));
        }
        var raster = new List<(GDictionary Label, float X, float Y, Color Tint, string Blend)>();
        if (page == "buy")
        {
            if (shop.GetValueOrDefault("stock").VariantType != Variant.Type.Array || shop.GetValueOrDefault("basket").VariantType != Variant.Type.Array || shop.GetValueOrDefault("buy_available").VariantType != Variant.Type.Array) return Error.InvalidParameter;
            using var stock = shop["stock"].AsGodotArray(); using var basket = shop["basket"].AsGodotArray(); using var available = shop["buy_available"].AsGodotArray();
            if (stock.Count > 8 || basket.Count != stock.Count || available.Count != 8) return Error.InvalidParameter;
            using var rows = _interface["buy_rows"].AsGodotDictionary(); using var nameOrigin = rows["name_origin"].AsGodotArray(); using var priceOrigin = rows["price_origin"].AsGodotArray(); using var quantityX = rows["quantity_x"].AsGodotArray();
            using var names = _interface["names"].AsGodotDictionary(); using var prices = _interface["prices"].AsGodotDictionary();
            for (int row = 0; row < stock.Count; row++)
            {
                using var item = stock[row].AsGodotDictionary(); string id = item["item"].AsInt32().ToString();
                var quantity = basket[row]; if (quantity.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(quantity.AsDouble()) || quantity.AsDouble() != Math.Truncate(quantity.AsDouble()) || quantity.AsDouble() < 0 || quantity.AsDouble() > 99) return Error.InvalidParameter;
                if (!names.ContainsKey(id) || !prices.ContainsKey(id)) return Error.FileMissingDependencies;
                int flag = available[row].AsInt32(); if (flag is not (0 or 128)) return Error.InvalidParameter;
                float brightness = flag == 128 ? 1 : rows["unavailable_tint"].AsSingle(); var tint = new Color(brightness, brightness, brightness, 1);
                float y = row * rows["row_height"].AsSingle();
                raster.Add((names[id].AsGodotDictionary(), nameOrigin[0].AsSingle(), nameOrigin[1].AsSingle() + y, tint, flag == 128 ? "mix" : rows["unavailable_blend"].AsString()));
                raster.Add((prices[id].AsGodotDictionary(), priceOrigin[0].AsSingle(), priceOrigin[1].AsSingle() + y, tint, flag == 128 ? "mix" : rows["unavailable_blend"].AsString()));
                int pending = quantity.AsInt32();
                if (pending > 0)
                {
                    float quantityY = rows["quantity_y"].AsSingle() + y;
                    layout.Add((rows["quantity_marker"].AsInt32(), quantityX[0].AsSingle(), quantityY, 1, 1));
                    if (pending >= 10) layout.Add((pending / 10, quantityX[1].AsSingle(), quantityY, 1, 1));
                    layout.Add((pending % 10, quantityX[2].AsSingle(), quantityY, 1, 1));
                }
            }
            int selected = rowSelection;
            if (selected < stock.Count)
            {
                using var item = stock[selected].AsGodotDictionary(); using var descriptions = _interface["descriptions"].AsGodotDictionary(); using var position = rows["description_origin"].AsGodotArray();
                string id = item["item"].AsInt32().ToString(); if (!descriptions.ContainsKey(id)) return Error.FileMissingDependencies;
                raster.Add((descriptions[id].AsGodotDictionary(), position[0].AsSingle(), position[1].AsSingle(), Colors.White, "mix"));
            }
            using var stored = rows["stored_label"].AsGodotDictionary(); using var storedOrigin = stored["origin"].AsGodotArray(); using var text = _interface["text"].AsGodotDictionary();
            raster.Add((text[stored["id"].AsInt32().ToString()].AsGodotDictionary(), storedOrigin[0].AsSingle(), storedOrigin[1].AsSingle(), Colors.White, "mix"));
            var storedCount = shop.GetValueOrDefault("stored_count");
            if (storedCount.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(storedCount.AsDouble()) || storedCount.AsDouble() != Math.Truncate(storedCount.AsDouble()) || storedCount.AsDouble() < 0 || storedCount.AsDouble() > 99) return Error.InvalidParameter;
            using var counts = _interface["counts"].AsGodotDictionary(); using var countOrigin = rows["stored_count_origin"].AsGodotArray();
            raster.Add((counts[storedCount.AsInt32().ToString()].AsGodotDictionary(), countOrigin[0].AsSingle(), countOrigin[1].AsSingle(), Colors.White, "mix"));
        }
        if (page == "sell_items")
        {
            if (shop.GetValueOrDefault("sell_view").VariantType != Variant.Type.Array) return Error.InvalidParameter;
            using var view = shop["sell_view"].AsGodotArray(); if (view.Count > 8) return Error.InvalidParameter;
            using var rows = _interface["sell_rows"].AsGodotDictionary(); using var names = _interface["names"].AsGodotDictionary(); using var counts = _interface["row_counts"].AsGodotDictionary();
            using var nameOrigin = rows["name_origin"].AsGodotArray(); using var countOrigin = rows["count_origin"].AsGodotArray(); using var quantityX = rows["quantity_x"].AsGodotArray();
            string selectedId = "0";
            for (int row = 0; row < view.Count; row++)
            {
                using var item = view[row].AsGodotDictionary(); string id = item["item"].AsInt32().ToString(); if (row == rowSelection) selectedId = id;
                foreach (string member in new[] { "remaining", "pending" })
                {
                    var value = item.GetValueOrDefault(member); if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble()) || value.AsDouble() < 0 || value.AsDouble() > 99) return Error.InvalidParameter;
                }
                float y = row * rows["row_height"].AsSingle();
                if (names.ContainsKey(id)) raster.Add((names[id].AsGodotDictionary(), nameOrigin[0].AsSingle(), nameOrigin[1].AsSingle() + y, Colors.White, "mix"));
                raster.Add((counts[item["remaining"].AsInt32().ToString()].AsGodotDictionary(), countOrigin[0].AsSingle(), countOrigin[1].AsSingle() + y, Colors.White, "mix"));
                int pending = item["pending"].AsInt32();
                if (pending > 0)
                {
                    float quantityY = rows["quantity_y"].AsSingle() + y;
                    layout.Add((rows["quantity_marker"].AsInt32(), quantityX[0].AsSingle(), quantityY, 1, 1));
                    if (pending >= 10) layout.Add((pending / 10, quantityX[1].AsSingle(), quantityY, 1, 1));
                    layout.Add((pending % 10, quantityX[2].AsSingle(), quantityY, 1, 1));
                }
            }
            using var headerName = rows["header_name_origin"].AsGodotArray(); using var headerPrice = rows["header_price_origin"].AsGodotArray(); using var prices = _interface["sale_prices"].AsGodotDictionary();
            if (names.ContainsKey(selectedId)) raster.Add((names[selectedId].AsGodotDictionary(), headerName[0].AsSingle(), headerName[1].AsSingle(), Colors.White, "mix"));
            if (!prices.ContainsKey(selectedId)) return Error.FileMissingDependencies;
            raster.Add((prices[selectedId].AsGodotDictionary(), headerPrice[0].AsSingle(), headerPrice[1].AsSingle(), Colors.White, "mix"));
        }
        if (page is "buy" or "sell_items" && _interface.ContainsKey("money"))
        {
            using var money = _interface["money"].AsGodotDictionary(); using var fields = money["fields"].AsGodotArray(); using var origins = money["origins"].AsGodotArray();
            for (int row = 0; row < fields.Count; row++)
            {
                var value = shop.GetValueOrDefault(fields[row]); if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(value.AsDouble()) || value.AsDouble() != Math.Truncate(value.AsDouble()) || value.AsDouble() < 0 || value.AsDouble() > 999999999) return Error.InvalidParameter;
                string digits = value.AsInt32().ToString(); using var numberOrigin = origins[row].AsGodotArray(); int first = money["digits"].AsInt32() - digits.Length;
                for (int index = 0; index < digits.Length; index++) layout.Add((digits[index] - '0', numberOrigin[0].AsSingle() + (first + index) * money["spacing"].AsSingle(), numberOrigin[1].AsSingle(), 1, 1));
            }
            using var operators = money["operators"].AsGodotDictionary(); using var position = money["operator_origin"].AsGodotArray();
            layout.Add((operators[page].AsInt32(), position[0].AsSingle(), position[1].AsSingle(), 1, 1));
        }
        if (page == "sell_equipped")
        {
            if (shop.GetValueOrDefault("equipped_members").VariantType != Variant.Type.Array) return Error.InvalidParameter;
            using var members = shop["equipped_members"].AsGodotArray(); using var selector = _interface["equipped_selector"].AsGodotDictionary(); using var positions = selector["portrait_x"].AsGodotArray();
            var cursor = shop.GetValueOrDefault("equipped_cursor");
            if (members.Count > positions.Count || cursor.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(cursor.AsDouble()) || cursor.AsDouble() != Math.Truncate(cursor.AsDouble()) || cursor.AsDouble() < 0 || cursor.AsDouble() >= Math.Max(1, members.Count)) return Error.InvalidParameter;
            int previous = -1;
            for (int index = 0; index < members.Count; index++)
            {
                var member = members[index]; if (member.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(member.AsDouble()) || member.AsDouble() != Math.Truncate(member.AsDouble()) || member.AsDouble() < 0 || member.AsDouble() > 10 || member.AsInt32() <= previous) return Error.InvalidParameter;
                previous = member.AsInt32();
                layout.Add((selector["portrait_glyph_base"].AsInt32() + previous, positions[index].AsSingle(), selector["portrait_y"].AsSingle(), 1, 1));
            }
            using var text = _interface["text"].AsGodotDictionary(); using var lines = selector["text"].AsGodotArray(); using var origins = selector["origins"].AsGodotArray();
            for (int index = 0; index < lines.Count; index++)
            {
                using var position = origins[index].AsGodotArray(); raster.Add((text[lines[index].AsInt32().ToString()].AsGodotDictionary(), position[0].AsSingle(), position[1].AsSingle(), Colors.White, "mix"));
            }
        }
        if (confirmationPage)
        {
            var choice = shop.GetValueOrDefault("confirmation"); if (choice.VariantType != Variant.Type.Bool) return Error.InvalidParameter;
            using var confirmation = _interface["confirmation"].AsGodotDictionary(); using var text = _interface["text"].AsGodotDictionary(); using var pages = confirmation["text"].AsGodotDictionary(); using var lines = pages[page].AsGodotArray(); using var origins = confirmation["origins"].AsGodotArray();
            for (int index = 0; index < lines.Count; index++)
            {
                using var position = origins[index].AsGodotArray(); raster.Add((text[lines[index].AsInt32().ToString()].AsGodotDictionary(), position[0].AsSingle(), position[1].AsSingle(), Colors.White, "mix"));
            }
            using var cursors = confirmation["cursors"].AsGodotDictionary(); using var cursor = cursors[choice.AsBool() ? "yes" : "no"].AsGodotArray();
            layout.Add((confirmation["cursor_glyph"].AsInt32(), cursor[0].AsSingle(), cursor[1].AsSingle(), 2, confirmation["cursor_scale"].AsSingle()));
            if (page.EndsWith("_confirm", StringComparison.Ordinal))
            {
                var total = shop.GetValueOrDefault(page.StartsWith("buy", StringComparison.Ordinal) ? "basket_cost" : "sell_cost");
                if (total.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(total.AsDouble()) || total.AsDouble() != Math.Truncate(total.AsDouble()) || total.AsDouble() < 0 || total.AsDouble() > 999999999) return Error.InvalidParameter;
                string digits = total.AsInt32().ToString(); using var position = confirmation["total_origin"].AsGodotArray(); int first = confirmation["total_digits"].AsInt32() - digits.Length;
                for (int index = 0; index < digits.Length; index++) layout.Add((digits[index] - '0', position[0].AsSingle() + (first + index) * confirmation["total_spacing"].AsSingle(), position[1].AsSingle(), 1, 1));
            }
        }
        var polygonsByLayer = new List<(GDictionary Quad, int Layer)>();
        if (page is "buy" or "sell_items" or "sell_equipped" || confirmationPage)
        {
            using var windows = _interface["windows"].AsGodotDictionary(); using var boxes = windows[confirmationPage ? "confirmation" : page].AsGodotArray();
            foreach (var value in boxes)
            {
                using var box = value.AsGodotDictionary(); using var parts = box["quads"].AsGodotArray();
                foreach (var part in parts) polygonsByLayer.Add((part.AsGodotDictionary().Duplicate(), -1));
                polygonsByLayer.Add((new GDictionary { ["offset"] = box["origin"], ["size"] = box["size"], ["color"] = windows["fill_color"] }, -1));
            }
        }
        if (page == "sell_equipped")
        {
            using var members = shop["equipped_members"].AsGodotArray();
            if (members.Count > 0)
            {
                using var selector = _interface["equipped_selector"].AsGodotDictionary(); using var positions = selector["portrait_x"].AsGodotArray(); using var extent = selector["selected_size"].AsGodotArray();
                float x = positions[shop["equipped_cursor"].AsInt32()].AsSingle(), y = selector["portrait_y"].AsSingle(), width = extent[0].AsSingle(), height = extent[1].AsSingle();
                foreach (var edge in new[] { new Rect2(x, y, width, 1), new Rect2(x + width, y, 1, height), new Rect2(x, y + height, width, 1), new Rect2(x, y, 1, height) })
                    polygonsByLayer.Add((new GDictionary { ["offset"] = new GArray { edge.Position.X, edge.Position.Y }, ["size"] = new GArray { edge.Size.X, edge.Size.Y }, ["color"] = selector["selected_color"] }, 2));
            }
        }
        foreach (var placement in layout)
        {
            using var glyph = glyphs[placement.Glyph.ToString()].AsGodotDictionary(); using var polygons = glyph["quads"].AsGodotArray();
            foreach (var value in polygons)
            {
                using var polygon = value.AsGodotDictionary(); if (!polygon.ContainsKey("texture")) continue;
                string key = polygon["texture"].AsString();
                using var offset = polygon["offset"].AsGodotArray(); using var size = polygon["size"].AsGodotArray();
                polygonsByLayer.Add((new GDictionary { ["texture"] = key, ["offset"] = new GArray { placement.X + offset[0].AsSingle() * placement.Scale, placement.Y + offset[1].AsSingle() * placement.Scale }, ["size"] = new GArray { size[0].AsSingle() * placement.Scale, size[1].AsSingle() * placement.Scale }, ["flip_x"] = polygon["flip_x"], ["flip_y"] = polygon["flip_y"] }, placement.Layer));
            }
        }
        foreach (var label in raster)
        {
            using var record = label.Label; string key = record["texture"].AsString();
            polygonsByLayer.Add((new GDictionary { ["texture"] = key, ["offset"] = new GArray { label.X, label.Y }, ["size"] = record["size"], ["color"] = new GArray { label.Tint.R, label.Tint.G, label.Tint.B, label.Tint.A }, ["blend"] = label.Blend }, 0));
        }
        foreach (var entry in polygonsByLayer)
        {
            if (!entry.Quad.ContainsKey("texture")) continue;
            string key = entry.Quad["texture"].AsString();
            if (!_textures.TryGetValue(key, out var texture))
            {
                string path = assets.ResolvedAssets.GetValueOrDefault(key, "").AsString(); if (path == "") return Error.FileMissingDependencies;
                using var image = Image.LoadFromFile(path); if (image == null) return Error.FileCorrupt;
                texture = ImageTexture.CreateFromImage(image); texture.ResourceName = key; _textures[key] = texture;
            }
            entry.Quad["texture"] = texture;
        }
        // The menu submits separate label/orb buffers to its ordering table;
        // the final draw places the orbs behind labels, with the cursor above.
        var quads = new GArray();
        for (int layer = -1; layer < 3; layer++) for (int index = polygonsByLayer.Count - 1; index >= 0; index--) if (polygonsByLayer[index].Layer == layer) quads.Add(polygonsByLayer[index].Quad);
        return field.PresentCommand(new() { ["type"] = "screen.quads.show", ["args"] = new GDictionary { ["key"] = "shop.menu", ["screen_position"] = new GArray { 0, 0 }, ["quads"] = quads } });
    }
}
