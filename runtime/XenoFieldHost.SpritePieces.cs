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
    private const string SpritePieceKey = "field.sprites";
    private readonly List<ScreenPolygon> _spritePolygons = new();
    private readonly List<SpritePiecePacket> _spritePackets = new();
    private bool _spritePiecesShown;
    /// <summary>The packets the pass linked this frame, in link order, with their actor and ordering-table entry (checks).</summary>
    public readonly List<(int Actor, int Entry, SpritePiecePacket Packet)> SpritePacketsDrawn = new();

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
        _spritePolygons.Clear(); SpritePacketsDrawn.Clear();
        if (Interpreter is not { } vm || Drawings == null || Vram == null) { HideSpritePieces(); return; }
        PresentLooks();
        var view = Camera.ViewTaken ? Camera.ViewMatrix(Camera.ViewEye, Camera.ViewTarget) : Camera.ViewMatrix(Camera.EyeDrawn, Camera.TargetDrawn);
        var roll = PsxGte.RotMatrix(Camera.RollX, Camera.RollY, Camera.RollZ);
        int h = Math.Max(1, Camera.Projection), pitch = -2 * ((short)Camera.Pitch / 3);
        int octant = (7 - (((short)Camera.ViewHeading - 0x100) >> 9)) & 7;
        var linked = new List<(int Entry, int Order, int Actor, SpritePiecePacket Packet)>();
        foreach (var (actor, task) in _spriteTasks)
        {
            if ((uint)actor >= (uint)vm.Entities.Length) continue;
            var entity = vm.Entities[actor]; var words = Actor(actor); string id = Id(actor);
            if ((entity.Flags4 & 0x2000) != 0 || !Drawings.IsSprite(actor)) continue;
            bool form = words.Animation is not (0xffde or 0xffdf) && (words.SpriteDrawMode & 3) != 0;
            ScreenDrawn(id, !form);
            if (form || (entity.ObjectFlags & 0x20) != 0 || (entity.Flags4 & 0x2000000) != 0) continue;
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
            void Link(int at)
            {
                if (at > Control.DrawBoundary) return;   // 800758b4: the drawn list starts at slot 800b21d4
                SpritePieces.ApplyLook(task);
                _spritePackets.Clear();
                SpritePieces.Project(task, sprite, h, FieldProjection.OffsetX, FieldProjection.OffsetY, _spritePackets);
                foreach (var packet in _spritePackets) linked.Add((at, linked.Count, actor, packet));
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
            Link(entry);
        }
        // The GPU walks the table from its far end; within an entry the packet linked last is drawn first.
        linked.Sort((a, b) => a.Entry != b.Entry ? b.Entry.CompareTo(a.Entry) : b.Order.CompareTo(a.Order));
        // Within an entry the object pass's models were linked before (drawn after the sprites) and the particles after (drawn
        // before): the pieces stand a quarter entry behind the entry's models.
        float depthPerEntry = 16f * 4096f / (64f * Math.Max(1, Camera.WorldScale));
        foreach (var (entry, _, actor, packet) in linked)
        {
            SpritePacketsDrawn.Add((actor, entry, packet));
            float depth = (Math.Max(entry, 0) + .25f) * depthPerEntry;
            var corners = SpritePiecePictures.Corners(packet); var uv = SpritePiecePictures.Texels(packet);
            (_piecePictures ??= new SpritePiecePictures(Vram)).Layers(packet, _pieceLayers);
            foreach (var (texture, colour, blend) in _pieceLayers) _spritePolygons.Add(new ScreenPolygon(texture, corners, uv, [colour, colour, colour, colour], depth, blend));
        }
        if (_spritePolygons.Count == 0) { HideSpritePieces(); return; }
        var shown = Scene.ShowScreenPolygons(SpritePieceKey, _spritePolygons);
        if (shown != Error.Ok) throw new InvalidOperationException($"The field's sprite pieces could not be drawn: {shown}.");
        _spritePiecesShown = true;
    }

    /// <summary>The actor's engine sprite stays hidden while the pass draws its pieces.</summary>
    private void ScreenDrawn(string id, bool drawn)
    {
        if (_screenDrawnIds.Contains(id) == drawn) return;
        var error = Scene.SetCharacterScreenDrawn(id, drawn);
        if (error is not (Error.Ok or Error.DoesNotExist)) throw new InvalidOperationException($"Field actor {id}: the engine refused to leave its sprite to the draw pass ({error}).");
        if (drawn) _screenDrawnIds.Add(id); else _screenDrawnIds.Remove(id);
    }
    private readonly HashSet<string> _screenDrawnIds = new();

    private void HideSpritePieces()
    {
        if (!_spritePiecesShown) return;
        Scene.HideScreenPolygons(SpritePieceKey); _spritePiecesShown = false;
    }
}
