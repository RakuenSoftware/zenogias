// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Disc;

namespace Xeno.Field;

/// <summary>
/// 80083288: an actor that is a model surface (+4 bit 0x80) is stood on by its model's own polygons. The controlled actor's
/// step (80084158) asks it for the highest point of the model under the point its velocity reaches.
/// </summary>
public sealed partial class FieldInterpreter
{
    /// <summary>The model block each actor's drawn object shows (field entity +0 -> +4): block 0 of the archive model its object
    /// row names (80071474..8007149c: model section + offset + 0x10); null for a sprite object (object flags 0x40, 80071444)
    /// or an actor past the object table. <see cref="ForArchive"/> sets it.</summary>
    public Func<int, FieldModelBlock?> ObjectModel { get; set; } = static _ => null;

    /// <summary>800b2184 / 800b2186 / 800b2188: the angles of the turn every model takes (800afc30 = RotMatrix of them, rebuilt
    /// after each actor frame at 800739e8; fe 6f writes them, not ported: 0 on field entry).</summary>
    public short ObjectTurnX, ObjectTurnY, ObjectTurnZ;

    /// <summary>
    /// 80083288(actor, block, x, z, &amp;top, &amp;normal): every polygon of the actor's model block (the mesh records at block
    /// +0x10, +6 of them; a record's type bit 3 makes its primitives quads, every primitive takes 8 index bytes) is turned
    /// into the field by the model's matrix and its vertices taken by RotTrans (8004a54c, IR saturated to s16). A triangle
    /// holds the point when NormalClip (8004a70c) of each edge with the packed point (x &lt;&lt; 16) + z and of the triangle
    /// itself is not negative; a quad when each of its four edges (0-1, 1-3, 3-2, 2-0) and its corners 0, 1, 2 are, its height then taken on (0, 1, 2)
    /// when NormalClip(1, 2, point) is not negative, else on (1, 3, 2). 8007b07c gives the height there and the plane normal;
    /// the lowest height (y down: the highest point) is the top. The normal handed back is the last holding polygon's.
    /// The matrix (80083324..80083554): with a turn axis (script entity +0x12c bits 0..1) 800afaa4 times (the model matrix
    /// field entity +0xc turned by +0x70 about that axis, 80049bdc); else 800afaa4 times 800afc30 (RotMatrix 800b2184) times,
    /// for a linked actor (+0x75), that actor's whole matrix (field entity +0x2c), times the model matrix.
    /// 800afaa4 = RotMatrix of the field's world angles 800afa54 without translation (80072150 at 800721b4).
    /// </summary>
    /// <param name="recordScratch">Native collision publishes its scratch-pad effect; diagnostic geometry inspection
    /// passes false so observing a surface cannot alter the value inherited by a later module.</param>
    public bool ModelSurface(int index, int x, int z, out int top, out (int X, int Y, int Z) normal, bool recordScratch = true)
    {
        var block = ObjectModel(index) ?? throw Error($"actor {index} is a model surface (+4 bit 0x80) but its object has no model block (a sprite object or past the object table): 80083288 would read field entity +0 -> +4");
        var camera = Host.Camera;
        var world = PsxGte.RotMatrix(camera.WorldAngleX, camera.WorldAngleY, camera.WorldAngleZ);
        var entity = Entities[index]; var actor = Host.Actor(index); var local = ModelMatrix(index);
        GteMatrix matrix;
        int axis = (int)(entity.Flags12C & 3);
        if (axis != 0)
        {
            short angle = (short)actor.Tilt;
            var turn = PsxGte.RotMatrix(axis == 1 ? angle : (short)0, axis == 2 ? angle : (short)0, axis == 3 ? angle : (short)0);
            matrix = PsxGte.CompMatrix(world, PsxGte.MulMatrix(local, turn) with { TX = local.TX, TY = local.TY, TZ = local.TZ });
        }
        else
        {
            var basis = PsxGte.CompMatrix(world, PsxGte.RotMatrix(ObjectTurnX, ObjectTurnY, ObjectTurnZ));
            if (actor.Linked != 0xff) basis = PsxGte.CompMatrix(basis, WholeMatrix(actor.Linked, 0));
            matrix = PsxGte.CompMatrix(basis, local);
        }
        int point = WalkmeshLayer.Pack(x, z);
        var corners = new short[12]; int lowest = 0x7fffffff; normal = default; bool written = false;
        foreach (var primitive in block.Primitives)
        {
            bool quad = (primitive.MeshType & 8) != 0;
            for (int corner = 0; corner < (quad ? 4 : 3); corner++)
            {
                int vertex = primitive.Index(corner);
                var v = PsxGte.RotTransShort(matrix, block.Vertices[vertex * 3], block.Vertices[vertex * 3 + 1], block.Vertices[vertex * 3 + 2]);
                corners[corner * 3] = v.X; corners[corner * 3 + 1] = v.Y; corners[corner * 3 + 2] = v.Z;
            }
            written = true;
            int Packed(int corner) => WalkmeshLayer.Pack(corners[corner * 3], corners[corner * 3 + 2]);
            int p0 = Packed(0), p1 = Packed(1), p2 = Packed(2);
            int a, b, c;
            if (quad)
            {
                int p3 = Packed(3);
                if (Xeno.Battling.BattlingMath.NormalClip(p0, p1, point) < 0 || Xeno.Battling.BattlingMath.NormalClip(p1, p3, point) < 0 || Xeno.Battling.BattlingMath.NormalClip(p3, p2, point) < 0 || Xeno.Battling.BattlingMath.NormalClip(p2, p0, point) < 0
                    || Xeno.Battling.BattlingMath.NormalClip(p0, p1, p2) < 0) continue;   // 80083860: the quad's own winding too
                (a, b, c) = Xeno.Battling.BattlingMath.NormalClip(p1, p2, point) >= 0 ? (0, 1, 2) : (1, 3, 2);
            }
            else
            {
                if (Xeno.Battling.BattlingMath.NormalClip(p0, p1, point) < 0 || Xeno.Battling.BattlingMath.NormalClip(p1, p2, point) < 0 || Xeno.Battling.BattlingMath.NormalClip(p2, p0, point) < 0 || Xeno.Battling.BattlingMath.NormalClip(p0, p1, p2) < 0) continue;
                (a, b, c) = (0, 1, 2);
            }
            normal = WalkmeshLayer.PlaneNormal(corners, a, b, c);
            int height = WalkmeshLayer.PlaneHeight(corners, a, b, c, x, z);
            if (height < lowest) lowest = height;
        }
        // 8004a564: the last primitive's corner 2 left its IR3 word at 1f8000a8, so 1f8000aa holds its sign.
        if (written && recordScratch) Host.SurfaceScratch(corners[8] < 0 ? -1 : 0);
        top = lowest;
        return lowest != 0x7fffffff;
    }

    /// <summary>Field entity +0xc: the actor's model matrix (80072254: RotMatrix of its rotation, ScaleMatrix by the script
    /// entity's scales; translation its whole position).</summary>
    private GteMatrix ModelMatrix(int index)
    {
        var actor = Host.Actor(index);
        return FieldProjection.ActorMatrix(actor, Host.ActorPosition(index), actor.ScaleX, actor.ScaleY, actor.ScaleZ);
    }

    /// <summary>Field entity +0x2c: the draw pass's whole matrix of an actor (80074a88 copies +0xc; a linked actor's is the
    /// linked actor's whole matrix times its own, 80074d20).</summary>
    public GteMatrix ActorWholeMatrix(int index) => WholeMatrix(index, 0);
    private GteMatrix WholeMatrix(int index, int depth)
    {
        if ((uint)index >= (uint)Entities.Length) throw Error($"80083288: a model surface is linked (+0x75) to actor {index}, not one of the field's {Entities.Length}");
        if (depth > Entities.Length) throw Error($"80083288: the links (+0x75) from actor {index} form a loop");
        var linked = Host.Actor(index).Linked;
        return linked == 0xff ? ModelMatrix(index) : PsxGte.CompMatrix(WholeMatrix(linked, depth + 1), ModelMatrix(index));
    }
}
