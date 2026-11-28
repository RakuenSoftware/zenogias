// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.Display;

namespace Xeno;

public partial class TitleScreen : Control
{
    public TextureRect Picture = null!;
    public TitleMenu Menu = null!;
    public AcceptDialog Settings = null!;
    public ConfirmationDialog Sound = null!;
    public bool MenuWasVisible;
    /// <summary>The disc path's load screen (menu request 2) over the title field: the field draws the title picture,
    /// New Game returns result 0 and Continue loads a save (result 2) through the native slots.</summary>
    public bool LoadScreen;
    public Tween? FadeTween { get; private set; }
    private string? _packPath; private bool _packShown;
    private TitleLoop _loop = null!;
    private XenogearsAssets _assets = null!;
    public override void _Ready()
    {
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); Picture = GetNode<TextureRect>("Frame/Aspect/Content/Picture"); Menu = GetNode<TitleMenu>("Frame/Aspect/Content/Menu"); Settings = GetNode<AcceptDialog>("Settings"); Sound = GetNode<ConfirmationDialog>("Sound");
        ((ShaderMaterial)GetNode<CanvasItem>("BackdropMaterialHolder").Material).SetShaderParameter("linear_input", GetViewport().UseHdr2D);
        Menu.GetNode<Button>("NewGame").Pressed += OnNewGamePressed; Menu.GetNode<Button>("Continue").Pressed += OnContinuePressed; Menu.GetNode<Button>("Sound").Pressed += OnSoundPressed; Menu.GetNode<Button>("Settings").Pressed += OnSettingsPressed;
        GetNode<ItemList>("Settings/Scroll/Options/Packs").MultiSelected += OnPackSelection; GetNode<Button>("Settings/Scroll/Options/PackOrder/Up").Pressed += () => MovePack(-1); GetNode<Button>("Settings/Scroll/Options/PackOrder/Down").Pressed += () => MovePack(1); GetNode<Button>("Settings/Scroll/Options/PackOrder/Install").Pressed += () => GetNode<FileDialog>("PackPicker").PopupCenteredRatio(.75f); GetNode<FileDialog>("PackPicker").FileSelected += InstallPack;
        Settings.Confirmed += OnSettingsClosed; Settings.Canceled += OnSettingsClosed; GetNode<Godot.Range>("Settings/Scroll/Options/Volume").ValueChanged += OnVolumeChanged;
        Menu.AddToGroup("wol_ui"); Menu.TextureFilter = GetNode<DisplaySettings>("/root/DisplaySettings").SmoothUi ? TextureFilterEnum.Linear : TextureFilterEnum.Nearest;
       
        // Over the title field the menu frame is the field's 320 x 224 frame (the native title keeps its 4:3 picture).
        if (LoadScreen) { GetNode<CanvasItem>("Black").Visible = false; Picture.Visible = false; GetNode<AspectRatioContainer>("Frame/Aspect").Ratio = MenuFramePresenter.Frame.X / MenuFramePresenter.Frame.Y; }
        Menu.Visible = false; Picture.Material = null; Sound.Confirmed += OnSoundConfirmed; Sound.Canceled += OnSoundClosed; GetNode<OptionButton>("Sound/Choice").Select(_loop.SoundMode);
    }
    public void SetMenuVisible(bool enabled)
    {
        // The menu program's backdrop packet darkens the frame; the shader stands in only when nothing is drawn.
        if (MenuWasVisible == enabled) return; MenuWasVisible = enabled; Menu.Visible = enabled; Picture.Material = enabled && !LoadScreen && !Menu.DrawsRetail ? GetNode<CanvasItem>("BackdropMaterialHolder").Material : null;
        if (enabled) Menu.GetNode<Button>("Continue").GrabFocus();
    }
    public void FadeScreen(string direction, int ticks) { FadeTween?.Kill(); FadeTween = CreateTween(); FadeTween.TweenProperty(GetNode<ColorRect>("Fade"), "color:a", direction == "in" ? 0f : 1f, ticks / (double)_loop.SceneTickHz); }
    private void OnNewGamePressed() => _loop.DiscLoadSelected(0);
    private void OnContinuePressed() { _loop.OpenSaveSlots(false); }
    /// <summary>The pause state when the Sound or Settings dialog opened, restored when it closes: over the disc path's
    /// load screen the field is already held by its menu module, and unpausing it there served the menu request again.</summary>
    private bool _pausedBeforeDialog;
    private void OnSoundPressed() { GetNode<OptionButton>("Sound/Choice").Select(_loop.SoundMode); Sound.PopupCentered(); _pausedBeforeDialog = _loop.Paused; _loop.Paused = true; }
    private void OnSoundConfirmed() { _loop.SoundMode = GetNode<OptionButton>("Sound/Choice").Selected; _loop.ApplyAudio(); _loop.SavePreferences(); OnSoundClosed(); }
    private void OnSoundClosed() { _loop.Paused = _pausedBeforeDialog; Menu.GetNode<Button>("Sound").GrabFocus(); }
    private void OnSettingsPressed()
    {
        GetNode<Godot.Range>("Settings/Scroll/Options/Volume").SetValueNoSignal(_loop.Volume * 100); GetNode<GraphicsSettings>("Settings/Scroll/Options/Graphics").Refresh(); RefreshPacks(); Settings.PopupCenteredClamped(new Vector2I(820, 600), .9f); _pausedBeforeDialog = _loop.Paused; _loop.Paused = true; GetNode<Control>("Settings/Scroll/Options/Graphics/Fullscreen").GrabFocus();
    }
    private void OnVolumeChanged(double value) { _loop.Volume = (float)value / 100; _loop.ApplyAudio(); }
    private void OnSettingsClosed() { _loop.Paused = _pausedBeforeDialog; _loop.SavePreferences(); Menu.GetNode<Button>("Settings").GrabFocus(); }
    private void RefreshPacks()
    {
        _assets.ScanPacks(); var list = GetNode<ItemList>("Settings/Scroll/Options/Packs"); list.Clear(); var ordered = new List<ContentPack>();
        foreach (string id in _assets.EnabledPacks) foreach (var pack in _assets.Packs) if (pack.Id == id) ordered.Add(pack);
        foreach (var pack in _assets.Packs) if (!ordered.Exists(p => p.Id == pack.Id)) ordered.Add(pack);
        foreach (var pack in ordered) { int index = list.ItemCount; list.AddItem(pack.Name); list.SetItemMetadata(index, pack.Id); foreach (string id in _assets.EnabledPacks) if (id == pack.Id) list.Select(index, false); }
        GetNode<Label>("Settings/Scroll/Options/PackStatus").Text = ordered.Count == 0 ? "No content packs installed." : "Select packs to enable them."; if (_assets.PackErrors.Count > 0) GetNode<Label>("Settings/Scroll/Options/PackStatus").Text = string.Join("\n", _assets.PackErrors);
    }
    private void OnPackSelection(long index, bool selected)
    {
        var list = GetNode<ItemList>("Settings/Scroll/Options/Packs"); var ids = new List<string>(); foreach (int item in list.GetSelectedItems()) ids.Add(list.GetItemMetadata(item).AsString()); _assets.SetEnabledPacks(ids); _loop.SavePreferences();
    }
    private void MovePack(int direction) { var list = GetNode<ItemList>("Settings/Scroll/Options/Packs"); var selected = list.GetSelectedItems(); if (selected.Length == 0) return; int index = selected[0], destination = Math.Clamp(index + direction, 0, list.ItemCount - 1); list.MoveItem(index, destination); OnPackSelection(0, false); }
    /// <summary>Installs a pack ZIP (<see cref="Wol.Engine.Install.ContentPackInstaller"/>) on the main thread one frame after
    /// the status is shown: its pictures are verified by decoding them into Godot images, which are made on the main thread
    /// only. The list refreshes when it is done.</summary>
    private void InstallPack(string path)
    {
        if (_packPath != null) return; GetNode<Button>("Settings/Scroll/Options/PackOrder/Install").Disabled = true; GetNode<Label>("Settings/Scroll/Options/PackStatus").Text = "Installing content pack…";
        _packPath = path; _packShown = false;
    }
    private (int Code, string Output) RunPackInstall(string path)
    {
        try { return (0, "Installed pack: " + Wol.Engine.Install.ContentPackInstaller.Install(ProjectSettings.GlobalizePath(path), ProjectSettings.GlobalizePath(_assets.PackRoot), XenogearsAssets.PackFormat, static data => { using var image = new Image(); return image.LoadPngFromBuffer(data) == Error.Ok; })); }
        catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or FormatException) { return (1, error.Message); }
    }
    public override void _Process(double delta)
    {
        if (_packPath == null) return; if (!_packShown) { _packShown = true; return; }   // the status is drawn first
        string path = _packPath; _packPath = null; GetNode<Button>("Settings/Scroll/Options/PackOrder/Install").Disabled = false;
        var result = RunPackInstall(path); RefreshPacks(); if (result.Code != 0) GetNode<Label>("Settings/Scroll/Options/PackStatus").Text = result.Output.Right(1000);
    }
}
