using System;
using System.Text.Json;

namespace Xeno.Field;

/// <summary>
/// The save record's resume words ([8005a39c] = 8006d634): where a loaded game, New Game and the field mode's start
/// (80078044..80078084: 8004f34c = +0x231a, variable 2 = +0x2320, the camera from +0x231c &gt;&gt; 9) enter the field.
/// 800a30fc writes them from the running field every frame unless the record is frozen (800b02c8, see
/// <see cref="FieldControl.RecordFrozen"/>): +0x231a = 8004f34c, +0x2322 = 8004f324 (the field's music),
/// +0x2320 = variable 2, +0x231c = variable 8 &lt;&lt; 9 (the camera octant). The load screen's result rewrites them
/// (80079f0c..80079f1c New Game: field 4, entry 0; 80079f88..80079f90 a loaded save: +0x2320 = variable 0x54 below
/// field 0x400) and fe 56 writes the entry (80093968).
/// </summary>
public sealed class SaveRecordResume
{
    /// <summary>+0x231a: the field (with its 0x4000 / 0x8000 graphics flags).</summary>
    public int Field = -1;
    /// <summary>+0x231c: the camera octant &lt;&lt; 9.</summary>
    public int Camera;
    /// <summary>+0x2320: the entry.</summary>
    public int Entry = -1;
    /// <summary>+0x2322: the field's music (8004f324).</summary>
    public int Music;
    /// <summary>+0x231e: the world-map entry point 56 names (operand 3); 800a30fc does not write it.</summary>
    public int Position;

    /// <summary>800a30fc's resume words from the running field (800a31e8 calls it every frame unless 800b02c8 froze the
    /// record): +0x231a = 8004f34c, +0x2322 = 8004f324, +0x2320 = variable 2, +0x231c = variable 8 &lt;&lt; 9. (Its variable
    /// writes - 0x44, 0x46, 6, 8, 0x24, 0x3c and 800a30b4's 0x3e..0x42 - are not made here.)</summary>
    public void Store(FieldInterpreter vm)
    {
        var host = vm.Host;
        Field = host.Control.Field & 0xffff; Music = host.Sound.RequestedMusic & 0xffff;
        Entry = vm.Get(2) & 0xffff; Camera = (vm.Get(8) << 9) & 0xffff;
    }

    /// <summary>8007954c reasons 0 and 2 (800795b4..800795c8, 80079644..80079658): +0x2320 = variable 2 (+0x1932) and
    /// +0x2322 = the field's music (8004f324), whatever 800b02c8 says.</summary>
    public void StoreLeaving(int variable2, int music)
    {
        Entry = variable2 & 0xffff; Music = music & 0xffff;
    }

    public void WriteSave(Utf8JsonWriter writer)
    {
        writer.WriteStartObject(); writer.WriteNumber("field", Field); writer.WriteNumber("camera", Camera); writer.WriteNumber("entry", Entry); writer.WriteNumber("music", Music); writer.WriteNumber("position", Position); writer.WriteEndObject();
    }

    public void ReadSave(JsonElement source)
    {
        Field = source.GetProperty("field").GetInt32(); Camera = source.GetProperty("camera").GetInt32();
        Entry = source.GetProperty("entry").GetInt32(); Music = source.GetProperty("music").GetInt32();
        Position = source.TryGetProperty("position", out var position) ? position.GetInt32() : 0;   // saves before +0x231e was kept
        if (Field is < -1 or > 0xffff || Entry is < -1 or > 0xffff || (uint)Camera > 0xffff || Music is < -1 or > 0xffff) throw new ArgumentException("A save has invalid resume words.");
    }
}
