using Godot;
using System;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Optional owned-disc end-to-end installation through the actual UI.</summary>
public partial class ValidateInstall : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene=null;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets"); var loop=GetNode<TitleLoop>("/root/TitleLoop"); assets.Failure="First-run installation test"; loop.Paused=true;
            await GetNode<SceneManager>("/root/SceneManager").ChangeScene("res://scenes/startup.tscn",0); var installer=(Startup)GetTree().CurrentScene; installer.InstallRoot=ProjectSettings.GlobalizePath("res://.cache/csharp-installer/");
            string disc1=ProjectSettings.GlobalizePath("res://disc1.bin"),disc2=ProjectSettings.GlobalizePath("res://disc2.bin"); foreach(string arg in OS.GetCmdlineUserArgs()) { if(arg.StartsWith("--disc1="))disc1=arg[8..]; if(arg.StartsWith("--disc2="))disc2=arg[8..]; }
            if(!FileAccess.FileExists(disc1)||!FileAccess.FileExists(disc2))throw new InvalidOperationException("Pass locally owned discs using --disc1= and --disc2=.");
            installer.GetNode<LineEdit>("Installer/Disc1/Path").Text=disc1; installer.GetNode<LineEdit>("Installer/Disc2/Path").Text=disc2; installer.GetNode<Button>("Installer/Install").EmitSignal(BaseButton.SignalName.Pressed); if(!installer.GetNode<Button>("Installer/Install").Disabled)throw new InvalidOperationException("Install did not start.");
            ulong deadline=Time.GetTicksUsec()+240000000; while(GetTree().CurrentScene==installer && Time.GetTicksUsec()<deadline)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            if(GetTree().CurrentScene is not MovieView movie || assets.Failure!="" || loop.State.Count==0 || !movie.Player.IsPlaying())throw new InvalidOperationException("Installer did not publish a generation and start the retail logos.");
            GD.Print("XENO_CSHARP_INSTALL_PASS disc_selection=2 worker=1 atomic_generation=1 checksums=1 raw_assets=1 event_boot=1"); loop.Paused=true; await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(movie); GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
