namespace Xeno;

/// <summary>The save store the File entry's three operations act on.</summary>
public interface IMenuSaveSlots
{
    int Count { get; }
    bool Occupied(int slot);
    /// <summary>Each returns "" on success or the reason it failed.</summary>
    string SaveFromMenu(int slot);
    string Delete(int slot);
    string Copy(int source,int destination);
}
