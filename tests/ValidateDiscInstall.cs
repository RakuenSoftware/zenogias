using Godot;
using System;
using System.Collections.Generic;
using Xeno.Disc;

namespace Xeno.Tests;

/// <summary>
/// Drives the Startup installer as a player would (both disc paths, Install button) into a scratch root, then checks
/// the copy with full SHA-256 verification. Args: --disc1=BIN|CUE --disc2=BIN|CUE --root=scratch folder.
/// </summary>
public partial class ValidateDiscInstall : Node
{
    private Startup _startup = null!;
    private string _root = "";
    private readonly List<string> _messages = new();
    private ulong _started;

    public override void _Ready()
    {
        string disc1 = "", disc2 = "";
        foreach (string argument in OS.GetCmdlineUserArgs())
        {
            if (argument.StartsWith("--disc1=", StringComparison.Ordinal)) disc1 = argument[8..];
            if (argument.StartsWith("--disc2=", StringComparison.Ordinal)) disc2 = argument[8..];
            if (argument.StartsWith("--root=", StringComparison.Ordinal)) _root = argument[7..].TrimEnd('/') + "/";
        }
        if (disc1 == "" || disc2 == "" || _root == "") { GD.PushError("usage: --disc1= --disc2= --root="); GetTree().Quit(2); return; }
        _startup = GD.Load<PackedScene>("res://scenes/startup.tscn").Instantiate<Startup>();
        _startup.InstallRoot = _root; _startup.StartWhenInstalled = false; _startup.RunReferenceConverter = false;
        AddChild(_startup);
        _startup.GetNode<LineEdit>("Installer/Disc1/Path").Text = disc1;
        _startup.GetNode<LineEdit>("Installer/Disc2/Path").Text = disc2;
        _started = Time.GetTicksMsec();
        _startup.GetNode<Button>("Installer/Install").EmitSignal(BaseButton.SignalName.Pressed);
    }

    public override void _Process(double delta)
    {
        if (_startup == null) return;
        string message = _startup.GetNode<Label>("Message").Text;
        if (_messages.Count == 0 || _messages[^1] != message) _messages.Add(message);
        if (_startup.Installing) return;
        SetProcess(false);
        double seconds = (Time.GetTicksMsec() - _started) / 1000.0;
        try
        {
            if (message != "Disc 1 and Disc 2 installed and verified.") throw new InvalidOperationException("Installer ended with: " + message);
            if (!_messages.Exists(text => text.StartsWith("Copying Disc 1", StringComparison.Ordinal)) || !_messages.Exists(text => text.StartsWith("Copying Disc 2", StringComparison.Ordinal)))
                throw new InvalidOperationException("No copy progress was shown: " + string.Join(" | ", _messages));
            if (FileAccess.FileExists(_root + "manifest.json")) throw new InvalidOperationException("The disc copy wrote a converted manifest.");
            using var set = XenoDiscSet.Open(ProjectSettings.GlobalizePath(_root), XenoDiscVerification.Hashes);
            int files = set.Disc(1).Entries.Count + set.Disc(2).Entries.Count;
            GD.Print($"XENO_DISC_INSTALL_PASS seconds={seconds:F1} progress_messages={_messages.Count} disc1={set.Disc(1).Identifier} disc2={set.Disc(2).Identifier} table_records={files} sha256_verified=1");
            GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
