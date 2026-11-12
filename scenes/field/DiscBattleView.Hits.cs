using Godot;
using System.Collections.Generic;
using Xeno.Combat;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// The hit numbers, Miss and the "total damage" (<see cref="BattleDamageDisplays"/>) as their objects draw them
/// (<see cref="BattleHitDrawing"/>): POLY_FT4 packets of the combat interface's glyphs, projected through the battle camera
/// 800d30bc with the frame's GTE offset and screen distance, linked at the world order table's front entry [8005956c]
/// (entry 0 of <see cref="AddPolygon"/>) and drawn by the one packet presenter from the battle's VRAM.
/// </summary>
public partial class DiscBattleView
{
    private BattleHitTables? _hitTables;
    private readonly List<MenuPacket> _hitPackets = new();
    /// <summary>The hit display's packets drawn last (GPU order), for validators.</summary>
    public IReadOnlyList<MenuPacket> HitPackets => _hitPackets;

    /// <summary>Once per battle frame with the world's drawings: the live objects' packets at entry 0, each in the order the GPU
    /// draws them (<see cref="AddPolygon"/> keeps the last one added first).</summary>
    private void PresentHitNumbers()
    {
        _hitPackets.Clear();
        if (_hudSource == null || _disc == null) return;
        var displays = Encounter.State.Displays;
        if (displays.ActiveMask == 0 && !displays.TotalShown && displays.Copies.Count == 0) return;
        _hitTables ??= new BattleHitTables(new BattleOverlayTables(_disc));
        BattleHitDrawing.Draw(displays, _hudSource.Glyphs, _hitTables, Camera.View(), Camera.GeomOffsetX, Camera.GeomOffsetY, Xeno.Battle.BattleCamera.ScreenDistance, _hitPackets);
        var polygons = _hudPresenter.Polygons(_hitPackets);
        for (int index = polygons.Count - 1; index >= 0; index--)
        {
            var p = polygons[index];
            AddPolygon(0, p.Texture, p.Corners, p.Uv, p.Colors, p.Blend);
        }
    }
}
