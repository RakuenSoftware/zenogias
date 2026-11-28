// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno;

/// <summary>A map task another task walks to and reports at (800941c4 toward its +0x28 / +0x30, then 80097770 message 4): the
/// Yggdrasil (task 7) for a re-board, or a slot's own Gear task (4..6) for the walk to the Gears (player task phases
/// 0x10..0x12, 8008ae44..8008af58).</summary>
public interface IWorldMapTaskTarget
{
    int X { get; }
    int Z { get; }
    /// <summary>80097770: false while a message is pending.</summary>
    bool Send(int message);
}

public sealed partial class WorldMapShip : IWorldMapTaskTarget { }
