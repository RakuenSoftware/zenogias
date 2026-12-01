// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno.Combat;

/// <summary>
/// The battle's name labels and their two windows, as the battle overlay keeps them:
/// <list type="bullet">
/// <item>8007819c (battle start): window 5 (8, 2ah, 70h, 12h), the enemy-name window, and window 4 (20h, c8h, f4h, 12h),
/// the attack-name window, built at once (8008f8f4 without growth) and hidden (work2 + b5h / b4h = 0); the eight labels at
/// 800d36c8 + 60h * i (800780a8: POLY_FT4, colour 80h, opaque, raw; CLUT 80059414 for an odd label, 800595d4 for an even
/// one, the text palette's at (0, 1f0h); page GetTPage(0, 0, 3c0h, dh * (i / 2))), each pair (2k, 2k + 1) sharing one text
/// buffer (8008ac00(39h)) uploaded to (3c0h, dh * k, 3ch, dh) (+50h).</item>
/// <item>80071d18..80071d88 (an enemy's turn, 80071b94(0), unless its placement byte has 80h or its status +34h has 400h):
/// the enemy's name (the set's name table 800c3ddc, entry 800c3e3d + slot) rendered by 80034eac into label 0's buffer
/// (row words 39h | 1 + 3, plane 0), its width to +5eh, the buffer uploaded (800769e8), label 0 shown and window 5
/// (work2 + b5h).</item>
/// <item>80078658 (a plan's name row, context type 0ch): while the label counter 800c3e8c is below 9, the row's name into
/// label 800c3e8c's buffer (plane counter &amp; 1) and uploaded; the action record keeps the label (+172h); the counter
/// starts each turn at 1 (80071b94).</item>
/// <item>80079e18(label) shows a label and window 4, 80079e4c(label) hides them, 80071a8c hides every label and both windows
/// (the end of an enemy's turn).</item>
/// <item>8007500c, every frame of HUD modes 1 and 2: each shown label i (80076c78 then AddPrim): label 0 at (40h - w / 2,
/// 2ch), texels (0, 0); the others at (9ah - w / 2, cah), texels (0, dh * (i / 2)); w the label's width, 13 high.</item>
/// </list>
/// </summary>
public sealed class BattleHudLabels
{
    public const int Count = 8, Rows = 0xd, Words = 0x3c, StripX = 0x3c0;
    public const int EnemyWindow = 5, NameWindow = 4;
    /// <summary>The text palette's CLUTs (80033698(0, 1f0h) by the interface loader 801e56c4): 800595d4 even, 80059414 odd.</summary>
    public static readonly int EvenClut = MenuPacket.Clut(0, 0x1f0), OddClut = MenuPacket.Clut(0x10, 0x1f0);
    private readonly PsxVram _vram;
    private readonly XenoFont _font;
    private readonly XenoDisc? _disc;
    private readonly ushort[][] _strips = new ushort[Count / 2][];
    private readonly int[] _widths = new int[Count];
    private readonly bool[] _shown = new bool[Count];
    private readonly IReadOnlyList<MenuPacket> _enemyWindow, _nameWindow;
    private bool _enemyWindowShown, _nameWindowShown;
    /// <summary>800c3e8c: the next label a plan's name row takes.</summary>
    public int Counter { get; private set; } = 1;

    public BattleHudLabels(PsxVram vram, XenoFont font, BattleWindowFrame windows, XenoDisc? disc = null)
    {
        _vram = vram; _font = font; _disc = disc;
        for (int pair = 0; pair < _strips.Length; pair++) _strips[pair] = new ushort[Words * Rows];
        // 8007819c runs with the HUD mode 80071180 left (2).
        _enemyWindow = windows.Build(8, 0x2a, 0x70, 0x12, 2);
        _nameWindow = windows.Build(0x20, 0xc8, 0xf4, 0x12, 2);
    }

    /// <summary>80034eac into the label's pair buffer (its plane), then the buffer's upload; the width kept.</summary>
    private void Render(int label, ReadOnlySpan<byte> text)
    {
        var strip = _strips[label / 2];
        _widths[label] = LabelRaster.Render(_font, text, _disc, strip, Words, label & 1, Words * 4 - 12);
        _vram.Write(StripX, Rows * (label / 2), Words, Rows, strip);
    }

    /// <summary>80071d18..80071d88: the enemy's name as label 0, shown with window 5.</summary>
    public void EnemyName(ReadOnlySpan<byte> name) { Render(0, name); _shown[0] = true; _enemyWindowShown = true; }

    /// <summary>80071b94's start: the label counter 800c3e8c back to 1.</summary>
    public void BeginTurn() => Counter = 1;

    /// <summary>80078658: a plan's name row into the next label; returns the label (the action record's +172h), or -1 once the
    /// counter has reached 9 (nothing rendered).</summary>
    public int Name(ReadOnlySpan<byte> name)
    {
        if (Counter >= 9) return -1;
        if (Counter >= Count) throw new InvalidDataException($"Label counter {Counter} names a label past the eight (800d36c8 + 60h * i).");
        int label = Counter++; Render(label, name); return label;
    }

    /// <summary>80078658 for a plan row whose record holds <paramref name="label"/> (+172h): the name rendered into that label.</summary>
    public void Name(int label, ReadOnlySpan<byte> name) { Check(label); if (label == 0) throw new ArgumentOutOfRangeException(nameof(label), "Label 0 is the enemy's name (80071d18), not a plan row's."); Render(label, name); }

    /// <summary>80079e18: the label and window 4 shown.</summary>
    public void Show(int label) { Check(label); _shown[label] = true; _nameWindowShown = true; }
    /// <summary>80079e4c: the label and window 4 hidden.</summary>
    public void Hide(int label) { Check(label); _shown[label] = false; _nameWindowShown = false; }
    /// <summary>80071a8c: every label and both windows hidden.</summary>
    public void HideAll() { Array.Clear(_shown); _enemyWindowShown = _nameWindowShown = false; }

    private static void Check(int label) { if ((uint)label >= Count) throw new ArgumentOutOfRangeException(nameof(label), $"Label {label} is not one of the eight."); }

    /// <summary>8007500c: the shown labels.</summary>
    public void LinkLabels(MenuOrderTable table, int entry)
    {
        int page = MenuPacket.Page(0, 0, StripX, 0);
        for (int label = 0; label < Count; label++)
        {
            if (!_shown[label]) continue;
            int width = _widths[label] & 0xff;
            int x = label == 0 ? 0x40 - width / 2 : 0x9a - width / 2, y = label == 0 ? 0x2c : 0xca, v = label == 0 ? 0 : (byte)(Rows * (label / 2));
            x = (ushort)x;
            table.Add(entry, MenuPacket.TexturedQuad([((short)x, y), ((short)(x + width), y), ((short)x, y + Rows), ((short)(x + width), y + Rows)],
                [(0, v), (width, v), (0, v + Rows), (width, v + Rows)], (label & 1) != 0 ? OddClut : EvenClut, page, 0x808080, semi: false, raw: true));
        }
    }

    /// <summary>80073fb8's window loop (windows 0..6 in order, after the draw mode 8908h): window 4 then window 5 while shown.</summary>
    public void LinkWindows(MenuOrderTable table, int entry)
    {
        if (_nameWindowShown) foreach (var packet in _nameWindow) table.Add(entry, packet);
        if (_enemyWindowShown) foreach (var packet in _enemyWindow) table.Add(entry, packet);
    }
}
