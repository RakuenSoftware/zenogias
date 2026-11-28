// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The battle modules' screen polygons (ribbons, waves, stretches, trails, the shatter's fragments) placed where retail's
/// ordering table puts them. Each drawing files its primitives at an entry (<see cref="BattleCamera"/>'s order: a sprite's
/// +2e, a ribbon's owner +2e -/+ 2, a trail part's own otz, the shatter at entry 0); the entry stands at the view depth
/// <see cref="BattleCamera.EntryViewZ"/> (battle units, 64 to the engine's world unit as <see cref="ShowCamera"/> places the
/// eye), and the engine's <see cref="FieldScene.ShowScreenPolygons"/> sets each polygon at that depth so the depth-tested
/// scene covers it or is covered by it. The polygons of one entry are one engine key, listed in the order the GPU draws
/// them: retail links each new primitive at the head of its entry, so the last one added is drawn first.
/// </summary>
public partial class DiscBattleView
{
    /// <summary>This frame's polygons in the order the drawings added them, with their entries.</summary>
    private readonly List<(int Entry, ScreenPolygon Polygon)> _screenPolygons = new();
    private readonly Dictionary<int, List<ScreenPolygon>> _entryPolygons = new();
    private readonly HashSet<int> _shownEntries = new(), _drawnEntries = new();

    /// <summary>The engine's world units of a battle view z (as the camera's eye and target, <see cref="ShowCamera"/>).</summary>
    private static float EntryDepth(int entry) => BattleCamera.EntryViewZ(entry) / 64f;

    private static string EntryKey(int entry) => "battle-order-" + entry.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Files a polygon at <paramref name="entry"/> (corners in the 320x224 frame, packet order 0, 1, 2, 3).</summary>
    private void AddPolygon(int entry, Texture2D? texture, Vector2[] corners, Vector2[] uv, Color[] colours, CanvasItemMaterial.BlendModeEnum blend)
        => _screenPolygons.Add((entry, new ScreenPolygon(texture, corners, uv, colours, EntryDepth(entry), blend)));

    /// <summary>A task's order-table entry as the module draws compute it (module 2 801fc09c..801fc198, module 4
    /// 801fc57c..801fc678): the sprite's +2e (<see cref="BattleCamera.SpriteEntry"/> of its place through the frame's view);
    /// for a screen-space sprite (+3c bit 24) fffh with +3c bit 25, else its bias +30; with +3c bit 29 its parent's (+70)
    /// +2e.</summary>
    private int ModuleEntry(BattleEffectTask task, in GteMatrix frame)
    {
        uint flags = task.U32(0x3c);
        if ((flags & 0x01000000u) != 0) return (flags & 0x02000000u) != 0 ? 0xfff : task.S16(0x30);
        if ((flags & 0x20000000u) != 0 && task.Parent is { } parent) return SpriteEntryOf(parent, frame);
        return SpriteEntryOf(task, frame);
    }

    /// <summary>8002526c..8002531c: a sprite's +2e from its place through the frame's view (0 when FLAG bit 15 is set).</summary>
    private int SpriteEntryOf(BattleEffectTask task, in GteMatrix frame) => Camera.CuedSpriteEntry(PsxGte.RotTrans(frame, task.S16(2), task.S16(6), task.S16(0xa)).Z, (short)task.S16(0x30));

    /// <summary>The frame's polygons, one engine key per entry (drawn last-added first); keys of entries no longer used are hidden.</summary>
    private void ShowScreenPolygons()
    {
        foreach (var list in _entryPolygons.Values) list.Clear();
        _drawnEntries.Clear();
        for (int index = _screenPolygons.Count - 1; index >= 0; index--)
        {
            var (entry, polygon) = _screenPolygons[index];
            if (!_entryPolygons.TryGetValue(entry, out var list)) _entryPolygons[entry] = list = new();
            list.Add(polygon); _drawnEntries.Add(entry);
        }
        foreach (int entry in _drawnEntries)
            if (Field.ShowScreenPolygons(EntryKey(entry), _entryPolygons[entry]) != Error.Ok) throw new InvalidOperationException($"The battle's screen polygons at order entry {entry} cannot be drawn.");
        foreach (int entry in _shownEntries) if (!_drawnEntries.Contains(entry)) Field.HideScreenPolygons(EntryKey(entry));
        _shownEntries.Clear(); _shownEntries.UnionWith(_drawnEntries);
    }

    /// <summary>A packet's colours and blend from a screen quad's look (texel x colour, semi-transparency as the quads draw it).</summary>
    private static Color[] Corners(Color tint) => [tint, tint, tint, tint];
    private static Vector2 Point((int X, int Y) p) => new(p.X, p.Y);
    private static readonly Vector2[] WholeUv = [new(0, 0), new(1, 0), new(0, 1), new(1, 1)];
}
