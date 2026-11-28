// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The battle's sprites as retail links them: every sprite object's built parts become POLY_FT4 quads
/// (<see cref="SpritePieces"/>, 8001e148 / 8001e3d8, the sprite's own shadow 8001e9bc) filed at the object's ordering-table
/// entry with the module drawings, in the kernel draw list's order (8001c9f8: the list [gp+424] walked from its head; 8001ca58
/// links each new object at the head, so the newest object draws first). Two draw routines own the sprites:
/// <list type="bullet">
/// <item>the combatants (800ba984 makes them through 8001d1d8 with the draw callback 800bab0c): nothing while 800c3664 is
/// set; +2e = RotTransPers' otz of the place through the frame view 800d30bc, shifted by [80050100], plus the bias +30 (0
/// with FLAG bit 15); drawn by 8001e298 at that entry when it is 1..fffh;</item>
/// <item>the effect interpreter's sprite tasks of drawing types 0, 5, 6 and 0eh (table 8004fd40: 80025258): nothing while
/// +b0 bit 8 and 800c3664; the same +2e through the frame view 8004fbb8; a camera-space task (+3c bit 24) builds its object
/// matrix (80022038), takes its place as the translation (80049d9c) and links its parts (8001e3d8) at fffh with +3c bit 25,
/// else at its bias +30; any other at its parent's (+70) +2e with +3c bit 29, else its own, through 8001e298.</item>
/// </list>
/// 8001e298 in a battle (800591ad set) first builds the object matrix (8001e148 -> 80022038: +3c bit 28, cleared), places
/// it (8001e148), links the parts (8001e3d8) and with +3c bit 2 the shadow (8001e9bc). The engine's sprite of every task drawn
/// here stays hidden.
/// </summary>
public partial class DiscBattleView
{
    private SpritePiecePictures? _piecePictures;
    private readonly List<SpritePiecePacket> _piecePackets = new();
    private readonly List<(ImageTexture Texture, Color Colour, CanvasItemMaterial.BlendModeEnum Blend)> _pieceLayers = new();
    /// <summary>The sprite packets linked this frame in link order: the task, the routine that drew it (800bab0c / 80025258),
    /// the entry and the packet (validators).</summary>
    public readonly List<(BattleEffectTask Task, uint Routine, int Entry, SpritePiecePacket Packet)> SpritePacketsDrawn = new();
    /// <summary>Sprite tasks whose engine sprite is hidden (drawn as pieces).</summary>
    private readonly HashSet<string> _screenDrawnActors = new();

    /// <summary>Drawing types whose kernel draw routine is 80025258 (table 8004fd40: types 0, 5, 6 and 0eh).</summary>
    private static bool SpriteDrawingType(int type) => type is 0 or 5 or 6 or 0xe;

    /// <summary>The draw routine that draws <paramref name="task"/> as a sprite object, or 0 when another routine draws it (a
    /// module drawing, a flat primitive, a model) or none.</summary>
    private uint SpriteRoutine(BattleEffectTask task)
    {
        if (task.Released || task.ModuleDrawing != null || task.Ticker == BattleEffectTicker.ModuleDrawing) return 0;
        // 800ba984 / 801e9978 make their objects with the tick 800bac50 and the draw 800bab0c.
        // A Gear's body record (800afb4c) is no sprite object: its Gear draws.
        if (task.Ticker == BattleEffectTicker.Sprite) return Array.IndexOf(Playback.Bodies, task) is var slot && slot >= 0 && Playback.Sprites[slot] != task ? 0 : 0x800bab0cu;
        if (task.DrawRoutine != 0) return 0;
        return SpriteDrawingType((int)((task.U32(0x40) >> 13) & 0xf)) ? 0x80025258u : 0;
    }

    /// <summary>One sprite draw as a validator sees it: the task's record, object, built parts and subgroup table before the
    /// draw, its parent's +2e, the frame view (8004fbb8 = 800d30bc), the geometry offset, 800c3664, and the packets linked
    /// with their entries (link order).</summary>
    public sealed record SpriteDrawTrace(string Name, uint Routine, byte[] Record, byte[] Object, byte[] Parts, byte[]? Table, short ParentEntry,
        GteMatrix Frame, int OffsetX, int OffsetY, bool Frozen, List<(int Entry, SpritePiecePacket Packet)> Packets, string Note = "");
    /// <summary>Set by a validator: every sprite draw is reported.</summary>
    public Action<SpriteDrawTrace>? SpriteTrace;

    /// <summary>The sprite draw of one task (800bab0c / 80025258), reported to <see cref="SpriteTrace"/>.</summary>
    private void PresentSpritePieces(BattleEffectTask task, uint routine, in GteMatrix frame)
    {
        if (SpriteTrace is not { } trace) { DrawSpritePieces(task, routine, frame); return; }
        int first = SpritePacketsDrawn.Count;
        var drawn = new SpriteDrawTrace(task.Name, routine, (byte[])task.Record.Clone(), (byte[])task.Object.Clone(), task.Parts.AsSpan(0, task.PartCount * Xeno.Disc.SpriteBank.PartSize).ToArray(),
            (byte[]?)task.SubgroupTable?.Clone(), task.Parent?.S16(0x2e) ?? 0, frame, Camera.GeomOffsetX, Camera.GeomOffsetY, Playback.Vm.CombatantsFrozen, new(),
            $"frame={task.Frame} alternate={task.OnAlternate} sheet={task.FrameSet?.SheetPictures} origin={task.Place.Origin} clut={task.Place.Clut}");
        DrawSpritePieces(task, routine, frame);
        for (int index = first; index < SpritePacketsDrawn.Count; index++) drawn.Packets.Add((SpritePacketsDrawn[index].Entry, SpritePacketsDrawn[index].Packet));
        trace(drawn);
    }

    private bool DrawSpritePieces(BattleEffectTask task, uint routine, in GteMatrix frame)
    {
        // 800bab0c..800bab20 / 80025270..80025294: nothing while 800c3664 holds the combatants (the effect tasks only with +b0 bit 8).
        if (Playback.Vm.CombatantsFrozen && (routine == 0x800bab0c || (task.U32(0xb0) & 0x100) != 0)) return false;
        int stored = SpriteEntryOf(task, frame);
        task.Set16(0x2e, stored);
        uint mode = task.U32(0x3c);
        int h = BattleCamera.ScreenDistance, ox = Camera.GeomOffsetX, oy = Camera.GeomOffsetY;
        _piecePackets.Clear();
        int entry;
        if (routine == 0x80025258 && (mode & 0x01000000u) != 0)
        {
            // 80025320..800253b0: camera space, no 8001e148 and no shadow.
            entry = (mode & 0x02000000u) != 0 ? 0xfff : task.S16(0x30);
            if (!BattleCamera.EntryDrawn(entry)) return false;
            RedrawObject(task);
            var matrix = BattleEffectVm.ObjectMatrix(task) with { TX = task.S16(2), TY = task.S16(6), TZ = task.S16(0xa) };
            SpritePieces.Project(task, matrix, h, ox, oy, _piecePackets);
            Link(task, routine, entry, _piecePackets.Count);
            return true;
        }
        entry = routine == 0x80025258 && (mode & 0x20000000u) != 0
            ? (task.Parent ?? throw new InvalidOperationException($"Battle sprite {task.Name} files at its parent's entry (+3c bit 29, 800253d0) and has no parent (+70).")).S16(0x2e)
            : stored;
        if (!BattleCamera.EntryDrawn(entry)) return false;
        // 8001e298: 8001e148 (80022038, the place), 8001e3d8, 8001e9bc.
        RedrawObject(task);
        var sprite = SpritePieces.Place(task, BattleEffectVm.ObjectMatrix(task), frame);
        SpritePieces.Project(task, sprite, h, ox, oy, _piecePackets);
        int parts = _piecePackets.Count;
        if ((mode & 4) != 0) SpritePieces.Shadow(task, frame, h, ox, oy, _piecePackets);
        Link(task, routine, entry, parts);
        return true;
    }

    /// <summary>80022038: with +3c bit 28 the object's matrix +0c is built again (80022090) and the bit cleared.</summary>
    private static void RedrawObject(BattleEffectTask task)
    {
        if ((task.U32(0x3c) & 0x10000000u) == 0) return;
        BattleEffectVm.ObjectRotation(task);
        task.Set32(0x3c, task.U32(0x3c) & ~0x10000000u);
    }

    /// <summary>The packets of <see cref="_piecePackets"/> in link order as screen polygons: the first <paramref name="parts"/>
    /// are the parts (at their entries, <see cref="SpritePieces.Entry"/>), the rest the shadow's (at <paramref name="entry"/>).</summary>
    private void Link(BattleEffectTask task, uint routine, int entry, int parts)
    {
        _piecePictures ??= new SpritePiecePictures(Pictures);
        for (int index = 0; index < _piecePackets.Count; index++)
        {
            var packet = _piecePackets[index];
            int at = index >= parts ? entry : SpritePieces.Entry(task, entry, packet);
            SpritePacketsDrawn.Add((task, routine, at, packet));
            var corners = SpritePiecePictures.Corners(packet); var uv = SpritePiecePictures.Texels(packet);
            _piecePictures.Layers(packet, _pieceLayers);
            // A semi-transparent packet's two layers: the GPU draws the packet once, the opaque texels and the blended ones;
            // the list is drawn last-added first, so the blended layer is added before the opaque one.
            for (int layer = _pieceLayers.Count - 1; layer >= 0; layer--)
            {
                var (texture, colour, blend) = _pieceLayers[layer];
                AddPolygon(at, texture, corners, uv, Corners(colour), blend);
            }
        }
    }

    /// <summary>The engine sprite of an actor whose task draws as pieces stays hidden.</summary>
    private void ScreenDrawn(string actor, bool drawn)
    {
        if (_screenDrawnActors.Contains(actor) == drawn) return;
        var error = Field.SetCharacterScreenDrawn(actor, drawn);
        if (error is not (Error.Ok or Error.DoesNotExist)) throw new InvalidOperationException($"Battle actor {actor}: the engine refused to leave its sprite to the draw pass ({error}).");
        if (drawn) _screenDrawnActors.Add(actor); else _screenDrawnActors.Remove(actor);
    }

    /// <summary>Every combatant's and effect actor's engine sprite is hidden: the sprite objects draw as pieces.</summary>
    private void HideEngineSprites()
    {
        for (int slot = 0; slot < Playback.Sprites.Length; slot++)
            if (Playback.Sprites[slot] != null && Encounter.State[slot].Filled) ScreenDrawn(Encounter.State[slot].ActorId, true);
        foreach (var actor in _effectActors.Values) ScreenDrawn(actor, true);
    }
}
