// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using Xeno.Disc;

namespace Xeno.Tests.Decode3d;

/// <summary>Where Gouraud mesh records (2/3/6/7/0xa/0xb/0xe/0xf) occur, against each field's view-setup lights.</summary>
internal static class LightSurvey
{
    public static int Run(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        int withLights = 0, without = 0; long primitivesLit = 0, primitivesDark = 0;
        foreach (int field in Enumerable.Range(0, 730))
        {
            if (FieldArchive.Classify(disc.Field(field)) != FieldArchive.SlotKind.Archive) continue;
            var archive = FieldArchive.Load(disc, field); var view = FieldViewSetup.Read(archive.View);
            var models = FieldModelDecoder.DecodeSet(archive.Models);
            // Count only models some non-sprite object draws.
            var drawn = archive.Objects().Where(o => !o.Sprite && o.Model < models.Length).Select(o => (int)o.Model).ToHashSet();
            long count = drawn.Sum(m => (long)models[m].Blocks.Sum(b => b.Primitives.Count(p => (p.MeshType & 2) != 0 && p.MeshType < 0x10)));
            if (count == 0) continue;
            bool lights = view.Lights.Any(l => l.Red + l.Green + l.Blue != 0);
            if (lights) { withLights++; primitivesLit += count; } else { without++; primitivesDark += count; }
            Console.WriteLine($"  field {field}: {count} Gouraud primitives, lights {(lights ? "set" : "zero")}, ambient {view.AmbientRed},{view.AmbientGreen},{view.AmbientBlue}");
        }
        Console.WriteLine($"DECODE3D_GOURAUD fields_with_lights={withLights} ({primitivesLit} primitives) fields_without={without} ({primitivesDark} primitives)");
        return 0;
    }
}
