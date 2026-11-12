using Godot;
using System;
using System.Threading.Tasks;

namespace Xeno.Tests;

/// <summary>
/// --map-menu: on the world map (disc path), after the map battle has returned, the player presses the menu button
/// (triangle, pad 0x10: 80090b88 requests, 80071890 serves it through the kernel menu 8001c634) and works the main menu
/// with real input: Items (one use of the first listed item on the first member), Status, Equip, then leaves. The menu
/// must act on the one campaign (the same XenoWorld and roster records the map and its battles use) and the map must
/// resume where it stood.
/// </summary>
public partial class ValidateDiscWorldMap
{
    private bool _mapMenu, _mapMenuDone;

    private async Task MapMenu(TitleLoop loop)
    {
        _mapMenuDone = true;
        var world = loop.Campaign ?? throw new InvalidOperationException("The map has no campaign.");
        var owner = loop.FieldView!.ScriptState!.WorldMap!; int x = owner.X, z = owner.Z;
        var leader = world.Roster.Active[0];
        // A player presses once the map has faded in (80071890 drops a request during the fade, 8009c178) and stands
        // outside every exit region; the party is left standing.
        Hold(null);
        for (int frame = 0; frame < 600 && !(owner.FadeFrames == 0 && owner.Enabled && owner.Package.ExitAt(0, owner.X, owner.Z) < 0); frame++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        for (int frame = 0; frame < 10; frame++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        x = owner.X; z = owner.Z;
        // The press edge: held for two map frames, then released.
        for (int frame = 0; frame < 2; frame++) { Hold("battle_medium"); loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        Hold(null);
        for (int frame = 0; frame < 30 && !loop.MainMenu.IsOpen; frame++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        if (!loop.MainMenu.IsOpen) throw new InvalidOperationException("The menu button did not open the main menu on the map.");
        var menu = loop.MainMenu;
        // The menu's opening (arc unfold, panels sliding) loses presses until it ends.
        for (int frame = 0; menu.Opening && frame < 600; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!ReferenceEquals(menu.State.Campaign, world)) throw new InvalidOperationException("The map's menu opened over another campaign.");
        GD.Print($"DISC_WORLDMAP menu open cursor={menu.State.Cursor} request_mode={menu.State.RequestMode} members={menu.State.Members} leader={menu.Catalog!.Names[menu.State.Party[menu.State.Member]]} gold={world.Gold}");
        await Capture("map-menu");
        async Task Enter(MainMenuEntry entry)
        {
            while (menu.State.Cursor != (int)entry) await Tap("ui_up");
            await Tap("ui_accept");
            // The entry's opening (MenuEntry) loses presses until it ends.
            for (int frame = 0; menu.Entering && frame < 600; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await Pause(0.3);
        }
        async Task Leave(MainMenuEntry entry)
        {
            for (int i = 0; i < 6 && menu.IsOpen && !(menu.State.Cursor == (int)entry && TopLevel(menu)); i++) await Tap("ui_cancel");
            // The entry's closing loses presses until it ends.
            for (int frame = 0; menu.Closing && frame < 600; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        // Items: the first listed item on the first member (the cursor starts on the list; confirm picks it, confirm uses it).
        long hp = leader.Hp; var items = world.Inventory.Categories[0]; int firstItem = -1, firstQuantity = 0;
        foreach (var stack in items) if (stack.Item != 0 && stack.Quantity > 0) { firstItem = stack.Item; firstQuantity = stack.Quantity; break; }
        await Enter(MainMenuEntry.Items); await Capture("map-menu-items");
        await Tap("ui_accept"); await Tap("ui_accept"); await Pause(0.3);
        string used = menu.Status.Replace('\n', ' ');
        int quantity = firstItem < 0 ? 0 : world.Inventory.Quantity(firstItem);
        GD.Print($"DISC_WORLDMAP menu items status=\"{used}\" item={firstItem} quantity={firstQuantity}->{quantity} leader_hp={hp}->{leader.Hp}");
        if (used.StartsWith("Used", StringComparison.Ordinal) && quantity != firstQuantity - 1) throw new InvalidOperationException("An item used in the map's menu was not taken from the one inventory.");
        if (!ReferenceEquals(world.Roster.Active[0], leader)) throw new InvalidOperationException("The map's menu replaced a roster record.");
        await Leave(MainMenuEntry.Items);
        await Enter(MainMenuEntry.Status); await Capture("map-menu-status"); await Leave(MainMenuEntry.Status);
        // Equip: the first accessory row (down), its list (confirm: the blank row heads it), confirm takes the accessory
        // off into the accessory bank of the one inventory.
        int Bank2() { int sum = 0; foreach (var stack in world.Inventory.Categories[2]) if (stack.Item != 0) sum += stack.Quantity; return sum; }
        string worn = string.Join(",", leader.Accessories); int bank2 = Bank2();
        await Enter(MainMenuEntry.Equip); await Capture("map-menu-equip");
        await Tap("ui_down"); await Tap("ui_accept"); await Pause(0.2); await Capture("map-menu-equip-list"); await Tap("ui_accept"); await Pause(0.2);
        GD.Print($"DISC_WORLDMAP menu equip leader_accessories={worn}->{string.Join(",", leader.Accessories)} accessory_bank_units={bank2}->{Bank2()} status=\"{menu.Status.Replace('\n', ' ')}\"");
        if (worn != string.Join(",", leader.Accessories) && Bank2() == bank2) throw new InvalidOperationException("An accessory changed in the map's menu without the one inventory changing.");
        if (!ReferenceEquals(world.Roster.Active[0], leader)) throw new InvalidOperationException("The map's menu replaced a roster record.");
        await Leave(MainMenuEntry.Equip);
        while (menu.IsOpen) await Tap("ui_cancel");
        for (int frame = 0; frame < 10; frame++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
        var after = loop.FieldView!.ScriptState!.WorldMap!;
        GD.Print($"DISC_WORLDMAP menu closed paused={loop.Paused} same_campaign={ReferenceEquals(loop.Campaign, world)} same_map={ReferenceEquals(after, owner)} at=({after.X >> 12},{after.Z >> 12}) before=({x >> 12},{z >> 12})");
        if (!ReferenceEquals(loop.Campaign, world) || !ReferenceEquals(after, owner) || loop.Paused) throw new InvalidOperationException("The map did not resume its own state after the menu.");
    }

    private static bool TopLevel(MainMenu menu)
    {
        foreach (string name in new[] { "_items", "_equip", "_statusScreen", "_abilities", "_skills", "_gearScreen", "_file" })
            if (typeof(MainMenu).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(menu) != null) return false;
        return menu.IsOpen;
    }
    private async Task Pause(double seconds) { ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000); while (Time.GetTicksMsec() < end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    private async Task Tap(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true }); await Pause(0.08);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false }); await Pause(0.08);
    }
}
