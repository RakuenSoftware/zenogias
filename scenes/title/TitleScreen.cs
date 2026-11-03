using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wol.Engine.Display;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

public partial class TitleScreen : Control
{
    public TextureRect Picture = null!;
    public TitleMenu Menu = null!;
    public AcceptDialog Dialog = null!, Settings = null!;
    public ConfirmationDialog Sound = null!;
    public bool MenuWasVisible;
    public Tween? FadeTween { get; private set; }
    private Task<(int Code, string Output)>? _packWorker;
    private TitleLoop _loop = null!;
    private XenogearsAssets _assets = null!;
    public override void _Ready()
    {
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); Picture = GetNode<TextureRect>("Frame/Aspect/Content/Picture"); Menu = GetNode<TitleMenu>("Frame/Aspect/Content/Menu"); Dialog = GetNode<AcceptDialog>("Notice"); Settings = GetNode<AcceptDialog>("Settings"); Sound = GetNode<ConfirmationDialog>("Sound");
        ((ShaderMaterial)GetNode<CanvasItem>("BackdropMaterialHolder").Material).SetShaderParameter("linear_input", GetViewport().UseHdr2D); Picture.Texture = _assets.TitleTexture;
        Menu.GetNode<Button>("NewGame").Pressed += OnNewGamePressed; Menu.GetNode<Button>("Continue").Pressed += OnContinuePressed; Menu.GetNode<Button>("Sound").Pressed += OnSoundPressed; Menu.GetNode<Button>("Settings").Pressed += OnSettingsPressed;
        GetNode<ItemList>("Settings/Scroll/Options/Packs").MultiSelected += OnPackSelection; GetNode<Button>("Settings/Scroll/Options/PackOrder/Up").Pressed += () => MovePack(-1); GetNode<Button>("Settings/Scroll/Options/PackOrder/Down").Pressed += () => MovePack(1); GetNode<Button>("Settings/Scroll/Options/PackOrder/Install").Pressed += () => GetNode<FileDialog>("PackPicker").PopupCenteredRatio(.75f); GetNode<FileDialog>("PackPicker").FileSelected += InstallPack;
        GetNode<CheckButton>("Settings/Scroll/Options/EnhancedSprites").Toggled += value => _assets.EnhanceSprites = value;
        Settings.Confirmed += OnSettingsClosed; Settings.Canceled += OnSettingsClosed; GetNode<Godot.Range>("Settings/Scroll/Options/Volume").ValueChanged += OnVolumeChanged;
        Menu.AddToGroup("wol_ui"); Menu.TextureFilter = GetNode<DisplaySettings>("/root/DisplaySettings").SmoothUi ? TextureFilterEnum.Linear : TextureFilterEnum.Nearest;
        foreach (var child in Menu.GetChildren()) ((Button)child).FocusEntered += OnMenuFocusChanged;
        Menu.Visible = false; Picture.Material = null; Dialog.Confirmed += OnNoticeClosed; Dialog.Canceled += OnNoticeClosed; Sound.Confirmed += OnSoundConfirmed; Sound.Canceled += OnSoundClosed; GetNode<OptionButton>("Sound/Choice").Select(_loop.SoundMode);
    }
    public void SetMenuVisible(bool enabled)
    {
        if (MenuWasVisible == enabled) return; MenuWasVisible = enabled; Menu.Visible = enabled; Picture.Material = enabled ? GetNode<CanvasItem>("BackdropMaterialHolder").Material : null;
        if (enabled) { Menu.RevealTicks = 0; Menu.SetPhysicsProcess(true); Menu.GetNode<Button>("Continue").GrabFocus(); }
    }
    public void FadeScreen(string direction, int ticks) { FadeTween?.Kill(); FadeTween = CreateTween(); FadeTween.TweenProperty(GetNode<ColorRect>("Fade"), "color:a", direction == "in" ? 0f : 1f, ticks / (double)_loop.SceneTickHz); }
    private void OnMenuFocusChanged() => _loop.MenuActivity();
    private void OnNewGamePressed() { _loop.MenuActivity(); _loop.MenuSelected(0); }
    private void OnContinuePressed() { _loop.MenuActivity(); Dialog.Title = "Continue"; Dialog.DialogText = "No saved games."; Dialog.PopupCentered(); _loop.Paused = true; }
    private void OnNoticeClosed() { _loop.Paused = false; _loop.MenuActivity(); Menu.GetNode<Button>(Dialog.Title == "New Game" ? "NewGame" : "Continue").GrabFocus(); }
    private void OnSoundPressed() { _loop.MenuActivity(); GetNode<OptionButton>("Sound/Choice").Select(_loop.SoundMode); Sound.PopupCentered(); _loop.Paused = true; }
    private void OnSoundConfirmed() { _loop.SoundMode = GetNode<OptionButton>("Sound/Choice").Selected; _loop.ApplyAudio(); _loop.SavePreferences(); OnSoundClosed(); }
    private void OnSoundClosed() { _loop.Paused = false; _loop.MenuActivity(); Menu.GetNode<Button>("Sound").GrabFocus(); }
    private void OnSettingsPressed()
    {
        GetNode<CheckButton>("Settings/Scroll/Options/EnhancedSprites").SetPressedNoSignal(_assets.EnhanceSprites);
        _loop.MenuActivity(); GetNode<Godot.Range>("Settings/Scroll/Options/Volume").SetValueNoSignal(_loop.Volume * 100); GetNode<GraphicsSettings>("Settings/Scroll/Options/Graphics").Refresh(); RefreshPacks(); Settings.PopupCenteredClamped(new Vector2I(620, 600), .9f); _loop.Paused = true; GetNode<Control>("Settings/Scroll/Options/Graphics/Fullscreen").GrabFocus();
    }
    private void OnVolumeChanged(double value) { _loop.Volume = (float)value / 100; _loop.ApplyAudio(); }
    private void OnSettingsClosed() { _loop.Paused = false; _loop.SavePreferences(); _loop.MenuActivity(); Menu.GetNode<Button>("Settings").GrabFocus(); }
    private void RefreshPacks()
    {
        _assets.ScanPacks(); var list = GetNode<ItemList>("Settings/Scroll/Options/Packs"); list.Clear(); var ordered = new List<GDictionary>();
        foreach (var id in _assets.EnabledPacks) foreach (var value in _assets.Packs) { var pack = value.AsGodotDictionary(); if (pack["id"].AsString() == id.AsString()) ordered.Add(pack); }
        foreach (var value in _assets.Packs) { var pack = value.AsGodotDictionary(); if (!ordered.Exists(p => p["id"].AsString() == pack["id"].AsString())) ordered.Add(pack); }
        foreach (var pack in ordered) { int index = list.ItemCount; list.AddItem(pack["name"].AsString()); list.SetItemMetadata(index, pack["id"]); foreach (var id in _assets.EnabledPacks) if (id.AsString() == pack["id"].AsString()) list.Select(index, false); }
        GetNode<Label>("Settings/Scroll/Options/PackStatus").Text = ordered.Count == 0 ? "No content packs installed." : "Select packs to enable them."; if (_assets.PackErrors.Count > 0) GetNode<Label>("Settings/Scroll/Options/PackStatus").Text = string.Join("\n", _assets.PackErrors);
    }
    private void OnPackSelection(long index, bool selected)
    {
        var list = GetNode<ItemList>("Settings/Scroll/Options/Packs"); var ids = new GArray(); foreach (int item in list.GetSelectedItems()) ids.Add(list.GetItemMetadata(item).AsString()); _assets.SetEnabledPacks(ids); Picture.Texture = _assets.TitleTexture; Menu.QueueRedraw(); _loop.SavePreferences();
    }
    private void MovePack(int direction) { var list = GetNode<ItemList>("Settings/Scroll/Options/Packs"); var selected = list.GetSelectedItems(); if (selected.Length == 0) return; int index = selected[0], destination = Math.Clamp(index + direction, 0, list.ItemCount - 1); list.MoveItem(index, destination); OnPackSelection(0, false); }
    private void InstallPack(string path)
    {
        if (_packWorker != null) return; string script = ProjectSettings.GlobalizePath("res://import_pack.py"); if (!FileAccess.FileExists(script)) script = OS.GetExecutablePath().GetBaseDir().PathJoin("import_pack.py"); string python = OS.GetName() == "Windows" ? "python" : "python3", destination = ProjectSettings.GlobalizePath(_assets.PackRoot); GetNode<Button>("Settings/Scroll/Options/PackOrder/Install").Disabled = true; GetNode<Label>("Settings/Scroll/Options/PackStatus").Text = "Installing content pack…";
        _packWorker = Task.Run(() => { var output = new GArray(); int code = OS.Execute(python, new[] { script, path, "--output", destination }, output, true); return (code, string.Join("\n", output)); });
    }
    public override void _Process(double delta)
    {
        if (_packWorker == null || !_packWorker.IsCompleted) return; var result = _packWorker.IsCompletedSuccessfully ? _packWorker.Result : (-1, _packWorker.Exception?.GetBaseException().Message ?? "Pack installation failed."); _packWorker = null; GetNode<Button>("Settings/Scroll/Options/PackOrder/Install").Disabled = false; RefreshPacks(); if (result.Item1 != 0) GetNode<Label>("Settings/Scroll/Options/PackStatus").Text = result.Item2.Right(1000);
    }
    public override void _ExitTree() { _packWorker?.GetAwaiter().GetResult(); }
}
