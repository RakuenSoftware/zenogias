// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Field;

/// <summary>
/// The view half of the entrance placement 8009fa54 (after it places the actor at the row's x and z on its walk layer):
/// the row's camera byte sets the camera heading (8009fad4..8009fb24) and its facing byte the actor's facing
/// (8009fb28..8009fb78). A byte equal to the table's first byte (0xff, the marker 8009fa70 reads) takes its sector from a
/// variable instead (800a3018: 8 for the camera, 6 for the facing; the record step keeps the camera and facing sectors
/// there).
/// </summary>
public static class FieldEntranceView
{
    /// <summary>((b + 4) &amp; 7) &lt;&lt; 9: 800af9e6 and 800afa0c, and &lt;&lt; 16 more in 800af9f0.</summary>
    public static int Heading(byte camera, Func<int, int> variable) => (((camera == 0xff ? variable(8) : camera) + 4) & 7) << 9;

    /// <summary>(((b - 2) &amp; 7) &lt;&lt; 9) | 0x8000: script entity +0x104, +0x106 and +0x108.</summary>
    public static ushort Facing(byte facing, Func<int, int> variable) => (ushort)(((((facing == 0xff ? variable(6) : facing) - 2) & 7) << 9) | 0x8000);
}
