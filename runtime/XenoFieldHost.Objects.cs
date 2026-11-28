// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Godot;
using Wol.Engine.World;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The object pass's matrix choice (800748e8, 80074f3c..80074f94) for a model object whose object flags (+0x58) have low
/// bits 1 or 2. Its translation is the view's (800afa64 with the object turn 800afc30, applied to the place), but its
/// rotation is not the view's times its own:
/// - 1: Roll (800af9b0, RotMatrix of 800af9d0) x 800afa84 x its rotation (8004920c, then 80049bdc), where 800afa84 is the
///   look-at (80073750) from (0, eye.y - target.y, -xz distance) to the origin of the drawn eye and target (80074208..
///   8007441c: the view's pitch alone, no heading, no world turn) scaled by the world scale at the pass's start (800749c4);
/// - 2: Roll x its rotation scaled by the world scale (8007409c, 80049dcc, 80049bdc): it faces the screen.
/// The scene draws every object through its own view, so such an object's world rotation is the view's inverse times that
/// rotation: it turns with the camera's heading (case 1) or with the whole camera (case 2). Set every frame after the view.
/// </summary>
public sealed partial class XenoFieldHost
{
    private void ObjectPassTurns()
    {
        if (SceneData is not { } data || Interpreter is not { } vm) return;
        GteMatrix? view = null, pitch = null, roll = null;
        for (int actor = 0; actor < data.Archive.ObjectsCount; actor++)
        {
            var row = data.Archive.Object(actor);
            if (row.Sprite) continue;
            // +0x58: the script entity's object flags, the archive row's for an object no script actor runs (as the draw test).
            int mode = (actor < vm.Entities.Length ? vm.Entities[actor].ObjectFlags : row.Flags) & 3;
            if (mode is not (1 or 2) || !Scene.Actors.TryGetValue(Id(actor), out var node)) continue;
            view ??= Camera.ViewTaken ? Camera.ViewMatrix(Camera.ViewEye, Camera.ViewTarget) : Camera.ViewMatrix(Camera.EyeDrawn, Camera.TargetDrawn);
            roll ??= PsxGte.RotMatrix(Camera.RollX, Camera.RollY, Camera.RollZ);
            var words = Actor(actor); int scale = Camera.WorldScale;
            var own = FieldProjection.ActorMatrix(words, default, words.ScaleX, words.ScaleY, words.ScaleZ);
            GteMatrix drawn;
            if (mode == 1)
            {
                pitch ??= PitchView();
                drawn = PsxGte.MulMatrix(roll.Value, PsxGte.MulMatrix(PsxGte.ScaleMatrix(pitch.Value, scale, scale, scale), own));
            }
            else drawn = PsxGte.MulMatrix(roll.Value, PsxGte.ScaleMatrix(own, scale, scale, scale));
            node.Basis = SceneBasis(Multiply(Inverse(view.Value), Rotation(drawn)));
        }
    }

    /// <summary>Linked objects' model views with the local transform they had before the link.</summary>
    private readonly Dictionary<int, (Node3D View, Transform3D Local)> _linkedObjects = new();

    /// <summary>
    /// A model object linked to another actor (script entity +0x75, f9; 0xff none) and drawn on no rig record (+0x128 0xffff)
    /// takes the object pass's whole matrix 80074c74..80074d24: field entity +0x2c = the linked actor's +0x2c times its own
    /// model matrix +0xc (8004931c), so its place and turn are taken in the linked actor's frame
    /// (<see cref="FieldInterpreter.ActorWholeMatrix"/>), whether or not the linked actor is drawn. The actor's node keeps its
    /// own place (the script's words read back from it); its model view is placed at that whole matrix every frame, and goes
    /// back to its own local transform when the link is cleared.
    /// </summary>
    private void ObjectPassLinks()
    {
        if (SceneData is not { } data || Interpreter is not { } vm) return;
        for (int actor = 0; actor < data.Archive.ObjectsCount && actor < vm.Entities.Length; actor++)
        {
            var row = data.Archive.Object(actor); var words = Actor(actor);
            bool linked = !row.Sprite && words.Linked != 0xff && words.RigRecord == 0xffff;
            if (!linked)
            {
                if (_linkedObjects.Remove(actor, out var was) && GodotObject.IsInstanceValid(was.View)) was.View.Transform = was.Local;
                continue;
            }
            if (!Scene.Actors.TryGetValue(Id(actor), out var node) || FirstModelView(node) is not { } view) continue;
            if (!_linkedObjects.ContainsKey(actor)) _linkedObjects[actor] = (view, view.Transform);
            var whole = vm.ActorWholeMatrix(actor);
            var scene = new Transform3D(SceneBasis(Rotation(whole)), new Vector3(whole.TX / 64f, -whole.TY / 64f, whole.TZ / 64f));
            view.Transform = node.Transform.AffineInverse() * scene * new Transform3D(Basis.Identity, _linkedObjects[actor].Local.Origin);
        }
        static Node3D? FirstModelView(Node3D node) { foreach (var child in node.GetChildren()) if (child is ModelInstance model) return model; return null; }
    }

    private readonly Dictionary<int, (Wol.Engine.World.ModelOrder Order, Vector2? Layer)> _objectOrders = new();

    /// <summary>
    /// The object pass links every primitive of a drawn model into the ordering table 800c426c + 0xcc (80075140..80075194,
    /// 8002c700 with the object's draw column +0x12), and the GPU draws the table far entry first. The column (80073e38)
    /// chooses the entry: columns 0, 1 and 4 file a primitive by its average depth (AVSZ3 / AVSZ4 with ZSF3 0x155 / ZSF4 0x100,
    /// set by 80048bf4..80048c04, e.g. 8002ef0c), shifted by 80050100 (2: 8002f0a0..8002f0a4); columns 2 and 5 by its
    /// farthest corner (max SZ1..SZ3 shifted by 80050100 + 2: 8002e600..8002e62c, 8002f278..8002f2a8); column 3 by its nearest
    /// (8002ea6c..8002ea98). The column is 4 / 5 (flags 0x10) while the depth cue 800b218e is set, else 1 for flags &amp; 0xc,
    /// 3 for 0x4000, 2 for 0x10, 0 otherwise. The scene places each primitive at its entry's depth (FieldScene's ordering
    /// table): SZ is the view depth in GTE units, 64 x the world scale / 1000h per scene unit, and an entry is 16 SZ deep. A
    /// primitive the GTE flags as an error (a corner behind the eye, too far aside or projected past the screen limits) is
    /// not drawn.
    /// </summary>
    private void ObjectPassOrders()
    {
        if (SceneData is not { } data || Interpreter is not { } vm) return;
        float perUnit = 64f * Math.Max(1, Camera.WorldScale) / 4096f;
        // RTPT / RTPS set FLAG bit 31 (the draws skip the primitive: bltz FLAG, 8002f024) when a corner's SZ leaves 0..ffffh
        // (bit 18), IR1 / IR2 leave -8000h..7fffh (bits 24, 23) or SX / SY leave -400h..3ffh (bits 14, 13); the screen offset
        // is (160, 112) of the 320 x 224 frame, so SX -400h..3ffh is x / w -7.4 .. 5.39 and SY is y / w (up) -8.13 .. 10.14.
        // Every model record draw skips a primitive whose NCLIP (MAC0 of its first three corners) is not positive (blez,
        // e.g. 8002e1a4..8002e1ac, 8002f070..8002f078): back faces are not drawn.
        var screen = new Rect2(new Vector2((-0x400 - 160) / 160f, (112 - 0x3ff) / 112f), new Vector2((0x3ff + 0x400) / 160f, (0x3ff + 0x400) / 112f));
        // Every model routine (e.g. 8002e5a4..8002e5dc) then draws a primitive only if some corner's packed SXY is below
        // 800500fc (y < its high half) and some corner's SX (as an unsigned halfword) is below 800500f8; the field sets them
        // to 140h and (f0h - 1) << 16 (80072118 -> 8002dff0): x 0..13fh, y 0..eeh. A big primitive whose corners all lie
        // above or below the screen is not drawn even where it covers it (an outer wall just in front of the eye).
        var touch = new Rect2(new Vector2(-1, -1), new Vector2(0x140 / 160f, 0xef / 112f));
        // 80075878..800758b4: the drawn list starts at slot 800b21d4 of each table (AddPrims of entries 800b21d4..0): a primitive
        // filed past it is never drawn.
        var table = new Wol.Engine.World.OrderingTable(perUnit, 0x155 / 4096f, 0x100 / 4096f, 1 / 4f, 4, 16f / perUnit, screen, 0x7fff, CullBackFaces: true, LastEntry: Math.Max(0, Control.DrawBoundary), Touch: touch);
        if (Scene.OrderingTable != table && Scene.SetOrderingTable(table) != Error.Ok) throw new InvalidOperationException("The field's ordering table was refused.");
        // The field draws into VRAM's 15-bit frame buffer (the oracle's frame is those words, 5 bits a channel shown as v << 3):
        // a written colour keeps its top 5 bits a channel (e.g. a texel modulated to 11 shows 8).
        if (Scene.ColourDepth != 5 && Scene.SetColourDepth(5) != Error.Ok) throw new InvalidOperationException("The field's frame buffer depth was refused.");
        bool cued = Lighting.Fog != 0;
        for (int actor = 0; actor < data.Archive.ObjectsCount; actor++)
        {
            var row = data.Archive.Object(actor);
            if (row.Sprite) continue;
            int flags = actor < vm.Entities.Length ? vm.Entities[actor].ObjectFlags : row.Flags;
            int column = cued ? ((flags & 0x10) != 0 ? 5 : 4) : (flags & 0xc) != 0 ? 1 : (flags & 0x4000) != 0 ? 3 : (flags & 0x10) != 0 ? 2 : 0;
            var order = column switch { 2 or 5 => Wol.Engine.World.ModelOrder.Farthest, 3 => Wol.Engine.World.ModelOrder.Nearest, _ => Wol.Engine.World.ModelOrder.Average };
            // Flags 0x8000: the second table 800c426c + 0x40d0 (80075168..80075190). AddPrims (80043b84) puts the second table's entries 800b21d4..0 at the head of the first's slot 800b21d4: all of them
            // are drawn before that slot's own primitives, so the scene stands them past it, one entry apart in their own order
            // (entry b at 800b21d4 + 1 + b), behind every drawn entry of the first table.
            Vector2? layer = (flags & 0x8000) != 0 ? new Vector2(Control.DrawBoundary + 1, 1) : null;
            if (_objectOrders.TryGetValue(actor, out var known) && known == (order, layer)) continue;
            var result = Scene.SetModelOrder(Id(actor), order, layer);
            // An object without a model view (no model, or none drawn yet) or whose model has no primitives keeps none.
            if (result is not (Error.Ok or Error.DoesNotExist or Error.Unavailable)) throw new InvalidOperationException($"Object {actor}: the ordering rule was refused ({result}).");
            if (result == Error.Ok) _objectOrders[actor] = (order, layer);
        }
    }

    private readonly Dictionary<int, ModelScreenBound?> _objectBounds = new();

    /// <summary>
    /// The object pass's screen test 800aaa74 (800750cc): each drawn model object's centre (descriptor +0x18, s16 x3) goes
    /// through its whole matrix (RotTrans 8004a6dc), and the corners (-r, -r, 0) and (r, r, 0) of r = descriptor +0x20 around
    /// it, along the view axes (800b00e8's rotation is the identity, its translation that point), are projected (RTPS
    /// 8004a64c); the object is drawn only while the first corner's SY &lt; 224 + 800c3a60 and SX &lt; 320 + 800c3a5c and the
    /// second's SY &gt; -800c3a60 and SX &gt; -800c3a5c (800aab64..800aabac), else the pass skips it (800750d4..800750e4) unless
    /// it is a map object (index past the actor count 800adbfc) while 800b21d2 bit 0x80 is set (80074dd0..80074de8). The column
    /// setup 800aa9dc makes the centre and r from the block header's least and greatest corner (+0x20, +0x28): centre = least
    /// + half the extent per axis, r = 2 x the largest extent + 1 stored as s16 (an extent of 4000h or more leaves r
    /// negative: the corners trade places and the object is drawn only while that square lies within the screen, e.g. field
    /// 61's object 18, extent 16800, r -31935). The scene makes the test each drawn frame on the model's
    /// place (FieldScene.SetModelScreenBound): r in view units is r / (64 x world scale / 1000h), the projection's division
    /// saturates below SZ = H / 2 (8004a64c's RTPS, H / SZ at most 1ffffh / 10000h).
    /// </summary>
    private void ObjectPassBounds()
    {
        if (SceneData is not { } data || Interpreter is not { } vm) return;
        float perUnit = 64f * Math.Max(1, Camera.WorldScale) / 4096f;
        var margin = new Vector2(Control.ScreenMarginX / 160f, Control.ScreenMarginY / 112f);
        float nearest = Math.Max(1, Camera.Projection) / 2f / perUnit;
        for (int actor = 0; actor < data.Archive.ObjectsCount; actor++)
        {
            var row = data.Archive.Object(actor);
            if (row.Sprite || (uint)row.Model >= (uint)data.SourceModels.Length || data.SourceModels[row.Model].Blocks.Length == 0) continue;
            ModelScreenBound? bound = null;
            if (actor < vm.Entities.Length || (Control.TurnFlags & 0x80) == 0)
            {
                var block = data.SourceModels[row.Model].Blocks[0];
                int dx = block.BoundMax.X - block.BoundMin.X, dy = block.BoundMax.Y - block.BoundMin.Y, dz = block.BoundMax.Z - block.BoundMin.Z;
                int extent = Math.Max(Math.Max(dx, dy), dz);
                short cx = (short)(block.BoundMin.X + dx / 2), cy = (short)(block.BoundMin.Y + dy / 2), cz = (short)(block.BoundMin.Z + dz / 2), r = (short)(2 * extent + 1);
                bound = new ModelScreenBound(new Vector3(cx / 64f, -cy / 64f, cz / 64f), r / perUnit, margin, nearest);
            }
            if (_objectBounds.TryGetValue(actor, out var known) && known == bound) continue;
            var result = Scene.SetModelScreenBound(Id(actor), bound);
            if (result is not (Error.Ok or Error.DoesNotExist)) throw new InvalidOperationException($"Object {actor}: the screen bound was refused ({result}).");
            if (result == Error.Ok) _objectBounds[actor] = bound;
        }
    }

    /// <summary>800afa84 before the pass scales it (80074208..8007441c): the look-at (80073750, up 800af8a0) from
    /// (0, eye.y - target.y, -(80099a4c(eye.x - target.x, eye.z - target.z) &lt;&lt; 16)) to (0, 0, 0), the drawn eye and target
    /// (16.16; the distance from their integer parts).</summary>
    private GteMatrix PitchView()
    {
        int dx = (Camera.EyeDrawn.X - Camera.TargetDrawn.X) >> 16, dz = (Camera.EyeDrawn.Z - Camera.TargetDrawn.Z) >> 16;
        int distance = Xeno.Battling.BattlingMath.SquareRoot0(unchecked((short)dx * (short)dx + (short)dz * (short)dz));
        return PsxGte.LookAt(new Fixed3(0, unchecked(Camera.EyeDrawn.Y - Camera.TargetDrawn.Y), unchecked(-distance << 16)), new Fixed3(0, 0, 0), Camera.Up);
    }

    private static double[,] Rotation(in GteMatrix m)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r[i, j] = m[i, j] / 4096.0;
        return r;
    }

    private static double[,] Multiply(double[,] a, double[,] b)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) r[i, j] += a[i, k] * b[k, j];
        return r;
    }

    private static double[,] Inverse(in GteMatrix m)
    {
        var a = Rotation(m);
        double det = a[0, 0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) - a[0, 1] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0]) + a[0, 2] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]);
        if (Math.Abs(det) < 1e-12) throw new InvalidOperationException("The field view matrix (800afa64) has no inverse.");
        var r = new double[3, 3];
        r[0, 0] = (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) / det; r[0, 1] = (a[0, 2] * a[2, 1] - a[0, 1] * a[2, 2]) / det; r[0, 2] = (a[0, 1] * a[1, 2] - a[0, 2] * a[1, 1]) / det;
        r[1, 0] = (a[1, 2] * a[2, 0] - a[1, 0] * a[2, 2]) / det; r[1, 1] = (a[0, 0] * a[2, 2] - a[0, 2] * a[2, 0]) / det; r[1, 2] = (a[0, 2] * a[1, 0] - a[0, 0] * a[1, 2]) / det;
        r[2, 0] = (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]) / det; r[2, 1] = (a[0, 1] * a[2, 0] - a[0, 0] * a[2, 1]) / det; r[2, 2] = (a[0, 0] * a[1, 1] - a[0, 1] * a[1, 0]) / det;
        return r;
    }

    /// <summary>A field-axes matrix (y down) as the scene's basis (y up): diag(1, -1, 1) M diag(1, -1, 1); columns are the axes.</summary>
    private static Basis SceneBasis(double[,] m)
    {
        double S(int i) => i == 1 ? -1 : 1;
        Vector3 Column(int j) => new((float)(S(0) * m[0, j] * S(j)), (float)(S(1) * m[1, j] * S(j)), (float)(S(2) * m[2, j] * S(j)));
        return new Basis(Column(0), Column(1), Column(2));
    }
}
