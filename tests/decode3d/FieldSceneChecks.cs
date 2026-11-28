// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Xeno.Disc;

namespace Xeno.Tests.Decode3d;

/// <summary>Asset-only production scene decoding; no runtime world, script ticks, cards or progression.</summary>
internal static class FieldSceneChecks
{
    public static int Run(string image,IEnumerable<string> requested)
    {
        using var disc=XenoDisc.OpenImage(image);var shared=new FieldSharedResources(disc);
        var specs=requested.ToArray();
        var fields=specs.SequenceEqual(new[]{"all"}) ? Enumerable.Range(0,FieldArchive.FieldCount(disc)).Where(field=>FieldArchive.IsArchive(disc.Field(field))).ToArray() : specs.Select(int.Parse).ToArray();
        if(fields.Length==0)throw new ArgumentException("load requires field numbers or all.");
        int failures=0,models=0,objects=0;
        foreach(int field in fields)
        {
            try
            {
                var data=FieldSceneSource.Load(disc,field,shared);models+=data.Models.Count;objects+=data.Objects.Count;
                Console.WriteLine($"FIELD_SCENE_ASSET_PASS field={field} models={data.Models.Count} objects={data.Objects.Count} layers={data.Walkmesh.Layers.Length} sha256={data.ArchiveSha256}");
            }
            catch(Exception error){failures++;Console.WriteLine($"FIELD_SCENE_ASSET_FAIL field={field} {error.GetType().Name}: {error.Message}");}
        }
        Console.WriteLine($"FIELD_SCENE_ASSETS disc={disc.DiscNumber} fields={fields.Length} failures={failures} models={models} objects={objects} world=false cards=false scripts=false");
        return failures==0?0:1;
    }
}
