// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>The save record's resume words (+0x231a / +0x231c / +0x2320 / +0x2322).</summary>
    public Xeno.Field.SaveRecordResume Resume { get; } = new();
}
