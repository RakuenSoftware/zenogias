using System;

namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>
    /// The save record this campaign came from (0x2358 bytes at 8006d634: New Game's kernel image 16/1, or a loaded card's
    /// record). Only bytes no typed owner holds are taken from it when the campaign is written back
    /// (<see cref="XenoSaveRecord.Write"/>); every typed field is written over it.
    /// </summary>
    public byte[]? RecordCarried;
}

