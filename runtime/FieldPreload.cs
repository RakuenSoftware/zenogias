// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Threading.Tasks;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// The next field's disc data decoded ahead on a worker thread. Retail reads the new field while the old picture is held
/// (800a5c40); the port starts decoding its archive as soon as the destination is known (<see cref="FieldSceneSource.Load"/>,
/// plain data, no Godot object), so the field's build on the main thread finds it ready. The scene document and its
/// pictures (<see cref="FieldDiscDocument.Build"/>: Godot containers and textures) are made on the main thread when the
/// field takes the data. Nothing of the running game is read: the result depends on the disc and the field number alone,
/// so it is the same whenever it is made.
/// </summary>
public static class FieldPreload
{
    /// <summary>A field's decoded data and the scene document and pictures built from it.</summary>
    public sealed record Prepared(FieldSceneData Data, Godot.Collections.Dictionary Document, Godot.Collections.Dictionary Textures);
    private static readonly object Gate = new();
    /// <summary>The pure decode (worker or main thread).</summary>
    private static FieldSceneData Decode(XenoDisc disc, int field)
    {
        using var timing = LoadTimings.Measure("preload_source");
        return FieldSceneSource.Load(disc, field, FieldSharedResources.For(disc));
    }
    /// <summary>The scene document and textures (main thread only).</summary>
    private static Prepared Make(FieldSceneData data)
    {
        using var timing = LoadTimings.Measure("preload_document");
        var (document, textures) = FieldDiscDocument.Build(data);
        return new(data, document, textures);
    }
    private static (XenoDisc Disc, int Field, Task<FieldSceneData> Work, long Started)? _pending;

    /// <summary>Starts decoding field <paramref name="field"/> of <paramref name="disc"/> unless it is already under way.</summary>
    public static void Begin(XenoDisc disc, int field)
    {
        lock (Gate)
        {
            if (_pending is { } pending && pending.Disc == disc && pending.Field == field) return;
            _pending = (disc, field, Task.Run(() => Decode(disc, field)), System.Diagnostics.Stopwatch.GetTimestamp());
        }
    }

    /// <summary>The decoded field and its document: the prepared one when it matches (waiting for the rest of its decode), else decoded now.
    /// A failed decode throws here as it would have in place.</summary>
    public static Prepared Take(XenoDisc disc, int field)
    {
        Task<FieldSceneData>? work = null;
        lock (Gate)
        {
            if (_pending is { } pending && pending.Disc == disc && pending.Field == field) { work = pending.Work; LoadTimings.Record("preload_lead", System.Diagnostics.Stopwatch.GetTimestamp() - pending.Started); }
            _pending = null;
        }
        if (work == null) { LoadTimings.Lap("preload_miss"); return Make(Decode(disc, field)); }
        LoadTimings.Lap(work.IsCompleted ? "preload_ready" : "preload_wait");
        return Make(work.GetAwaiter().GetResult());
    }
}
