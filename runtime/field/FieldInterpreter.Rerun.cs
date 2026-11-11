namespace Xeno.Field;

public sealed partial class FieldInterpreter
{
    /// <summary>
    /// 800a2488, run when the main menu closes (8007a3ec): 800adb8c is set (<see cref="FieldPictures.ScriptRerun"/>: da sets
    /// up no strips, fe 96 starts nothing) while 800a22ac(3) runs actor 0's entry 3 again: actor 0's script record is saved
    /// (800a2300), its eight slots reset (800a2364), its PC set to entry 3 (800a3090) and the script run synchronously
    /// (800a1ec8(0xffff) with 800afd1c and 800adb1c clear, as at field start); then the record is put back (800a242c), so
    /// only what the script changed elsewhere stays. 800adb8c is cleared afterwards (800a24b0). 800ace24 (the party's
    /// riding flags, 8006be2c) follows in retail and belongs to the party owner.
    /// </summary>
    public void Rerun()
    {
        var pictures = Host.Pictures;
        int actor = Actor;
        Select(0);
        var saved = new FieldScriptEntity(); saved.CopyFrom(Entity);
        pictures.ScriptRerun = true;
        try
        {
            foreach (var slot in Entity.Slots) slot.Reset();
            Entity.Pc = (ushort)Script.Entry(0, 3);
            SlotEnded = false; Started = false;   // 800a23e4
            Run(Unlimited);
        }
        finally
        {
            Started = true;                         // 800a2424
            pictures.ScriptRerun = false;
            Entities[0].CopyFrom(saved);
            Select(actor);
        }
    }
}
