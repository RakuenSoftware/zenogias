using Godot;
using System;
using System.Threading.Tasks;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// First-run installer. Copies the user's two discs into <c>InstallRoot/disc1/</c> and <c>disc2/</c> on a worker
/// thread (<see cref="XenoDiscSet.Install"/>: file-table entries, raw movie sectors and the executable, every SHA-256
/// verified). Nothing is converted. Until the route runs on the original scripts, the converted reference content
/// (<c>InstallRoot/manifest.json</c>) still starts the game; when it is missing and the reference converter is
/// present it is produced after the copy, in its own files, as before.
/// </summary>
public partial class Startup : Control
{
    private Task<string?>? _worker;
    private readonly object _progressLock = new();
    private XenoDiscProgress _progress;
    private string _stage = "";
    public int ChoosingDisc = 1;
    public string InstallRoot = "user://xenogears/";
    /// <summary>Start the title when converted reference content is present (tests drive the installer without it).</summary>
    public bool StartWhenInstalled = true;
    /// <summary>Run the old reference converter after the copy when its converted content is missing.</summary>
    public bool RunReferenceConverter = true;
    private XenogearsAssets _assets = null!;
    private TitleLoop _loop = null!;
    public bool Installing => _worker != null;

    public override void _Ready()
    {
        _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); _loop = GetNode<TitleLoop>("/root/TitleLoop");
        GetNode<Button>("Installer/Disc1/Choose").Pressed += () => Choose(1); GetNode<Button>("Installer/Disc2/Choose").Pressed += () => Choose(2); GetNode<FileDialog>("DiscPicker").FileSelected += Selected; GetNode<Button>("Installer/Install").Pressed += BeginInstall;
        if (StartWhenInstalled) TitleLoop.ChooseStartupPath();
        if (_assets.Failure == "" && StartWhenInstalled) { GetNode<Control>("Installer").Hide(); _loop.Start(); } else GetNode<Label>("Message").Text = _assets.Failure;
    }
    private void Choose(int disc) { ChoosingDisc = disc; var picker = GetNode<FileDialog>("DiscPicker"); picker.Title = "Choose Xenogears Disc " + disc; picker.PopupCenteredRatio(.75f); }
    private void Selected(string path) => GetNode<LineEdit>($"Installer/Disc{ChoosingDisc}/Path").Text = path;
    private void SetInputsEnabled(bool enabled)
    {
        foreach (string path in new[] { "Installer/Install", "Installer/Disc1/Choose", "Installer/Disc2/Choose" }) GetNode<Button>(path).Disabled = !enabled;
    }

    public void BeginInstall()
    {
        if (_worker != null) return;
        string disc1 = GetNode<LineEdit>("Installer/Disc1/Path").Text, disc2 = GetNode<LineEdit>("Installer/Disc2/Path").Text;
        if (!FileAccess.FileExists(disc1) || !FileAccess.FileExists(disc2)) { GetNode<Label>("Message").Text = "Choose both Xenogears disc images."; return; }
        SetInputsEnabled(false); GetNode<Label>("Message").Text = "Reading your discs…";
        string destination = ProjectSettings.GlobalizePath(InstallRoot);
        string script = ProjectSettings.GlobalizePath("res://import_assets.py"); if (!FileAccess.FileExists(script)) script = OS.GetExecutablePath().GetBaseDir().PathJoin("import_assets.py");
        bool convert = RunReferenceConverter && !FileAccess.FileExists(InstallRoot.PathJoin("manifest.json")) && FileAccess.FileExists(script);
        if (convert) OS.SetEnvironment("GODOT_BIN", OS.GetExecutablePath());
        disc1 = ProjectSettings.GlobalizePath(disc1); disc2 = ProjectSettings.GlobalizePath(disc2);
        _worker = Task.Run(() => Install(disc1, disc2, destination, convert ? script : null));
    }

    /// <summary>Worker thread: the disc copy, then (transitional) the reference converter. Returns an error or null.</summary>
    private string? Install(string disc1, string disc2, string destination, string? referenceConverter)
    {
        try
        {
            XenoDiscSet.Install(disc1, disc2, destination, progress => { lock (_progressLock) { _progress = progress; _stage = "copy"; } });
        }
        catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return error.Message;
        }
        if (referenceConverter == null) return null;
        lock (_progressLock) _stage = "convert";
        string executable = OS.GetName() == "Windows" ? "python" : "python3", environment = referenceConverter.GetBaseDir().PathJoin(OS.GetName() == "Windows" ? ".venv/Scripts/python.exe" : ".venv/bin/python"); if (FileAccess.FileExists(environment)) executable = environment;
        var output = new Godot.Collections.Array(); int code = OS.Execute(executable, new[] { referenceConverter, disc1, "--disc2", disc2, "--output", destination }, output, true);
        return code == 0 ? null : "The reference converter failed.\n" + string.Join("\n", output).Right(1600);
    }

    private static string Describe(XenoDiscProgress progress, string stage) => stage switch
    {
        "convert" => "Discs copied and verified. Preparing the reference content…",
        _ when progress.Total == 0 => "Reading your discs…",
        _ => $"{(progress.Phase == "verify" ? "Verifying" : "Copying")} Disc {progress.Disc}… {progress.Done >> 20} / {progress.Total >> 20} MiB",
    };

    public override void _Process(double delta)
    {
        if (_worker == null) return;
        if (!_worker.IsCompleted)
        {
            lock (_progressLock) GetNode<Label>("Message").Text = Describe(_progress, _stage);
            return;
        }
        string? failure = _worker.IsCompletedSuccessfully ? _worker.Result : _worker.Exception?.GetBaseException().Message ?? "Installer failed."; _worker = null;
        if (failure != null) { GetNode<Label>("Message").Text = "Installation failed.\n" + failure; SetInputsEnabled(true); return; }
        if (!FileAccess.FileExists(InstallRoot.PathJoin("manifest.json")) || !StartWhenInstalled)
        {
            GetNode<Label>("Message").Text = "Disc 1 and Disc 2 installed and verified."; GetNode<Control>("Installer").Hide(); return;
        }
        _assets.RootPath = InstallRoot; _assets.ReloadAssets(); if (_assets.Failure != "") { GetNode<Label>("Message").Text = _assets.Failure; SetInputsEnabled(true); return; } GetNode<Control>("Installer").Hide(); _loop.Start();
    }
    public override void _ExitTree() { try { _worker?.Wait(); } catch (AggregateException) { } }
}
