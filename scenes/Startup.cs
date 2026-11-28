// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Threading.Tasks;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// First-run installer. Copies the user's two discs into <c>InstallRoot/disc1/</c> and <c>disc2/</c> on a worker
/// thread (<see cref="XenoDiscSet.Install"/>: file-table entries, raw movie sectors and the executable, every SHA-256
/// verified). Nothing is converted: once both discs are copied the game starts from them.
/// </summary>
public partial class Startup : Control
{
    private Task<string?>? _worker;
    private readonly object _progressLock = new();
    private XenoDiscProgress _progress;
    public int ChoosingDisc = 1;
    public string InstallRoot = "user://xenogears/";
    /// <summary>Start the game once the discs are installed (tests drive the installer without starting it).</summary>
    public bool StartWhenInstalled = true;
    private XenogearsAssets _assets = null!;
    private TitleLoop _loop = null!;
    public bool Installing => _worker != null;

    public override void _Ready()
    {
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--verify-package") >= 0)
        {
            try { VerifyPackage(); GD.Print("XENO_PACKAGE_VERIFY_PASS"); GetTree().Quit(0); }
            catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
            return;
        }
        _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); _loop = GetNode<TitleLoop>("/root/TitleLoop");
        GetNode<Button>("Installer/Disc1/Choose").Pressed += () => Choose(1); GetNode<Button>("Installer/Disc2/Choose").Pressed += () => Choose(2); GetNode<FileDialog>("DiscPicker").FileSelected += Selected; GetNode<Button>("Installer/Install").Pressed += BeginInstall;
        if (_assets.Failure == "" && StartWhenInstalled) { GetNode<Control>("Installer").Hide(); _loop.Start(); } else GetNode<Label>("Message").Text = _assets.Failure;
    }
    /// <summary>Check that the exported player is self-contained and carries no game data.
    /// The release build runs this once with no disc installed, to prove the package starts.</summary>
    private static void VerifyPackage()
    {
        if (OS.HasFeature("editor")) throw new InvalidOperationException("Verify the exported executable, not the editor.");
        // The engine is a separately compiled binary dependency, not part of the game assembly.
        if (typeof(Wol.Engine.World.FieldScene).Assembly == typeof(Startup).Assembly)
            throw new InvalidOperationException("The engine must be a separately compiled binary dependency.");
        // The portable engine core must not depend on a host rendering backend.
        var core = System.Reflection.Assembly.Load("WolEngine.Core");
        foreach (var reference in core.GetReferencedAssemblies())
            if (reference.Name is not { } name || !name.StartsWith("System", StringComparison.Ordinal))
                throw new InvalidOperationException("The portable engine core depends on a host backend.");
        // The test scenes are not compiled into the player.
        foreach (var type in typeof(Startup).Assembly.GetTypes())
            if (type.Namespace is { } space && space.StartsWith("Xeno.Tests", StringComparison.Ordinal))
                throw new InvalidOperationException("Test code was compiled into the player.");
        // No retail disc file, and no file whose content is a retail disc file.
        var forbidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cs", ".cpp", ".hpp", ".h", ".pdb", ".mdb", ".csproj", ".sln", ".cue", ".iso", ".chd", ".img", ".str", ".xa", ".xml" };
        var directories = new Stack<string>();
        directories.Push("res://");
        while (directories.TryPop(out var directory))
        {
            var prefix = directory.EndsWith("/") ? directory : directory + "/";
            foreach (var sub in DirAccess.GetDirectoriesAt(directory))
                directories.Push(prefix + sub);
            foreach (var file in DirAccess.GetFilesAt(directory))
            {
                var path = prefix + file;
                var ext = System.IO.Path.GetExtension(path);
                if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(FileAccess.GetFileAsString(path)))
                        throw new InvalidOperationException("Source code in the player: " + path);
                }
                else if (forbidden.Contains(ext))
                {
                    throw new InvalidOperationException("Source, symbols or disc data in the player: " + path);
                }
            }
        }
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
        disc1 = ProjectSettings.GlobalizePath(disc1); disc2 = ProjectSettings.GlobalizePath(disc2);
        _worker = Task.Run(() => Install(disc1, disc2, destination));
    }

    /// <summary>Worker thread: the disc copy. Returns an error or null.</summary>
    private string? Install(string disc1, string disc2, string destination)
    {
        try
        {
            XenoDiscSet.Install(disc1, disc2, destination, progress => { lock (_progressLock) _progress = progress; });
            return null;
        }
        catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return error.Message;
        }
    }

    private static string Describe(XenoDiscProgress progress) => progress.Total == 0
        ? "Reading your discs…"
        : $"{(progress.Phase == "verify" ? "Verifying" : "Copying")} Disc {progress.Disc}… {progress.Done >> 20} / {progress.Total >> 20} MiB";

    public override void _Process(double delta)
    {
        if (_worker == null) return;
        if (!_worker.IsCompleted)
        {
            lock (_progressLock) GetNode<Label>("Message").Text = Describe(_progress);
            return;
        }
        string? failure = _worker.IsCompletedSuccessfully ? _worker.Result : _worker.Exception?.GetBaseException().Message ?? "Installer failed."; _worker = null;
        if (failure != null) { GetNode<Label>("Message").Text = "Installation failed.\n" + failure; SetInputsEnabled(true); return; }
        if (!StartWhenInstalled || ProjectSettings.GlobalizePath(InstallRoot).TrimEnd('/') != TitleLoop.DiscRoot.TrimEnd('/'))
        {
            GetNode<Label>("Message").Text = "Disc 1 and Disc 2 installed and verified."; GetNode<Control>("Installer").Hide(); return;
        }
        _assets.ReloadAssets(); if (_assets.Failure != "") { GetNode<Label>("Message").Text = _assets.Failure; SetInputsEnabled(true); return; } GetNode<Control>("Installer").Hide(); _loop.Start();
    }
    public override void _ExitTree() { try { _worker?.Wait(); } catch (AggregateException) { } }
}
