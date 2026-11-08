using Godot;
using System;

namespace Xeno.Tests;

/// <summary>Exercises the real application title owner, native movie scenes and menu controls.</summary>
public partial class ValidateTypedTitleApplication : Node
{
    public override async void _Ready()
    {
        var tree = GetTree(); tree.CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            var scenes = GetNode<Wol.Engine.SceneManager>("/root/SceneManager");
            string program = "", capture = "";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--title-program=", StringComparison.Ordinal)) program = argument[16..];
                if (argument.StartsWith("--capture=", StringComparison.Ordinal)) capture = argument[10..];
            }
            if (program == "" || assets.Failure != "") throw new Exception("Provide a freshly converted original title program and a valid owned installation. " + assets.Failure);
            assets.ResolvedAssets["title_events"] = program;
            loop.SetPhysicsProcess(false); loop.Start(); int movies = 0; bool ready = false;
            for (int tick = 0; tick < 6000; tick++)
            {
                if (loop.Failure != "") throw new Exception(loop.Failure);
                if (!scenes.IsTransitioning && tree.CurrentScene is MovieView movie && !movie.Leaving && loop.Title?.Movie is { } request)
                {
                    string expected = movies == 0 ? "boot_movie" : "opening_movie";
                    if (movies > 1 || request.Asset != expected) throw new Exception("Native title movie order changed: " + request.Asset);
                    movies++; movie.OnFinished();
                }
                if (movies == 2 && !scenes.IsTransitioning && !loop.Paused && tree.CurrentScene is TitleScreen && loop.Title?.Movie == null)
                {
                    if (loop.MenuVisible) { ready = true; break; }
                    using var confirm = new InputEventKey { PhysicalKeycode = Key.Enter, Keycode = Key.Enter, Pressed = true };
                    Input.ActionPress("ui_accept"); loop._Input(confirm); loop._PhysicsProcess(1d / 30);
                    Input.ActionRelease("ui_accept"); confirm.Pressed = false; loop._Input(confirm);
                }
                loop._PhysicsProcess(1d / 30);
                if (tick % 8 == 0 || scenes.IsTransitioning || loop.Paused) await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }
            if (!ready || loop.Campaign != null || tree.CurrentScene is not TitleScreen title || title.Menu.GetChildCount() != 4) throw new Exception("The real title did not reach its native menu without the legacy event state.");
            for (int warm = 0; warm < 64; warm++) { loop.MenuActivity(); loop._PhysicsProcess(1d / 30); }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int tick = 0; tick < 4096; tick++) { loop.MenuActivity(); loop._PhysicsProcess(1d / 30); }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (bytes != 0) throw new Exception("The application title tick allocates managed state: " + bytes);
            for (int frame = 0; frame < 10; frame++) await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (capture != "") { using var image = GetViewport().GetTexture().GetImage(); if (image.SavePng(capture) != Error.Ok) throw new Exception("Cannot save the isolated title capture."); }
            title.Menu.GetNode<Button>("NewGame").EmitSignal(BaseButton.SignalName.Pressed);
            if (loop.Title != null || loop.FieldId != 4 || loop.FieldMovie?.Active != null || loop.Failure != "") throw new Exception("Native New Game did not retire the title and request the original prologue. " + loop.Failure);
            GD.Print("XENO_TYPED_TITLE_APPLICATION_PASS runtime_bytes=", bytes, " native_movies=2 menu=4 legacy_event_state=0 new_game_field=4");
            // Prologue qualification belongs to the field contracts; do not load an unconverted field here.
            tree.Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); tree.Quit(1); }
    }
}
