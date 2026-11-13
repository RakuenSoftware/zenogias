using System;
using System.Collections.Generic;
using Godot;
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
