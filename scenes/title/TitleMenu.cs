using Godot;
using System.Collections.Generic;

namespace Xeno;

public partial class TitleMenu : Control
{
    public static readonly Vector2[] Positions = { new(69,140), new(74,160), new(75,180), new(74,200) };
    public static readonly Vector2[] Orbs = { new(60,137), new(65,157), new(66,177), new(65,197) };
    public static readonly Vector2[] Cursors = { new(67,110), new(72,130), new(73,150), new(72,170) };
    public static readonly string[] Labels = { "new_game", "continue", "sound", "settings" };
    public int Selected, RevealTicks;
    private XenogearsAssets _assets = null!;
    public override void _Ready()
    {
        _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); Resized += LayoutButtons;
        for (int index = 0; index < GetChildCount(); index++) { int selection = index; var button = GetChild<Button>(index); button.FocusEntered += () => { Selected = selection; QueueRedraw(); }; button.MouseEntered += button.GrabFocus; } LayoutButtons();
    }
    public override void _PhysicsProcess(double delta) { if (RevealTicks < 8) { RevealTicks++; QueueRedraw(); } else SetPhysicsProcess(false); }
    private void LayoutButtons() { var factor = Size / new Vector2(320, 224); for (int index = 0; index < GetChildCount(); index++) { var button = GetChild<Button>(index); button.Position = (Positions[index] - new Vector2(10, 4)) * factor; button.Size = new Vector2(80, 17) * factor; } QueueRedraw(); }
    public override void _Draw()
    {
        if (_assets == null) return; var factor = Size / new Vector2(320, 224);
        if (_assets.MenuTextures.GetValueOrDefault("cursor").AsGodotObject() is Texture2D cursor && RevealTicks >= 8) DrawTextureRect(cursor, new Rect2(Cursors[Selected] * factor, _assets.MenuSizes["cursor"].AsVector2() * factor), false);
        for (int index = 0; index < Labels.Length; index++)
        {
            if (RevealTicks < 8 && (index == 3 || 2 - index >= 1 + RevealTicks / 2)) continue;
            if (_assets.MenuTextures.GetValueOrDefault(index == Selected ? "orb_selected" : "orb").AsGodotObject() is Texture2D orb) DrawTextureRect(orb, new Rect2(Orbs[index] * factor, _assets.MenuSizes["orb"].AsVector2() * factor), false);
        }
        for (int index = 0; index < Labels.Length; index++)
        {
            if (RevealTicks < 8 && (index == 3 || 2 - index >= RevealTicks / 2)) continue;
            if (_assets.MenuTextures.GetValueOrDefault(Labels[index]).AsGodotObject() is Texture2D label) DrawTextureRect(label, new Rect2(Positions[index] * factor, _assets.MenuSizes[Labels[index]].AsVector2() * factor), false);
        }
    }
}
