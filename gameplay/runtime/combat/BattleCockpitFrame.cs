// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Menu;

namespace Xeno.Combat;

/// <summary>
/// The Gear cockpit as the battle overlay draws it, as GPU packets into the HUD's order-table entry: the per-frame HUD
/// (80076418, and 800764ec while a battle event holds HUD mode 2) runs the decoration 80088b80 and then 80074ab8, after the
/// draw modes (80073fb8), so the cockpit is linked last and the GPU draws it first, under the rest of the HUD. 80074ab8
/// links each pool of the turn's work area ([800d2db4]) through 800728b8, the glyphs' quads in the order the builders made
/// them (<see cref="GearCockpit.Append"/> holds the pools' content and order: <see cref="GearCommandPanel"/>,
/// <see cref="GearFuelLine"/>, <see cref="GearCockpitDecoration"/>). Each glyph's quads come from 8002675c
/// (<see cref="GlyphTable.Emit"/>); blend 1 is 80076b68 (semi-transparent, texture shading on with colour 80h, texture page
/// ABR 1 additive), blend 2 is 80076bf0 (the same with ABR 2 subtractive), blend 0 stays raw and opaque.
/// </summary>
public sealed class BattleCockpitFrame
{
    private readonly GlyphTable _glyphs;
    private readonly CockpitGlyph[] _cockpit = new CockpitGlyph[GearCockpit.Capacity];
    private readonly PartyWindowGlyph[] _fuel = new PartyWindowGlyph[GearFuelLine.Capacity];
    private readonly List<MenuPacket> _scratch = new(32);
    private GearCommandPanel? _panel;
    private bool _shown, _decorated;
    private long _fuelValue, _maxFuel;

    /// <summary>The decoration 80088b80 on its own generator (<see cref="GearCockpitDecoration"/>).</summary>
    public GearCockpitDecoration Decoration { get; }

    public BattleCockpitFrame(GlyphTable glyphs, uint decorationSeed = GearCockpitDecoration.InitialSeed) { _glyphs = glyphs; Decoration = new(decorationSeed); }

    /// <summary>8007ff14 for a mounted turn (not character 7): 8007fec4 clears the turn's work area, 80089af8 builds the
    /// panel from the values 8009a2d4 latched.</summary>
    public void BeginTurn(GearCommandPanel panel) { _panel = panel; Decoration.BeginTurn(); }

    /// <summary>The flags and values this frame's 80074ab8 reads: work2 + c7h (<paramref name="shown"/>: the level and fuel
    /// line), + adh (<paramref name="decorated"/>: the decoration and the rest of the panel), the fuel line's values (the
    /// line 800898f0 built at the turn's set-up).</summary>
    public void Set(bool shown, bool decorated, long fuel, long maxFuel) { _shown = shown; _decorated = decorated; _fuelValue = fuel; _maxFuel = maxFuel; }

    /// <summary>80088b80 (while + adh) then 80074ab8 into <paramref name="table"/>.</summary>
    public void Link(MenuOrderTable table, int entry)
    {
        if (!_shown && !_decorated) return;
        if (_decorated) Decoration.Update();
        int fuelCount = 0;
        if (_shown && !GearFuelLine.Append(_fuel, ref fuelCount, _fuelValue, _maxFuel)) throw new InvalidOperationException($"The Gear fuel line cannot show {_fuelValue}/{_maxFuel}.");
        int count = 0;
        if (!GearCockpit.Append(_cockpit, ref count, _shown, _decorated, _panel, _fuel.AsSpan(0, fuelCount), Decoration)) throw new InvalidOperationException("The Gear cockpit does not fit its pools.");
        // Append leaves paint order (the last linked first): link from its end.
        for (int index = count - 1; index >= 0; index--)
        {
            var glyph = _cockpit[index];
            _scratch.Clear(); _glyphs.Emit(_scratch.Add, glyph.Glyph, glyph.X, glyph.Y);
            foreach (var packet in _scratch)
            {
                if (glyph.Blend == 0) { table.Add(entry, packet); continue; }
                var words = (uint[])packet.Words.Clone();
                words[0] = 0x2eu << 24 | 0x808080u; words[4] |= (glyph.Blend == 1 ? 0x20u : 0x40u) << 16;
                table.Add(entry, new MenuPacket(words));
            }
        }
    }
}
