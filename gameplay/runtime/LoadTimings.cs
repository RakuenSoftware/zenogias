// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Xeno;

/// <summary>
/// Analysis only (<c>--load-timings</c>): wall time of the pieces of a scene build (field, battle), summed per piece over
/// the build and printed as one <c>XENO_LOAD_TIMINGS</c> line when the build ends. Pieces may be timed from worker threads.
/// Off by default: a disabled <see cref="Measure"/> costs one branch.
/// </summary>
public static class LoadTimings
{
    public static bool Enabled = Array.IndexOf(Environment.GetCommandLineArgs(), "--load-timings") >= 0;
    public static Action<string> Log = Console.WriteLine;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (long Ticks, int Count)> Pieces = new();
    private static readonly List<string> Order = new();

    public readonly struct Scope : IDisposable
    {
        private readonly string? _name; private readonly long _start;
        internal Scope(string name) { _name = name; _start = Stopwatch.GetTimestamp(); }
        public void Dispose() { if (_name != null) Add(_name, Stopwatch.GetTimestamp() - _start); }
    }

    /// <summary>Times the piece <paramref name="name"/> until the scope ends.</summary>
    public static Scope Measure(string name) => Enabled ? new Scope(name) : default;

    /// <summary>Records <paramref name="ticks"/> (Stopwatch ticks) as the piece <paramref name="name"/>.</summary>
    public static void Record(string name, long ticks) { if (Enabled) Add(name, ticks); }

    [ThreadStatic] private static long _lap;
    /// <summary>Starts this thread's laps (<see cref="Lap"/>).</summary>
    public static void Start() { if (Enabled) _lap = Stopwatch.GetTimestamp(); }
    /// <summary>The time since this thread's last lap (or <see cref="Start"/>) is the piece <paramref name="name"/>.</summary>
    public static void Lap(string name) { if (!Enabled) return; long now = Stopwatch.GetTimestamp(); Add(name, now - _lap); _lap = now; }

    private static void Add(string name, long ticks)
    {
        lock (Gate)
        {
            if (!Pieces.TryGetValue(name, out var sum)) { Order.Add(name); sum = default; }
            Pieces[name] = (sum.Ticks + ticks, sum.Count + 1);
        }
    }

    /// <summary>Prints the pieces timed since the last report under <paramref name="label"/> and starts over.</summary>
    public static void Report(string label)
    {
        if (!Enabled) return;
        lock (Gate)
        {
            var line = new System.Text.StringBuilder($"XENO_LOAD_TIMINGS {label}");
            foreach (string name in Order) { var (ticks, count) = Pieces[name]; line.Append($" {name}={ticks * 1000.0 / Stopwatch.Frequency:F1}{(count > 1 ? "x" + count : "")}"); }
            Log(line.ToString());
            Pieces.Clear(); Order.Clear();
        }
    }
}
