using Godot;
using System;
using System.Threading.Tasks;

namespace Xeno;

public partial class Startup : Control
{
    private Task<(int Code, string Output)>? _worker;
    public int ChoosingDisc = 1;
    public string InstallRoot = "user://xenogears/";
    private XenogearsAssets _assets = null!;
    private TitleLoop _loop = null!;
    public override void _Ready()
    {
        _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); _loop = GetNode<TitleLoop>("/root/TitleLoop");
        GetNode<Button>("Installer/Disc1/Choose").Pressed += () => Choose(1); GetNode<Button>("Installer/Disc2/Choose").Pressed += () => Choose(2); GetNode<FileDialog>("DiscPicker").FileSelected += Selected; GetNode<Button>("Installer/Install").Pressed += BeginInstall;
        if (_assets.Failure == "") { GetNode<Control>("Installer").Hide(); _loop.Start(); } else GetNode<Label>("Message").Text = _assets.Failure;
    }
    private void Choose(int disc) { ChoosingDisc = disc; var picker = GetNode<FileDialog>("DiscPicker"); picker.Title = "Choose Xenogears Disc " + disc; picker.PopupCenteredRatio(.75f); }
    private void Selected(string path) => GetNode<LineEdit>($"Installer/Disc{ChoosingDisc}/Path").Text = path;
    private void BeginInstall()
    {
        string disc1 = GetNode<LineEdit>("Installer/Disc1/Path").Text, disc2 = GetNode<LineEdit>("Installer/Disc2/Path").Text;
        if (!FileAccess.FileExists(disc1) || !FileAccess.FileExists(disc2)) { GetNode<Label>("Message").Text = "Choose both Xenogears disc images."; return; }
        GetNode<Button>("Installer/Install").Disabled = true; GetNode<Button>("Installer/Disc1/Choose").Disabled = true; GetNode<Button>("Installer/Disc2/Choose").Disabled = true; GetNode<Label>("Message").Text = "Installing disc content and preparing events. This may take a few minutes…";
        string script = ProjectSettings.GlobalizePath("res://import_assets.py"); if (!FileAccess.FileExists(script)) script = OS.GetExecutablePath().GetBaseDir().PathJoin("import_assets.py");
        OS.SetEnvironment("GODOT_BIN", OS.GetExecutablePath());
        string destination = ProjectSettings.GlobalizePath(InstallRoot); _worker = Task.Run(() => Install(script, disc1, disc2, destination));
    }
    private (int Code, string Output) Install(string script, string disc1, string disc2, string destination)
    {
        string executable = OS.GetName() == "Windows" ? "python" : "python3", environment = script.GetBaseDir().PathJoin(OS.GetName() == "Windows" ? ".venv/Scripts/python.exe" : ".venv/bin/python"); if (FileAccess.FileExists(environment)) executable = environment;
        var output = new Godot.Collections.Array(); int code = OS.Execute(executable, new[] { script, disc1, "--disc2", disc2, "--output", destination }, output, true); return (code, string.Join("\n", output));
    }
    public override void _Process(double delta)
    {
        if (_worker == null || !_worker.IsCompleted) return;
        var result = _worker.IsCompletedSuccessfully ? _worker.Result : (-1, _worker.Exception?.GetBaseException().Message ?? "Installer failed."); _worker = null;
        if (result.Item1 != 0)
        {
            GetNode<Label>("Message").Text = "Installation failed.\n" + result.Item2.Right(1800); GetNode<Button>("Installer/Install").Disabled = false; GetNode<Button>("Installer/Disc1/Choose").Disabled = false; GetNode<Button>("Installer/Disc2/Choose").Disabled = false; return;
        }
        _assets.RootPath = InstallRoot; _assets.ReloadAssets(); if (_assets.Failure != "") { GetNode<Label>("Message").Text = _assets.Failure; GetNode<Button>("Installer/Install").Disabled = false; return; } GetNode<Control>("Installer").Hide(); _loop.Start();
    }
    public override void _ExitTree() { _worker?.GetAwaiter().GetResult(); }
}
