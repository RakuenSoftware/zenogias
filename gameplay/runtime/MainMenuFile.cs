// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>The File entry's options by cursor (label row 1 of 801ea1ec: glyphs 298, 297, 295; option 0 at the bottom).</summary>
public enum FileOption : byte { Delete,Copy,Save }
public enum FileScreenResult : byte { None,Moved,Chosen,Closed }

/// <summary>
/// The File entry of the field main menu (801d9f98 with mode byte 80059460 = 0). Save is listed only while the fe 99 copy
/// (80059171) is non-zero, and then preselected; otherwise Delete and Copy are listed with Copy preselected. There is no
/// Load. One operation (or Cancel) ends the entry. This state holds the cursor only.
/// </summary>
public sealed class FileScreenState
{
    public bool IsOpen { get; private set; }
    /// <summary>work+0x33a, counted by 801e86c8 from row 0+1 (Save listed) or 9+1 of 801ea1ec.</summary>
    public int Count { get; private set; }
    /// <summary>work+0x338: 2 at 801d9fe8, 1 at 801da020 when the fe 99 copy is clear.</summary>
    public int Cursor { get; private set; }
    public FileOption Option => (FileOption)Cursor;
    public bool Open(MainMenuState menu)
    {
        if(IsOpen || !menu.IsOpen)return false;
        bool save=(menu.RequestMode&0xff)!=0;Count=save?3:2;Cursor=save?2:1;IsOpen=true;return true;
    }
    /// <summary>One input code of the loop at 801da054: 1 and 3 wrap over the listed options, 4 chooses, 5 leaves.</summary>
    public FileScreenResult Press(int code)
    {
        if(!IsOpen)return FileScreenResult.None;
        switch(code)
        {
            case 1:Cursor=Cursor==0?Count-1:Cursor-1;return FileScreenResult.Moved;
            case 3:Cursor=Cursor+1>=Count?0:Cursor+1;return FileScreenResult.Moved;
            // 801da2f8 / 801da330: in the field menu one operation, successful or not, ends the entry, as does Cancel.
            case 4:IsOpen=false;return FileScreenResult.Chosen;
            case 5:IsOpen=false;return FileScreenResult.Closed;
            default:return FileScreenResult.None;
        }
    }
}
