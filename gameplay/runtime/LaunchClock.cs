// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Runtime.CompilerServices;

namespace Xeno;

/// <summary>
/// When the game's first C# code ran: the module initializer runs as soon as Godot's .NET host first touches this
/// assembly (before any autoload is built). Godot draws the boot splash - the first frame the player sees - before it
/// starts .NET at all, so the time from the process's start to <see cref="FirstCode"/> bounds the first Wol frame from
/// above. Recording it costs one clock read; the boot validator compares it with the process's start time.
/// </summary>
public static class LaunchClock
{
    public static DateTime FirstCode { get; private set; }

#pragma warning disable CA2255 // a module initializer is the earliest point the game's own code can observe
    [ModuleInitializer]
    internal static void Started() => FirstCode = DateTime.Now;
#pragma warning restore CA2255

    /// <summary>Milliseconds from the process's start to <paramref name="moment"/>.</summary>
    public static double SinceProcessStart(DateTime moment) => (moment - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds;
}
