// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno;

/// <summary>The save store the File entry's three operations act on.</summary>
public interface IMenuSaveSlots
{
    int Count { get; }
    bool Occupied(int slot);
    /// <summary>The slot's memory-card file (the disc path's saves), null when the slot is empty or holds another format.</summary>
    byte[]? CardFile(int slot);
    /// <summary>Each returns "" on success or the reason it failed.</summary>
    string SaveFromMenu(int slot);
    string Delete(int slot);
    string Copy(int source,int destination);
}
