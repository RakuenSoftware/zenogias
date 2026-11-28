// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;

namespace Xeno;

/// <summary>
/// The File entry: its option list (<see cref="FileScreenState"/>) and the save slots the chosen operation works on. On the
/// disc path Save goes through the retail block choice and its windows (<see cref="FileSaveChoice"/>); Copy and Delete still
/// list the native slots. One operation returns to the main menu.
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

    /// <summary>File / Save past its option on the disc path (<see cref="FileSaveChoice"/>, drawn by the retail routines): the
    /// cards' files as File's scan found them (slot order) and each file's slot.</summary>
    public FileSaveChoice? SaveChoice => _save;
    private FileSaveChoice? _save;
    private byte[][] _saveFiles=[];
    private int[] _saveSlots=[];

    private bool OpenFile()
    {
        var screen=new FileScreenState();if(!screen.Open(State))return false;
        _file=screen;FileOperation=null;_save=null;BuildFile();RefreshFile("");return true;
    }
    /// <summary>801cbd90 on the port's card: the block choice over the store's files (taken once, as the scan 801d9c84 lists
    /// them at File's start), drawn by the menu program's routines.</summary>
    private bool OpenSave()
    {
        if(!DrawsRetail || SaveSlots is not { } slots)return false;
        var files=new System.Collections.Generic.List<byte[]>();var owners=new System.Collections.Generic.List<int>();
        for(int slot=0;slot<slots.Count;slot++)if(slots.CardFile(slot) is { } card){files.Add(card);owners.Add(slot);}
        var save=Xeno.Menu.MenuFileView.SaveChoice(files.Count);if(!save.Open())return false;
        _save=save;_saveFiles=[.. files];_saveSlots=[.. owners];return true;
    }
    /// <summary>A Yes: the chosen block's file is rewritten in its slot; a free block takes the first free slot (801cb9e8:
    /// the first unused name digit).</summary>
    private string WriteChosen()
    {
        var slots=SaveSlots!;int file=_save!.ChosenFile,slot=-1;
        if(file!=FileSaveChoice.Free)slot=_saveSlots[file];
        else for(int s=0;s<slots.Count && slot<0;s++)if(!slots.Occupied(s))slot=s;
        if(slot<0)return "The memory card is full.";
        return slots.SaveFromMenu(slot);
    }
    /// <summary>One frame of the save's screens: the highlight steps every frame, a message's window opens (801d2f4c) and
    /// "Finished" closes by itself.</summary>
    private void FileFrame()
    {
        if(_save==null)return;
        _save.Frame();
        if(_save.Stage==FileSaveStage.Finished && _save.Press(8)==FileSaveResult.Closed){LeaveFile("Saved.");return;}
        DrawFile();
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
        _file=null;FileOperation=null;CopySource=-1;_save=null;Build();Refresh(status);
    }
    private MainMenuResult PressFile(string input)
    {
        var screen=_file!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown File input: "+input) };
        if(FileOperation is not { } operation)
        {
            var result=screen.Press(code);
            if(result==FileScreenResult.Closed){BeginClose();LeaveFile("");return MainMenuResult.Moved;}
            if(result==FileScreenResult.Chosen)
            {
                FileOperation=screen.Option;SlotCursor=0;CopySource=-1;
                if(FileOperation==FileOption.Save && OpenSave()){DrawFile();return MainMenuResult.Moved;}
                BuildFile();
            }
            RefreshFile("");return MainMenuResult.Moved;
        }
        if(_save is { } save)
        {
            var step=save.Press(code);
            if(step==FileSaveResult.Write)
            {
                string error=WriteChosen();
                // The port's save code has written the card; the write's frames (FileSaveChoice.Frame) then show as retail's.
                if(error!=""){LeaveFile(error);return MainMenuResult.Moved;}
            }
            if(save.Stage==FileSaveStage.Done){LeaveFile(step==FileSaveResult.Closed?"Saved.":"");return MainMenuResult.Moved;}
            DrawFile();return MainMenuResult.Moved;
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
