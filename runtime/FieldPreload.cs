using System;
using System.Threading.Tasks;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// The next field's disc data decoded ahead on a worker thread. Retail reads the new field while the old picture is held
/// (800a5c40); the port starts decoding its archive as soon as the destination is known (<see cref="FieldSceneSource.Load"/>)
/// and builds the scene document and its pictures from it (<see cref="FieldDiscDocument.Build"/>: containers and textures,
/// which Godot allows off the main thread, as its threaded resource loading does; no node, no scene), so the field's build
/// on the main thread finds them ready. Nothing of the running game is read: the result depends on the disc and the field
/// number alone, so it is the same whenever it is made.
/// </summary>
public static class FieldPreload
{
    /// <summary>A field's decoded data and the scene document and pictures built from it.</summary>
    public sealed record Prepared(FieldSceneData Data, Godot.Collections.Dictionary Document, Godot.Collections.Dictionary Textures);
    private static readonly object Gate = new();
    private static Prepared Make(XenoDisc disc, int field)
    {
        var timing = LoadTimings.Measure("preload_source");
        var data = FieldSceneSource.Load(disc, field, FieldSharedResources.For(disc));
        timing.Dispose(); timing = LoadTimings.Measure("preload_document");
        var (document, textures) = FieldDiscDocument.Build(data);
        timing.Dispose();
        return new(data, document, textures);
    }
    private static (XenoDisc Disc, int Field, Task<Prepared> Work, long Started)? _pending;

    /// <summary>Starts decoding field <paramref name="field"/> of <paramref name="disc"/> unless it is already under way.</summary>
    public static void Begin(XenoDisc disc, int field)
    {
        lock (Gate)
        {
            if (_pending is { } pending && pending.Disc == disc && pending.Field == field) return;
            _pending = (disc, field, Task.Run(() => Make(disc, field)), System.Diagnostics.Stopwatch.GetTimestamp());
        }
    }

    /// <summary>The decoded field and its document: the prepared one when it matches (waiting for the rest of its decode), else decoded now.
    /// A failed decode throws here as it would have in place.</summary>
    public static Prepared Take(XenoDisc disc, int field)
    {
        Task<Prepared>? work = null;
        lock (Gate)
        {
            if (_pending is { } pending && pending.Disc == disc && pending.Field == field) { work = pending.Work; LoadTimings.Record("preload_lead", System.Diagnostics.Stopwatch.GetTimestamp() - pending.Started); }
            _pending = null;
        }
        if (work == null) { LoadTimings.Lap("preload_miss"); return Make(disc, field); }
        LoadTimings.Lap(work.IsCompleted ? "preload_ready" : "preload_wait");
        return work.GetAwaiter().GetResult();
    }
}
