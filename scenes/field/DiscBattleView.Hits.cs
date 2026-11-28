// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System.Collections.Generic;
using Xeno.Combat;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// The hit numbers, Miss and the "total damage" (<see cref="BattleDamageDisplays"/>) as their objects draw them
/// (<see cref="BattleHitDrawing"/>): POLY_FT4 packets of the combat interface's glyphs, projected through the battle camera
/// 800d30bc with the frame's GTE offset and screen distance and linked at the world order table's front entry [8005956c],
/// which the GPU draws after every other world entry: they are drawn by the one packet presenter from the battle's VRAM on a
/// frame canvas over the 3D scene and under the HUD's packets (the HUD's order table [800ccb04] is drawn after the world's).
/// </summary>
public partial class DiscBattleView
{
    private BattleHitTables? _hitTables;
    private (ushort, bool, bool, int, bool) _hitReport;
    private readonly List<MenuPacket> _hitPackets = new();
    /// <summary>The hit display's packets drawn last (GPU order), for validators.</summary>
    public IReadOnlyList<MenuPacket> HitPackets => _hitPackets;

    private Wol.Engine.Ui.ScreenPolygonCanvas? _worldFrontCanvas;
    private bool _hitsShown, _hitsStale;
    /// <summary>The hit display's own pictures (the HUD's presenter forgets its pictures whenever the gauges run).</summary>
    private readonly MenuFramePresenter _hitPresenter = new();

    /// <summary>Once per battle frame after the camera: the live objects' packets at entry 0's depth, in the order the GPU draws
    /// them.</summary>
    private void PresentHitNumbers()
    {
        _hitPackets.Clear();
        if (_hudSource == null || _disc == null) return;
        if (_result != null) { HideHits(); return; }
        var displays = Encounter.State.Displays;
        var report = (displays.ActiveMask, displays.TotalShown, displays.TotalBuilt, displays.Copies.Count, displays.Suppressed);
        if (report != _hitReport) { _hitReport = report; GD.Print($"XENO_BATTLE_HITS mask={displays.ActiveMask:x} total={displays.TotalShown} built={displays.TotalBuilt} value={displays.TotalValue} copies={displays.Copies.Count} suppressed={displays.Suppressed} tick={Engine.GetProcessFrames()}"); }
        if (displays.ActiveMask == 0 && !displays.TotalShown && displays.Copies.Count == 0) { HideHits(); return; }
        _hitTables ??= new BattleHitTables(new BattleOverlayTables(_disc));
        BattleHitDrawing.Draw(displays, _hudSource.Glyphs, _hitTables, Camera.View(), Camera.GeomOffsetX, Camera.GeomOffsetY, Xeno.Battle.BattleCamera.ScreenDistance, _hitPackets);
        _hitPresenter.Vram = Vram;
        // The VRAM changed under the decoded pictures: decode again, replacing the canvas's polygons in the same call.
        if (_hitsStale) { _hitPresenter.Invalidate(); _hitsStale = false; }
        if (_worldFrontCanvas?.Show(_hitPresenter.Polygons(_hitPackets), MenuFramePresenter.Frame) is { } shown && shown != Error.Ok) throw new System.InvalidOperationException($"The battle's hit display was refused by the canvas: {shown}.");
        _hitsShown = true;
    }

    private void HideHits() { if (_hitsShown) { _worldFrontCanvas?.Show([], MenuFramePresenter.Frame); _hitsShown = false; } }
}
