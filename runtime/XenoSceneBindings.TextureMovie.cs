using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    /// <summary>The field's live-composed VRAM pictures; bound before its programs compile.</summary>
    public XenoVramPictures? Vram { get; init; }
    /// <summary>fe 67 (texture movie), fe cb (stop request) and the waits of fe cc and fe 61 on it.</summary>
    private Func<XenoWorld, XenoPresentation> BindTextureMovie(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args");
        bool awaited = command.TryGetProperty("await", out var wait) && wait.GetBoolean();
        if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A texture movie command has no bound operand.");
        var vram = Vram ?? throw new ArgumentException("The field installs no live-composed VRAM pictures.");
        XenoPresentationAction apply;
        if (type == "textures.movie")
        {
            foreach (var property in args.EnumerateObject())
                if (property.Name is not ("movie" or "file_number" or "sector_offset" or "first_frame" or "frames" or "rectangle")) throw new ArgumentException("Unbound texture movie argument: " + property.Name);
            if (awaited) throw new ArgumentException("A texture movie request does not end the frame.");
            string movie = args.GetProperty("movie").GetString()!; if (!vram.HasMovie(movie)) throw new ArgumentException("Missing installed texture movie: " + movie);
            apply = (XenoWorld _, in PresentationReceipt _) => vram.RequestMovie(movie);
        }
        else if (type == "textures.movie_stop")
        {
            foreach (var property in args.EnumerateObject()) throw new ArgumentException("Unbound texture movie stop argument: " + property.Name);
            if (awaited) throw new ArgumentException("A texture movie stop request completes immediately.");
            apply = (XenoWorld _, in PresentationReceipt _) => vram.StopMovie();
        }
        else
        {
            foreach (var property in args.EnumerateObject()) if (property.Name != "until") throw new ArgumentException("Unbound texture movie wait argument: " + property.Name);
            if (!awaited) throw new ArgumentException("A texture movie wait requires an owned receipt.");
            var until = args.GetProperty("until").GetString() switch { "started" => XenoVramPictures.MovieWait.Started, "stopped" => XenoVramPictures.MovieWait.Stopped, _ => throw new ArgumentException("Invalid texture movie wait.") };
            apply = (XenoWorld _, in PresentationReceipt receipt) => vram.Wait(receipt, until);
        }
        var prepared = new XenoPresentation(apply, OwnsCompletion: awaited); return _ => prepared;
    }
}
