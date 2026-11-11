using System;
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>Runs retail_projection_cases.py (80073750, 80072150, 80072254, 8007f814 in the sandbox) through PsxGte,
/// FieldCamera.ViewMatrix, FieldProjection.ActorMatrix and FieldProjection.ActorPoint.</summary>
internal static class ProjectionCases
{
    public static int Run(string path, string disc1)
    {
        PsxGte gte;
        using (var disc = Xeno.Disc.XenoDisc.OpenImage(disc1)) gte = PsxGte.FromExecutable(disc.Executable());
        using var document = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
        int cases = 0, failed = 0;
        static int[] Ints(JsonElement e) => e.EnumerateArray().Select(v => v.GetInt32()).ToArray();
        static Fixed3 F(int[] v) => new(v[0], v[1], v[2]);
        static int[] M(GteMatrix m) => [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.TX, m.TY, m.TZ];
        foreach (var item in document.RootElement.EnumerateArray())
        {
            cases++;
            int[] roll = Ints(item.GetProperty("roll")), world = Ints(item.GetProperty("world")), offset = Ints(item.GetProperty("offset")), angles = Ints(item.GetProperty("angles")), scales = Ints(item.GetProperty("scales"));
            var camera = new FieldCamera { Up = F(Ints(item.GetProperty("up"))), RollX = (short)roll[0], RollY = (short)roll[1], RollZ = (short)roll[2],
                WorldAngleX = (short)world[0], WorldAngleY = (short)world[1], WorldAngleZ = (short)world[2], WorldOffsetX = (short)offset[0], WorldOffsetY = (short)offset[1], WorldOffsetZ = (short)offset[2],
                WorldScale = item.GetProperty("scale").GetInt32() };
            Fixed3 eye = F(Ints(item.GetProperty("eye"))), target = F(Ints(item.GetProperty("target")));
            string? error = null;
            var look = gte.LookAt(eye, target, camera.Up);
            if (!M(look).SequenceEqual(Ints(item.GetProperty("look")))) error = $"look-at retail [{string.Join(",", Ints(item.GetProperty("look")))}], runtime [{string.Join(",", M(look))}]";
            var view = camera.ViewMatrix(gte, eye, target);
            if (error == null && !M(view).SequenceEqual(Ints(item.GetProperty("view")))) error = $"view retail [{string.Join(",", Ints(item.GetProperty("view")))}], runtime [{string.Join(",", M(view))}]";
            var actor = new FieldActor { RotationX = (ushort)angles[0], RotationY = (ushort)angles[1], RotationZ = (ushort)angles[2] };
            int[] position = Ints(item.GetProperty("position"));
            var model = FieldProjection.ActorMatrix(gte, actor, new Fixed3(position[0] << 16, position[1] << 16, position[2] << 16), scales[0], scales[1], scales[2]);
            if (error == null && !M(model).SequenceEqual(Ints(item.GetProperty("model")))) error = $"model retail [{string.Join(",", Ints(item.GetProperty("model")))}], runtime [{string.Join(",", M(model))}]";
            var point = FieldProjection.ActorPoint(view, model, item.GetProperty("lift").GetInt32(), item.GetProperty("h").GetInt32());
            var wanted = Ints(item.GetProperty("point"));
            if (error == null && (point.X, point.Y) != (wanted[0], wanted[1])) error = $"screen point retail ({wanted[0]}, {wanted[1]}), runtime {point}";
            if (error != null && failed++ < 10) Console.WriteLine($"case {cases - 1}: {error}");
        }
        Console.WriteLine($"retail projection cases: {cases - failed} match, {failed} differ");
        return failed == 0 ? 0 : 1;
    }
}
