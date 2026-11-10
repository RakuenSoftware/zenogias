using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    /// <summary>Installed palette rows of the loaded field; bound before its programs compile.</summary>
    public XenoPaletteFades? PaletteFades { get; init; }
    /// <summary>Source walkmesh material words for the controlled body's layer selection.</summary>
    public XenoWalkLayers? WalkLayers { get; init; }
    /// <summary>The fe d4 screen sprite block, once a script of this field binds it. Presentation, so it stays off the typed field state.</summary>
    public XenoScreenSprites? ScreenSprites { get; private set; }

    private Func<XenoWorld, long> SpriteOperand(JsonElement command, string name)
    {
        if (command.TryGetProperty("args_from", out var operands) && operands.TryGetProperty(name, out var path)) return IntegerPath(path);
        return IntegerLiteral(command.GetProperty("args").GetProperty(name));
    }
    /// <summary>fe d4: the 33-entry screen sprite block.</summary>
    private Func<XenoWorld, XenoPresentation> BindScreenSprites(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args");
        if (command.TryGetProperty("await", out var awaited) && awaited.GetBoolean()) throw new ArgumentException("A screen sprite change completes immediately.");
        bool bound = command.TryGetProperty("args_from", out var operands);
        foreach (var property in args.EnumerateObject())
        {
            bool accepted = type switch
            {
                "screen.sprites" => property.Name == "active", "screen.sprite" => property.Name is "sprite" or "x" or "y" or "offset",
                _ => property.Name is "sprite" or "red" or "green" or "blue"
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        if (bound) foreach (var property in operands.EnumerateObject())
            if (type == "screen.sprites" || !(property.Name == "sprite" || (type == "screen.sprite" ? property.Name is "x" or "y" : property.Name is "red" or "green" or "blue"))) throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
        var sprites = ScreenSprites ??= new XenoScreenSprites(_scene); XenoPresentationAction apply;
        if (type == "screen.sprites")
        {
            bool active = args.GetProperty("active").GetBoolean();
            apply = (XenoWorld _, in PresentationReceipt _) => sprites.SetActive(active);
        }
        else if (type == "screen.sprite")
        {
            var sprite = SpriteOperand(command, "sprite"); var x = SpriteOperand(command, "x"); var y = SpriteOperand(command, "y");
            var authored = args.GetProperty("offset"); if (authored.GetArrayLength() != 2) throw new ArgumentException("A screen sprite offset needs two coordinates.");
            var offset = new Vector2(authored[0].GetInt32(), authored[1].GetInt32());
            apply = (XenoWorld world, in PresentationReceipt _) => sprites.Draw(sprite(world), x(world), y(world), offset);
        }
        else
        {
            var sprite = SpriteOperand(command, "sprite"); var red = SpriteOperand(command, "red"); var green = SpriteOperand(command, "green"); var blue = SpriteOperand(command, "blue");
            apply = (XenoWorld world, in PresentationReceipt _) => sprites.SetColor(sprite(world), red(world), green(world), blue(world));
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
    /// <summary>Installed texture copy regions of the loaded field; bound before its programs compile.</summary>
    public XenoTextureRegions? TextureRegions { get; init; }
    /// <summary>Installed screen pictures of the loaded field; bound before its programs compile.</summary>
    public XenoScreenPicture? ScreenPicture { get; init; }
    /// <summary>fe 77 to (704,256), fe 9d and fe 9c: the full-screen picture.</summary>
    private Func<XenoWorld, XenoPresentation> BindScreenPicture(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args");
        if (command.TryGetProperty("await", out var awaited) && awaited.GetBoolean()) throw new ArgumentException("A screen picture request completes immediately.");
        if (command.TryGetProperty("args_from", out _)) throw new ArgumentException("A screen picture request has no bound operand.");
        foreach (var property in args.EnumerateObject())
            if (!(type == "screen.picture.load" ? property.Name == "picture" : property.Name is "mode" or "ticks")) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        var picture = ScreenPicture ?? throw new ArgumentException("The field has no installed screen picture.");
        XenoPresentationAction apply;
        if (type == "screen.picture.load")
        {
            string name = args.GetProperty("picture").GetString()!; if (!picture.Has(name)) throw new ArgumentException("Missing installed screen picture: " + name);
            apply = (XenoWorld _, in PresentationReceipt _) => picture.Upload(name);
        }
        else
        {
            int mode = args.GetProperty("mode").GetString() switch { "in" => 3, "out" => 2, "dissolve" => 1, _ => throw new ArgumentException("Invalid screen picture mode.") };
            if (mode == 1 && !picture.Captures) throw new ArgumentException("The field does not install the displayed-frame picture.");
            int ticks = args.GetProperty("ticks").GetInt32(); if (ticks <= 0) throw new ArgumentException("A screen picture fade needs a duration.");
            apply = (XenoWorld _, in PresentationReceipt _) => picture.Request(mode, ticks);
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
    /// <summary>fe dd: capture, scale and release palette rows of the installed textures.</summary>
    private Func<XenoWorld, XenoPresentation> BindPaletteFade(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args");
        if (command.TryGetProperty("await", out var awaited) && awaited.GetBoolean()) throw new ArgumentException("A palette change completes immediately.");
        bool bound = command.TryGetProperty("args_from", out var operands);
        foreach (var property in args.EnumerateObject())
        {
            bool accepted = type switch { "textures.palette.capture" => property.Name is "row" or "rows", "textures.palette.fade" => property.Name is "row" or "factor", _ => false };
            if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        if (bound) foreach (var property in operands.EnumerateObject())
            if (type != "textures.palette.fade" || property.Name != "factor") throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
        XenoPresentationAction apply;
        // Retail frees the two buffers; the uploaded rows keep their last palette.
        if (type == "textures.palette.release") apply = static (XenoWorld _, in PresentationReceipt _) => Error.Ok;
        else
        {
            var fades = PaletteFades ?? throw new ArgumentException("The field has no installed palette rows.");
            int row = args.GetProperty("row").GetInt32();
            if (type == "textures.palette.capture")
            {
                int rows = args.GetProperty("rows").GetInt32();
                apply = (XenoWorld _, in PresentationReceipt _) => fades.Capture(row, rows);
            }
            else
            {
                Func<XenoWorld, long> factor = bound && operands.TryGetProperty("factor", out var path) ? IntegerPath(path) : IntegerLiteral(args.GetProperty("factor"));
                apply = (XenoWorld world, in PresentationReceipt _) => fades.Fade(row, factor(world));
            }
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
}
