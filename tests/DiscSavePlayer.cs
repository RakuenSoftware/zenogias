// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;

namespace Xeno.Tests;

/// <summary>A test player for the native save prompt at a disc boundary. Returns only normal pad actions;
/// the caller owns input events, frames and captures. Slots are zero-based; null deliberately chooses the first free
/// slot, while an explicit slot permits its reuse. No save, cursor, campaign or interpreter state is written here.</summary>
public sealed class DiscSavePlayer
{
    private readonly int? _saveSlot;
    private readonly int _untilDiscChange;
    private int _frames, _chosen = -1, _submitted = -1, _switchesAtSave = -1;
    public string Description { get; private set; } = "";
    public string Decision { get; private set; } = "";
    public int SavedSlot { get; private set; } = -1;
    public int SavedDiscNumber { get; private set; }
    public bool StopAtBoundary { get; private set; }

    public DiscSavePlayer(int? saveSlot = null, int untilDiscChange = 0)
    {
        if (saveSlot is < 0 or >= TitleLoop.SaveSlots) throw new ArgumentOutOfRangeException(nameof(saveSlot));
        if (untilDiscChange is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(untilDiscChange));
        _saveSlot = saveSlot; _untilDiscChange = untilDiscChange;
    }

    public static bool OwnsInput(TitleLoop loop) => loop.SavePromptOpen || loop.SaveSlotsWriting;

    /// <summary>Call once per input frame, including the frame after the slots close. A terminal prompt is examined
    /// before any confirm pulse; subsequent calls remain neutral. The installed discs switch without a prompt, so the
    /// boundary is the switch that follows this player's own completed save. Loading-slot selection belongs to the caller.</summary>
    public string? Step(TitleLoop loop)
    {
        if (Decision != "" || StopAtBoundary) return null;
        if (_submitted >= 0 && !loop.SaveSlotsOpen)
        {
            var card = loop.CardFile(_submitted);
            if (card == null) return Refuse("The selected save slot closed without a readable card.");
            var record = new byte[XenoMemoryCard.RecordSize];
            try { XenoMemoryCard.Unpack(card, record); }
            catch (System.IO.InvalidDataException error) { return Refuse("The saved card failed its native checksum: " + error.Message); }
            SavedSlot = _submitted;
            SavedDiscNumber = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(XenoMemoryCard.DiscWord)) + 1;
            Description = $"saved slot={SavedSlot + 1} disc={SavedDiscNumber} checksum=valid";
            _submitted = -1; _chosen = -1;
        }
        if (_untilDiscChange > 0 && SavedSlot >= 0 && _submitted < 0 && loop.DiscSwitches > _switchesAtSave)
        {
            if (SavedDiscNumber != _untilDiscChange || loop.DiscNumber != _untilDiscChange)
                return Refuse($"The disc switched to {loop.DiscNumber}, not to this player's saved disc {SavedDiscNumber}.");
            StopAtBoundary = true;
            Description += $" boundary disc={loop.DiscNumber} seamless=1";
            return null;
        }
        if (!OwnsInput(loop)) return null;
        if (_frames++ % 4 != 0) return null;
        if (loop.SavePromptOpen)
        {
            Description = "save question: Yes";
            return "ui_accept"; // The native question and the reconsideration both default to saving.
        }
        if (loop.SaveSlotsWriting)
        {
            if (loop.SaveSlotsMessage != "Save Game") return Refuse("The save dialog reported: " + loop.SaveSlotsMessage);
            if (_chosen < 0)
            {
                _chosen = _saveSlot ?? FirstFree(loop);
                if (_chosen < 0) return Refuse("All save slots are occupied; choose a slot to reuse explicitly.");
                Description = $"save slot={_chosen + 1} policy={(_saveSlot.HasValue ? "explicit" : "first-free")}";
            }
            int selected = loop.SelectedSaveSlot;
            if (selected < 0) return Refuse("The save dialog has no selected slot.");
            if (selected != _chosen) return selected < _chosen ? "ui_down" : "ui_up";
            _submitted = selected; _switchesAtSave = loop.DiscSwitches; // the switch follows the slots closing
            return "ui_accept";
        }
        return null;
    }

    private static int FirstFree(TitleLoop loop)
    {
        for (int slot = 0; slot < TitleLoop.SaveSlots; slot++) if (!loop.Occupied(slot)) return slot;
        return -1;
    }
    private string? Refuse(string message) { Decision = message; return null; }
}
