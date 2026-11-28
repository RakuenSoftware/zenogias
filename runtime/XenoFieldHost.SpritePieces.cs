// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Godot;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The actor draw pass's sprites (80075b44 -> 8001e298) as retail links them: each sprite actor's built parts are
/// projected piece by piece (<see cref="SpritePieces"/>) and drawn as screen polygons at the ordering-table entry the pass
/// files them in, instead of a composited picture. The sprite step (800752c8) first builds the frames the actors' programs
/// chose last frame (80075318 -> 8001d468), then runs the children (8001c964), then this pass (80075340), then the actors'
/// programs (80075360..).
/// </summary>
public sealed partial class XenoFieldHost
{
    private readonly List<SpritePiecePacket> _spritePackets = new();
    /// <summary>The packets the sprite step linked this frame, in link order, with their actor (-1: a kernel child) and
    /// ordering-table entry (checks).</summary>
    public readonly List<(int Actor, int Entry, SpritePiecePacket Packet)> SpritePacketsDrawn = new();
    /// <summary>The kernel children's draws of this frame (8001c9f8 -> 80025258): the task, its entry and packets (checks).</summary>
    public readonly List<(BattleEffectTask Task, int Entry, SpritePiecePacket Packet)> ChildPacketsDrawn = new();

    /// <summary>80075318 -> 8001d468: the frames the actors' objects chose are built (parts, subgroup table, pictures).</summary>
    private void BuildActorFrames()
    {
        foreach (var task in _spriteTasks.Values) SpriteVm.BuildFrame(task);
    }

    private SpritePiecePictures? _piecePictures;
    private readonly List<(ImageTexture Texture, Color Colour, CanvasItemMaterial.BlendModeEnum Blend)> _pieceLayers = new();

    /// <summary>
    /// 80075b44 for the sprite actors (object flags +0x58 bit 0x40, records in actor order): no Gear (+4 bit 0x2000), the
    /// object flag 0x20 and +4 bit 0x2000000 clear and the filing point in front (RTPS FLAG bit 31 clear). The filing point is
    /// the actor's local (0, -2 (h / 3), 0), h the camera pitch 800af9fc, through the view times the actor's model matrix
    /// (80075c70..80075e80; on a stair triangle, material +0x14 bit 0x200000, (0, -80h / 80h, 0) by the stair's direction
    /// against the camera octant 8009a514, 80075ffc..80076080); its OTZ (SZ / 4) shifted by 80050100 (2) less 2 when at least
    /// 2 is the entry (800760f0..80076114). The sprite matrix is the roll 800af9b0 (8007409c) scaled by 3/4 of the actor's
    /// scale +0xf4 / +0xf6 / +0xf8 (5/4 of that again for 16's bound character 7 while 800b2268, 80075efc..80075fe4), placed
    /// by 8001e148 with the view 800afa64. The second byte of +3c is cleared (800761e0), the colour given (80075b08 /
    /// 800760ac, <see cref="PresentLooks"/>; 8001f6b0) and 8001e298 links the parts. Animations ffde / ffdf draw twice:
    /// subgroups 4 hidden (+3d efh) in the first triple at the entry, then subgroup 3 hidden (f7h) in the second triple at
    /// the entry of the local (0, 12ch, 0) (80076118..800761d4). The dd forms (+0x134 bits 5..6) keep the engine drawing.
    /// </summary>
    private void DrawSpritePieces()
    {
        SpritePacketsDrawn.Clear();
        if (Interpreter is not { } vm || Drawings == null || Vram == null) return;
        PresentLooks();
        var view = Camera.ViewTaken ? Camera.ViewMatrix(Camera.ViewEye, Camera.ViewTarget) : Camera.ViewMatrix(Camera.EyeDrawn, Camera.TargetDrawn);
        var roll = PsxGte.RotMatrix(Camera.RollX, Camera.RollY, Camera.RollZ);
        int h = Math.Max(1, Camera.Projection), pitch = -2 * ((short)Camera.Pitch / 3);
        int octant = (7 - (((short)Camera.ViewHeading - 0x100) >> 9)) & 7;
        foreach (var (actor, task) in _spriteTasks)
        {
            if ((uint)actor >= (uint)vm.Entities.Length) continue;
            var entity = vm.Entities[actor]; var words = Actor(actor); string id = Id(actor);
            if ((entity.Flags4 & 0x2000) != 0 || !Drawings.IsSprite(actor)) continue;
            int form = words.Animation is 0xffde or 0xffdf ? 0 : words.SpriteDrawMode & 3;
            ScreenDrawn(id, true);
            if ((entity.ObjectFlags & 0x20) != 0 || (entity.Flags4 & 0x2000000) != 0) continue;
            if (Scene.Actors.TryGetValue(id, out var node) && !node.Visible) continue;
            var whole = PsxGte.CompMatrix(view, FieldProjection.ActorMatrix(words, ActorPosition(actor)));
            var anchor = FieldProjection.Rtps(whole, (0, pitch, 0), h, FieldProjection.OffsetX, FieldProjection.OffsetY);
            if ((anchor.Flag & 0x80000000u) != 0) continue;
            int otz = anchor.Z >> 2;
            if ((words.Material & 0x200000) != 0)
            {
                int turn = (octant - (((words.Material >> 11) - 2) & 7)) & 7;
                if (turn is >= 1 and <= 3 or >= 5 and <= 7) otz = FieldProjection.Rtps(whole, (0, turn < 4 ? -0x80 : 0x80, 0), h, FieldProjection.OffsetX, FieldProjection.OffsetY).Z >> 2;
            }
            int entry = otz >> 2; if (entry >= 2) entry -= 2;
            int scale = words.Character == 7 && PartyGearGraphics ? 5 : 4;
            int Scale(short value) { int s = value * 3 >> 2; return scale == 5 ? s * 5 >> 2 : s; }
            var rotation = PsxGte.ScaleMatrix(roll, Scale(words.ScaleX), Scale(words.ScaleY), Scale(words.ScaleZ));
            var sprite = SpritePieces.Place(task, rotation, view);
            // clip: 0 the whole object (8001e298 -> 8001e3d8), 1 what lies above the lift (8001e2f8 -> 8001ee88), 2 below it
            // (8001e368 -> 8001f1d4).
            void Link(int at, int clip = 0)
            {
                if (at > Control.DrawBoundary) return;   // 800758b4: the drawn list starts at slot 800b21d4
                SpritePieces.ApplyLook(task);
                _spritePackets.Clear();
                if (clip == 0) SpritePieces.Project(task, sprite, h, FieldProjection.OffsetX, FieldProjection.OffsetY, _spritePackets);
                else SpritePieces.ProjectClipped(task, sprite, h, FieldProjection.OffsetX, FieldProjection.OffsetY, words.SpriteLift, clip == 1, _spritePackets);
                int parts = _spritePackets.Count;
                // 8001e298 -> 8001e9bc: the sprite's own shadow with +3c bit 2, at the entry the object was handed.
                if ((task.U32(0x3c) & 4) != 0) SpritePieces.Shadow(task, view, h, FieldProjection.OffsetX, FieldProjection.OffsetY, _spritePackets);
                for (int index = 0; index < _spritePackets.Count; index++)
                {
                    var packet = _spritePackets[index]; int entryOf = index < parts ? SpritePieces.Entry(task, at, packet) : at;
                    SpritePacketsDrawn.Add((actor, entryOf, packet)); LinkPiece(entryOf, packet, SpriteDepth);
                }
            }
            if (words.Animation is 0xffde or 0xffdf)
            {
                // 80076148..80076178: the first layer is filed 16 entries nearer (a1 - 40h).
                Tint(task, words.Colours, 0); task.Set8(0x3d, 0xef); Link(entry - 16);
                int second = FieldProjection.Rtps(whole, (0, 0x12c, 0), h, FieldProjection.OffsetX, FieldProjection.OffsetY).Z >> 2 >> 2;
                Tint(task, words.Colours, 3); task.Set8(0x3d, 0xf7); Link(second);
                continue;
            }
            task.Set8(0x3d, 0);
            if (form == 0) { Link(entry); continue; }
            // 80076234..800762f4, the dd forms: bit 5 the first colour triple (80075b08(+0xfc)) and the part above the lift at
            // the entry of the local (0, 2 (lift - h / 3), 0) (otz >> [80050100], less 2 when at least 2); bit 6 the second
            // triple (80075b08(+0xff)) and the part below the lift at the object's entry.
            if ((form & 1) != 0)
            {
                FormTint(task, words, 0);
                int lifted = FieldProjection.Rtps(whole, (0, (short)((words.SpriteLift - (short)Camera.Pitch / 3) << 1), 0), h, FieldProjection.OffsetX, FieldProjection.OffsetY).Z >> 2 >> 2;
                if (lifted >= 2) lifted -= 2;
                Link(lifted, 1);
            }
            if ((form & 2) != 0) { FormTint(task, words, 3); Link(entry, 2); }
        }
    }

    /// <summary>80075b08: the colour triple at <paramref name="first"/> of +0xfc (80021b98), unless the depth cue draws the
    /// colours (800b218e).</summary>
    private void FormTint(BattleEffectTask task, FieldActor words, int first) { if (Lighting.Fog == 0) Tint(task, words.Colours, first); }

    /// <summary>The actor's engine sprite stays hidden while the pass draws its pieces.</summary>
    private void ScreenDrawn(string id, bool drawn)
    {
        if (_screenDrawnIds.Contains(id) == drawn) return;
        var error = Scene.SetCharacterScreenDrawn(id, drawn);
        if (error is not (Error.Ok or Error.DoesNotExist)) throw new InvalidOperationException($"Field actor {id}: the engine refused to leave its sprite to the draw pass ({error}).");
        if (drawn) _screenDrawnIds.Add(id); else _screenDrawnIds.Remove(id);
    }
    private readonly HashSet<string> _screenDrawnIds = new();

    /// <summary>
    /// 80075320 -> 8001c9f8: the kernel draw list before the actors' pass, newest object first: each child whose drawing type
    /// draws through 80025258 (types 0, 5, 6, 0eh; table 8004fd40) and has no routine of its own. +2e = RotTransPers' otz of
    /// the place through the view 8004fbb8 (80024ff4 copied the field's 800afa64 at 80075310) shifted by [80050100] (2) plus
    /// the bias +30, 0 with FLAG bit 15 (the field's DQA / DQB); a camera-space child (+3c bit 24) links its parts through its
    /// object matrix translated to its place at fffh (+3c bit 25) or its bias; any other at its parent's +2e (+3c bit 29) or
    /// its own, through 8001e298: 8001e148 (outside a battle no 80022038: the object matrix its program start built), 8001e3d8,
    /// and with +3c bit 2 8001e9bc. Only entries 1..fffh are linked (and none past the drawn list's start 800b21d4).
    /// </summary>
    private void DrawChildPieces()
    {
        ChildPacketsDrawn.Clear();
        if (_spriteVm is not { } vm || vm.Tasks.Count == 0 || Vram == null) return;
        var view = Camera.ViewTaken ? Camera.ViewMatrix(Camera.ViewEye, Camera.ViewTarget) : Camera.ViewMatrix(Camera.EyeDrawn, Camera.TargetDrawn);
        int h = Math.Max(1, Camera.Projection), ox = FieldProjection.OffsetX, oy = FieldProjection.OffsetY;
        _childOrder.Clear(); _childOrder.AddRange(vm.Tasks); _childOrder.Sort(static (a, b) => b.Serial.CompareTo(a.Serial));
        foreach (var task in _childOrder)
        {
            if (task.Released || task.ModuleDrawing != null || task.DrawRoutine != 0 || !SpriteDrawingType((int)((task.U32(0x40) >> 13) & 0xf))) continue;
            if ((task.U32(0xb0) & 0x100) != 0) Report($"child-b0-{task.Name}", $"child_hold task={task.Name} reason=\"80025270: +b0 bit 8 makes the draw read 800c3664, a battle variable the field does not keep\"");
            var at = FieldProjection.Rtps(view, (task.S16(2), task.S16(6), task.S16(0xa)), h, ox, oy, _gteDepthCue);
            int stored = (at.Flag & 0x8000) != 0 ? 0 : (short)(((at.Z >> 2) >> 2) + task.S16(0x30));
            task.Set16(0x2e, stored);
            uint mode = task.U32(0x3c);
            _spritePackets.Clear();
            int entry, parts;
            if ((mode & 0x01000000u) != 0)
            {
                entry = (mode & 0x02000000u) != 0 ? 0xfff : task.S16(0x30);
                if (!ChildEntryDrawn(entry)) continue;
                var matrix = BattleEffectVm.ObjectMatrix(task) with { TX = task.S16(2), TY = task.S16(6), TZ = task.S16(0xa) };
                SpritePieces.Project(task, matrix, h, ox, oy, _spritePackets); parts = _spritePackets.Count;
            }
            else
            {
                entry = (mode & 0x20000000u) != 0 ? (task.Parent ?? throw new InvalidOperationException($"Field sprite child {task.Name} files at its parent's entry (+3c bit 29, 800253d0) and has no parent (+70).")).S16(0x2e) : stored;
                if (!ChildEntryDrawn(entry)) continue;
                var sprite = SpritePieces.Place(task, BattleEffectVm.ObjectMatrix(task), view);
                SpritePieces.Project(task, sprite, h, ox, oy, _spritePackets); parts = _spritePackets.Count;
                if ((mode & 4) != 0) SpritePieces.Shadow(task, view, h, ox, oy, _spritePackets);
            }
            for (int index = 0; index < _spritePackets.Count; index++)
            {
                var packet = _spritePackets[index]; int entryOf = index < parts ? SpritePieces.Entry(task, entry, packet) : entry;
                ChildPacketsDrawn.Add((task, entryOf, packet)); LinkPiece(entryOf, packet, SpriteDepth);
            }
        }
    }
    private readonly List<BattleEffectTask> _childOrder = new();
    private bool ChildEntryDrawn(int entry) => unchecked((uint)(entry - 1)) < 0xfffu && entry <= Control.DrawBoundary;

    /// <summary>Drawing types whose kernel draw routine is 80025258 (table 8004fd40: types 0, 5, 6 and 0eh).</summary>
    public static bool SpriteDrawingType(int type) => type is 0 or 5 or 6 or 0xe;

    /// <summary>The depth (in entries) the sprite and child packets stand at within their entry: behind the entry's models
    /// (linked before them by the object pass), in front of its particles (linked after them).</summary>
    private const float SpriteDepth = .25f, ParticleDepth = .5f;

    /// <summary>The sprite step's linked packets in link order: (entry, depth within the entry, packet).</summary>
    private readonly List<(int Entry, float Depth, SpritePiecePacket Packet)> _linkedPieces = new();
    private void LinkPiece(int entry, in SpritePiecePacket packet, float depth) => _linkedPieces.Add((entry, depth, packet));

    private const string LinkedKey = "field.sprites";
    private readonly List<ScreenPolygon> _linkedPolygons = new();
    private readonly List<int> _linkedOrder = new();
    private bool _linkedShown;

    /// <summary>
    /// The sprite step's packets (the kernel children, then the actors' sprites) and the particle pass's (linked after them)
    /// as one list of screen polygons in the order the GPU draws them: the table from its far end, and within an entry the
    /// packet linked last first, so an entry's particles, then its actors' sprites, then its children, each run in reverse
    /// link order. One list keeps that order wherever polygons of different passes overlap.
    /// </summary>
    private void ShowLinkedPieces(IReadOnlyList<(int Entry, ScreenPolygon Polygon)> particles)
    {
        _linkedPolygons.Clear(); _linkedOrder.Clear();
        int count = _linkedPieces.Count + particles.Count;
        for (int index = 0; index < count; index++) _linkedOrder.Add(index);
        int EntryOf(int index) => index < _linkedPieces.Count ? _linkedPieces[index].Entry : particles[index - _linkedPieces.Count].Entry;
        _linkedOrder.Sort((a, b) => EntryOf(a) != EntryOf(b) ? EntryOf(b).CompareTo(EntryOf(a)) : b.CompareTo(a));
        float depthPerEntry = 16f * 4096f / (64f * Math.Max(1, Camera.WorldScale));
        foreach (int index in _linkedOrder)
        {
            if (index >= _linkedPieces.Count) { _linkedPolygons.Add(particles[index - _linkedPieces.Count].Polygon); continue; }
            var (entry, within, packet) = _linkedPieces[index];
            float depth = (Math.Max(entry, 0) + within) * depthPerEntry;
            var corners = SpritePiecePictures.Corners(packet); var uv = SpritePiecePictures.Texels(packet);
            (_piecePictures ??= new SpritePiecePictures(Vram!)).Layers(packet, _pieceLayers);
            foreach (var (texture, colour, blend) in _pieceLayers) _linkedPolygons.Add(new ScreenPolygon(texture, corners, uv, [colour, colour, colour, colour], depth, blend));
        }
        if (_linkedPolygons.Count == 0) { HideLinkedPieces(); return; }
        var shown = Scene.ShowScreenPolygons(LinkedKey, _linkedPolygons);
        if (shown != Error.Ok) throw new InvalidOperationException($"The field's sprites and particles could not be drawn: {shown}.");
        _linkedShown = true;
    }

    private void HideLinkedPieces()
    {
        if (!_linkedShown) return;
        Scene.HideScreenPolygons(LinkedKey); _linkedShown = false;
    }
}
