using System;
using Godot;

namespace Xeno;

/// <summary>
/// The File entry: its option list (<see cref="FileScreenState"/>) and the save slots the chosen operation works on. The
/// original's memory-card screens are replaced by a list of the native slots; one operation returns to the main menu.
/// </summary>
public partial class MainMenu
{
    /// <summary>The slots the File entry works on; the title loop supplies its native save store.</summary>
    public IMenuSaveSlots? SaveSlots { get; set; }
    public FileScreenState? FileScreen => _file;
    /// <summary>The operation whose slot is being chosen; Copy chooses a source and then a destination.</summary>
    public FileOption? FileOperation { get; private set; }
    public int SlotCursor { get; private set; }
    public int CopySource { get; private set; } = -1;
    private FileScreenState? _file;
    private Label[] _fileOptions=[];
    private Label[] _slots=[];
    private static readonly string[] FileLabels=["Delete","Copy","Save"];

    private bool OpenFile()
    {
        var screen=new FileScreenState();if(!screen.Open(State))return false;
        _file=screen;FileOperation=null;BuildFile();RefreshFile("");return true;
    }
    private void BuildFile()
    {
        // The option choice is drawn by the retail composer (DrawFile); the slot choice keeps the list of native slots.
        var screen=_file!;var layout=Frame(Catalog!.Labels[(int)MainMenuEntry.File],retail:FileOperation==null);
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",48);layout.AddChild(columns);
        var slots=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,SizeFlagsStretchRatio=2};columns.AddChild(slots);
        _slots=new Label[SaveSlots?.Count??0];
        for(int slot=0;slot<_slots.Length;slot++){_slots[slot]=new Label();slots.AddChild(_slots[slot]);}
        var options=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(options);
        // Option 0 (Delete) is drawn at the bottom.
        _fileOptions=new Label[screen.Count];
        for(int option=screen.Count-1;option>=0;option--){_fileOptions[option]=new Label {CustomMinimumSize=new Vector2(0,30)};options.AddChild(_fileOptions[option]);}
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Up/Down: choose   Confirm: select   Cancel: back",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private void RefreshFile(string status)
    {
        var screen=_file!;
        for(int option=0;option<_fileOptions.Length;option++)
        {
            bool cursor=FileOperation==null && screen.Cursor==option,chosen=FileOperation==(FileOption)option;
            _fileOptions[option].Text=(cursor?"> ":chosen?"* ":"  ")+FileLabels[option];_fileOptions[option].Modulate=cursor||chosen?new Color(1,.9f,.35f):Colors.White;
        }
        for(int slot=0;slot<_slots.Length;slot++)
        {
            bool cursor=FileOperation!=null && SlotCursor==slot;
            _slots[slot].Text=$"{(cursor?"> ":CopySource==slot?"* ":"  ")}Slot {slot+1:00}  {(SaveSlots!.Occupied(slot)?"Saved game":"Empty")}";
            _slots[slot].Modulate=cursor?new Color(1,.9f,.35f):FileOperation==null?new Color(1,1,1,.5f):Colors.White;
        }
        _status.Text=status!=""?status:FileOperation switch
        {
            FileOption.Save=>"Save to which slot?",FileOption.Delete=>"Delete which save?",
            FileOption.Copy=>CopySource<0?"Copy which save?":"Copy to which slot?",_=>""
        };
        DrawFile();
    }
    private void LeaveFile(string status)
    {
        _file=null;FileOperation=null;CopySource=-1;Build();Refresh(status);
    }
    private MainMenuResult PressFile(string input)
    {
        var screen=_file!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown File input: "+input) };
        if(FileOperation is not { } operation)
        {
            var result=screen.Press(code);
            if(result==FileScreenResult.Closed){LeaveFile("");return MainMenuResult.Moved;}
            if(result==FileScreenResult.Chosen){FileOperation=screen.Option;SlotCursor=0;CopySource=-1;BuildFile();}
            RefreshFile("");return MainMenuResult.Moved;
        }
        var slots=SaveSlots!;
        switch(code)
        {
            case 1:SlotCursor=SlotCursor+1<slots.Count?SlotCursor+1:0;break;
            case 3:SlotCursor=SlotCursor==0?slots.Count-1:SlotCursor-1;break;
            // Cancel ends the operation, which ends the entry as in the original (801da32c).
            case 5:LeaveFile("");return MainMenuResult.Moved;
            case 4:
                if(operation==FileOption.Copy && CopySource<0)
                {
                    if(!slots.Occupied(SlotCursor)){RefreshFile("This save slot is empty.");return MainMenuResult.Moved;}
                    CopySource=SlotCursor;break;
                }
                string error=operation switch
                {
                    FileOption.Save=>slots.SaveFromMenu(SlotCursor),
                    FileOption.Delete=>slots.Delete(SlotCursor),
                    _=>slots.Copy(CopySource,SlotCursor)
                };
                LeaveFile(error!=""?error:operation switch { FileOption.Save=>"Saved.",FileOption.Delete=>"Deleted.",_=>"Copied." });
                return MainMenuResult.Moved;
        }
        RefreshFile("");return MainMenuResult.Moved;
    }
}
