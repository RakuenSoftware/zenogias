using Godot;
using System;
using System.IO;

namespace Xeno;

/// <summary>
/// The native save slots the main menu's File entry works on. The original reaches the two memory cards (Delete 801cd2ac,
/// Copy 801cc6d8, Save 801cbd90); this conversion keeps one store of fifteen slots, the one Continue and the save points use.
/// </summary>
public partial class TitleLoop : IMenuSaveSlots
{
    public const int SaveSlots=15;
    int IMenuSaveSlots.Count => SaveSlots;
    /// <summary>A slot's file: on the disc path the memory-card file (port 1's "bu00:" device is the save folder), on the
    /// converted reference its JSON payload.</summary>
    private string SlotPath(int slot) => ProjectSettings.GlobalizePath(SaveRoot.PathJoin(DiscFields?XenoMemoryCard.FileName(slot)[5..]:$"slot-{slot+1:00}.json"));
    public bool Occupied(int slot) => slot is >=0 and <SaveSlots && System.IO.File.Exists(SlotPath(slot));
    public byte[]? CardFile(int slot)
    {
        if (!DiscFields || !Occupied(slot)) return null;
        try { var file=System.IO.File.ReadAllBytes(SlotPath(slot)); return file.Length==XenoMemoryCard.FileSize ? file : null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>File / Save (801cbd90): only offered while the field's fe 99 word is set.</summary>
    public string SaveFromMenu(int slot)
    {
        if (slot is <0 or >=SaveSlots) return "Invalid save slot.";
        if (!MainMenu.IsOpen || (MainMenu.State.RequestMode&0xff)==0) return "Saving here is not allowed.";
        return WriteCampaignSave(slot);
    }
    public string Delete(int slot)
    {
        if (!Occupied(slot)) return "This save slot is empty.";
        try { System.IO.File.Delete(SlotPath(slot)); return ""; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return "Could not delete the save: "+error.Message; }
    }
    public string Copy(int source,int destination)
    {
        if (!Occupied(source)) return "This save slot is empty.";
        if (destination is <0 or >=SaveSlots || destination==source) return "Choose another slot.";
        try { System.IO.File.Copy(SlotPath(source),SlotPath(destination),true); return ""; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return "Could not copy the save: "+error.Message; }
    }
}
