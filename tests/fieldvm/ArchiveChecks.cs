// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Disc;

namespace Xeno.Tests.FieldVm;

/// <summary>Every field archive of both discs splits into its nine sections; each section unpacks within its allocation size.</summary>
internal static class ArchiveChecks
{
    public static int Run(string[] images)
    {
        int failures = 0;
        foreach (string image in images)
        {
            using var disc = XenoDisc.OpenImage(image);
            int count = FieldArchive.FieldCount(disc), fields = 0, empty = 0, sections = 0;
            long bytes = 0;
            for (int index = 0; index < count; index++)
            {
                var raw = disc.Field(index);
                if (!FieldArchive.IsArchive(raw)) { empty++; continue; }
                try
                {
                    var archive = FieldArchive.Load(disc, index);
                    for (int section = 0; section < FieldArchive.SectionCount; section++)
                    {
                        var data = archive.Get((FieldArchive.Section)section);
                        if (data.Length > archive.AllocationSize(section) + 0x10) throw new Exception($"section {(FieldArchive.Section)section} unpacks to {data.Length} > allocation {archive.AllocationSize(section)}+0x10");
                        bytes += data.Length; sections++;
                    }
                    FieldArchive.Members(archive.Models); FieldArchive.Members(archive.Images); FieldArchive.Members(archive.SpritePages);
                    foreach (var item in archive.Objects()) _ = item.Model;
                    fields++;
                }
                catch (Exception error) { failures++; Console.WriteLine($"FAIL {disc.Identifier} field {index}: {error.Message}"); }
            }
            Console.WriteLine($"{disc.Identifier}: {fields} field archives split ({sections} sections, {bytes} unpacked bytes), {empty} non-archive slots of {count}.");
        }
        return failures == 0 ? 0 : 1;
    }
}
