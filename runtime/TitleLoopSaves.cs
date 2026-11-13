using Godot;
using System;

namespace Xeno;

/// <summary>The save slots (memory-card files, <see cref="XenoMemoryCard"/>) and the menu program's save prompt, owned by the game thread.</summary>
public partial class TitleLoop
{
    public string SaveRoot="user://saves";
    private AcceptDialog? _saveDialog;
    private ItemList? _saveSlots;
    private bool _saveTreeWasPaused;
    private bool _saveSlotsWriting;
    public bool SaveSlotsOpen => _saveDialog != null;
    public bool SaveSlotsWriting => _saveDialog != null && _saveSlotsWriting;
    public int SelectedSaveSlot => _saveSlots?.GetSelectedItems() is { Length: 1 } selected ? selected[0] : -1;
    public string SaveSlotsMessage => _saveDialog?.Title ?? "";

    public void OpenSaveSlots(bool writing)
    {
        if (_saveDialog!=null) return;
        if (writing && _discMenuOwner==null) throw new InvalidOperationException("Saving requires the field's save prompt (menu request 6).");
        _saveSlotsWriting=writing;
        _saveTreeWasPaused=GetTree().Paused; Paused=true; GetTree().Paused=true;
        _saveDialog=new AcceptDialog { Title=writing?"Save Game":"Continue",ProcessMode=ProcessModeEnum.Always,MinSize=new Vector2I(420,420) };
        AddChild(_saveDialog); _saveDialog.GetOkButton().Text=writing?"Save":"Load";
        _saveSlots=new ItemList { CustomMinimumSize=new Vector2(380,330) }; _saveDialog.AddChild(_saveSlots);
        for (int slot=0;slot<15;slot++)
        {
            _saveSlots.AddItem($"Slot {slot+1:00} — "+(Occupied(slot)?"Saved game":"Empty"));
        }
        _saveSlots.Select(0);
        _saveSlots.ItemActivated+=_=> { if (_saveDialog!=null) _saveDialog.GetOkButton().EmitSignal(Button.SignalName.Pressed); };
        _saveDialog.Canceled+=CloseSaveSlots;
        _saveDialog.Confirmed+=()=>
        {
            if (_saveSlots==null || _saveDialog==null) return;
            int[] selected=_saveSlots.GetSelectedItems(); if (selected.Length!=1) return;
            string error=writing?SaveGame(selected[0]):LoadGame(selected[0]);
            if (error!="") { _saveDialog.Title=error; _saveDialog.PopupCentered(); return; }
            CloseSaveSlots();
        };
        _saveDialog.PopupCentered(); _saveSlots.GrabFocus();
    }
    private AcceptDialog? _savePrompt;
    private SavePromptStep _savePromptStep;

    /// <summary>The disc field's menu request 6: the same two questions; a save opens the slots, whose close (or a
    /// declined save) ends the module (<paramref name="closed"/>).</summary>
    private void OpenDiscSavePrompt(SavePromptPlan plan,Action closed)
    {
        if (_savePrompt!=null || _saveDialog!=null) throw new InvalidOperationException("A save prompt is already open.");
        AskSavePrompt(plan,step=>
        {
            if (step==SavePromptStep.Save) { _discSaveClosed=closed; OpenSaveSlots(true); }
            else closed();
        });
    }
    private Action? _discSaveClosed;
    private void AskSavePrompt(SavePromptPlan plan,Action<SavePromptStep> answered)
    {
        _saveTreeWasPaused=GetTree().Paused; Paused=true; GetTree().Paused=true;
        _savePromptStep=SavePromptStep.Question; Ask(plan,answered);
    }
    private void Ask(SavePromptPlan plan,Action<SavePromptStep> done)
    {
        var question=_savePromptStep==SavePromptStep.Question?plan.Question:plan.Confirmation;
        // OK carries the right answer, where the source's cursor starts; the added button left of it carries the left answer.
        var dialog=new AcceptDialog { Title="",DialogText=string.Join("\n",question.Lines),ProcessMode=ProcessModeEnum.Always,Exclusive=true };
        dialog.GetOkButton().Text=question.Right; dialog.AddButton(question.Left,false,"left");
        bool answered=false;
        void Answer(bool left,bool cancelled)
        {
            if (answered || _savePrompt!=dialog) return; answered=true;
            _savePrompt=null; dialog.QueueFree();
            _savePromptStep=SavePromptPlan.Answer(_savePromptStep,left,cancelled);
            if (_savePromptStep==SavePromptStep.Confirmation) { Ask(plan,done); return; }
            GetTree().Paused=_saveTreeWasPaused; Paused=_discMenuOwner!=null;
            done(_savePromptStep);
        }
        dialog.Confirmed+=()=>Answer(false,false);
        dialog.CustomAction+=action=>{ if (action=="left") Answer(true,false); };
        dialog.Canceled+=()=>Answer(false,true);
        _savePrompt=dialog; AddChild(dialog); dialog.PopupCentered(); dialog.GetOkButton().GrabFocus();
    }
    public string SavePromptText => _savePrompt?.DialogText ?? "";
    public bool SavePromptOpen => _savePrompt!=null;
    private AcceptDialog? _discChange;
    /// <summary>The drive check's required disc (801c8694); zero when the installed disc already satisfies it.</summary>
    public int RequiredDisc { get; private set; }
    public bool DiscChangeOpen => _discChange != null;

    /// <summary>801c8694 checks parameter+1 against 80028530. The installed copies replace physical insertion;
    /// confirming the original INSERT DISC message selects that copy before the caller resumes.</summary>
    private void RequireDisc(int required, Action selected)
    {
        if (required == DiscNumber) { selected(); return; }
        var discs = DiscFieldView.Discs(DiscRoot);
        var inserted = discs.Disc(required); // Reject an unavailable disc before suspending its caller.
        if (_discChange != null) throw new InvalidOperationException("A disc insertion is already pending.");
        bool treeWasPaused = GetTree().Paused;
        RequiredDisc = required; Paused = true; GetTree().Paused = true;
        var dialog = new AcceptDialog { Title = "", DialogText = DiscMenuCatalogs.For(Disc).InsertDisc[required - 1], ProcessMode = ProcessModeEnum.Always, Exclusive = true };
        dialog.GetOkButton().Text = "Continue";
        _discChange = dialog; AddChild(dialog);
        dialog.Confirmed += () =>
        {
            if (_discChange != dialog) return;
            DiscNumber = inserted.DiscNumber;
            // The CD swap replaces the executable's directory table; the old field's script remains loaded until it exits.
            if (IsInstanceValid(DiscField) && DiscField!.Host != null) DiscField.Host.Directories = inserted.Directories;
            _discChange = null; RequiredDisc = 0; dialog.QueueFree();
            GetTree().Paused = treeWasPaused; Paused = _discMenuOwner != null;
            GD.Print($"DISC_MENUS disc_selected disc={DiscNumber}");
            selected();
        };
        // The original waits for the required disc, rather than cancelling the field/load request.
        dialog.Canceled += () => dialog.PopupCentered();
        dialog.PopupCentered(); dialog.GetOkButton().GrabFocus();
        GD.Print($"DISC_MENUS disc_required current={DiscNumber} required={required} text=\"{dialog.DialogText.Replace('\n', ' ')}\"");
    }
    private void CloseSavePrompt()
    {
        if (_savePrompt==null) return;
        var dialog=_savePrompt; _savePrompt=null; dialog.QueueFree();
        GetTree().Paused=_saveTreeWasPaused; Paused=false;
    }

    public void CloseSaveSlots()
    {
        if (_saveDialog==null) return;
        _saveDialog.QueueFree(); _saveDialog=null; _saveSlots=null;
        // A disc menu (the load screen, the save prompt) keeps the field waiting until it closes itself.
        GetTree().Paused=_saveTreeWasPaused; Paused=_discMenuOwner!=null;
        if (_discSaveClosed is { } saved) { _discSaveClosed=null; saved(); }
        else if (_discLoadLayer!=null) { if (_discLoadLayer.GetChildCount()>0 && _discLoadLayer.GetChild(0) is TitleScreen load) load.Menu.GetNode<Button>("Continue").GrabFocus(); }
    }
    public string SaveGame(int slot)
    {
        if (slot is <0 or >=15) return "Invalid save slot.";
        return WriteDiscSave(slot);
    }
    public string LoadGame(int slot) => LoadDiscSave(slot);
}
