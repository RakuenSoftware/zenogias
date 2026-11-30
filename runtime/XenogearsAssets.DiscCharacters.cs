// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.Display;
using Xeno.Disc;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

public partial class XenogearsAssets
{
    /// <summary>
    /// A drawing bank decoded from the disc at load time, in the same { definition, images } shape as <see cref="CharacterContent(string)"/>,
    /// so every existing consumer (<c>CharacterAsset.Load</c> in the field and battle views) takes it unchanged. One decoder serves
    /// field, battle and world-map banks; <paramref name="host"/> picks the sprite VM.
    /// </summary>
    /// <param name="live">When given, every frame picture is bound to this VRAM owner under <paramref name="name"/>: a write
    /// to the words a frame sampled (<see cref="SpriteFrame.Reads"/>) composes it again from <paramref name="sheet"/>.</param>
    public GDictionary CharacterContent(SpriteBank bank, SpriteHost host, IEnumerable<int>? animations = null, SpriteSheet? sheet = null, int variant = 0, SpritePresentation? presentation = null, Action<SpriteCharacterDefinition.Result>? extend = null, XenoVramPictures? live = null, string name = "")
    {
        var (definition, pictures) = CharacterDrawing(bank, host, animations, sheet, variant, presentation, extend, live, name);
        var images = new GDictionary(); foreach (var (key, texture) in pictures) images[key] = texture;
        return new GDictionary { ["definition"] = ToVariant(definition), ["images"] = images };
    }

    /// <summary>The same drawing bank as the plain tree and pictures <c>CharacterAsset.Load</c> reads directly (no Godot
    /// container is built: the field's and battle's banks hold thousands of held clips).</summary>
    public (Dictionary<string, object?> Definition, Dictionary<string, Texture2D> Images) CharacterDrawing(SpriteBank bank, SpriteHost host, IEnumerable<int>? animations = null, SpriteSheet? sheet = null, int variant = 0, SpritePresentation? presentation = null, Action<SpriteCharacterDefinition.Result>? extend = null, XenoVramPictures? live = null, string name = "")
    {
        var timing = LoadTimings.Measure("sprite_build");
        var built = SpriteCharacterDefinition.Build(bank, host, animations, sheet, variant, presentation);
        extend?.Invoke(built);
        timing.Dispose(); timing = LoadTimings.Measure("sprite_textures");
        var images = new Dictionary<string, Texture2D>(); var scaling = SpriteScaling;
        void Bind(string key, ImageTexture texture, SpriteFrame frame, Func<SpriteFrame, RgbaImage> picture)
        {
            if (live == null || frame.Reads.Count == 0) return;
            var reads = new Rect2I[frame.Reads.Count]; for (int index = 0; index < reads.Length; index++) { var (x, y, w, h) = frame.Reads[index]; reads[index] = new(x, y, w, h); }
            int number = frame.Number;
            live.Bind($"{name}.{key}", texture, reads, () => Pixels(picture(bank.Frame(number, sheet, variant)), scaling), Image.Format.Rgba8, false);
        }
        // Every picture is enlarged on the worker pool (pure texels); the calling (main) thread makes the textures.
        var pictures = new List<(string Key, RgbaImage Picture, SpriteFrame Frame, Func<SpriteFrame, RgbaImage>? Live)>();
        foreach (var (number, frame) in built.Frames) pictures.Add((number.ToString(), frame.Image, frame, static composed => composed.Image));
        foreach (var (number, layers) in built.Layers)
            for (int index = 0; index < layers.Length; index++)
            {
                Func<SpriteFrame, RgbaImage>? redraw = null;
                if (number != 0 && presentation?.Layering is { } layering) { int mask = layering.Layers[index].SubgroupMask; redraw = composed => composed.Layer(mask); }
                pictures.Add(($"{number}.layer.{index}", layers[index], redraw == null ? null! : built.Frames[number], redraw));
            }
        // Only the enlargement runs on the workers (plain byte arrays, no Godot object); every Image and ImageTexture is made
        // here on the calling (main) thread, in order, and bound in order.
        var scaled = new (byte[] Rgba, int Width, int Height)[pictures.Count];
        System.Threading.Tasks.Parallel.For(0, pictures.Count, index =>
        {
            var picture = pictures[index].Picture;
            byte[] rgba = scaling.ApplyRgba(picture.Pixels, picture.Width, picture.Height, out int width, out int height);
            scaled[index] = (rgba, width, height);
        });
        for (int index = 0; index < pictures.Count; index++)
        {
            var (key, _, frame, redraw) = pictures[index]; var (rgba, width, height) = scaled[index];
            using var image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, rgba);
            var texture = ImageTexture.CreateFromImage(image);
            images[key] = texture;
            if (redraw != null) Bind(key, texture, frame, redraw);
        }
        timing.Dispose();
        return (built.Definition, images);
    }

    /// <summary>The RGBA8 texels of <paramref name="picture"/> at the sprite scaling (the same texels a drawing's texture holds).</summary>
    private static byte[] Pixels(RgbaImage picture, TextureScaling scaling)
    {
        return scaling.ApplyRgba(picture.Pixels, picture.Width, picture.Height, out _, out _);
    }

    /// <summary>The decoder's plain tree (dictionaries, lists, numbers, strings, booleans) as Godot containers.</summary>
    public static Variant ToVariant(object? value) => value switch
    {
        null => default,
        bool flag => flag,
        int number => number,
        long number => number,
        double number => number,
        float number => number,
        string text => text,
        IDictionary<string, object?> map => ToDictionary(map),
        System.Collections.IEnumerable list => ToArray(list),
        _ => throw new ArgumentException($"Unsupported decoded value {value.GetType().Name}."),
    };

    private static GDictionary ToDictionary(IDictionary<string, object?> map)
    {
        var result = new GDictionary(); foreach (var (key, item) in map) result[key] = ToVariant(item); return result;
    }

    private static GArray ToArray(System.Collections.IEnumerable list)
    {
        var result = new GArray(); foreach (var item in list) result.Add(ToVariant(item)); return result;
    }

    /// <summary>The dialogue font decoded from the disc, through the same <c>BitmapFontAsset.Load</c> as <see cref="FontAsset(string)"/>.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<XenoDisc, Dictionary<int, Font>> _dialogueFonts = new();
    /// <summary>The disc's dialogue font as an engine font at the current text scaling, built once per disc and scaling
    /// (every field and battle draws with it; nothing changes it).</summary>
    public Font DialogueFont(XenoDisc disc)
    {
        var fonts = _dialogueFonts.GetValue(disc, static _ => new());
        int factor = TextScaling.Factor * 2 + (TextScaling.Smooth ? 1 : 0);
        if (!fonts.TryGetValue(factor, out var font)) fonts[factor] = font = FontAsset(XenoFont.Load(disc));
        return font;
    }

    public Font FontAsset(XenoFont font)
    {
        var atlas = font.Atlas();
        using var image = Image.CreateFromData(atlas.Width, atlas.Height, false, Image.Format.Rgba8, atlas.Pixels);
        using var definition = System.Text.Json.JsonDocument.Parse(font.DefinitionJson());
        return Wol.Engine.Ui.BitmapFontAsset.Load(definition.RootElement, image, TextScaling.Factor);
    }

    /// <summary>A decoded message as the engine's dialogue message (the same <c>DialogueMessage.Load</c> installed text used).
    /// Name controls (0f 05 n, n &lt; 0x80) are resolved when the message block is decoded, from the campaign's name table.</summary>
    public static Wol.Engine.World.DialogueMessage Dialogue(TextMessage message)
    {
        using var stream = new System.IO.MemoryStream();
        using (var writer = new System.Text.Json.Utf8JsonWriter(stream)) XenoTextJson.Write(writer, message);
        using var document = System.Text.Json.JsonDocument.Parse(stream.ToArray());
        return Wol.Engine.World.DialogueMessage.Load(document.RootElement);
    }

    /// <summary>The campaign's name for name control 0f 05 n (80034260): n &lt; 0x80 is name slot n (the entered name, else the
    /// kernel's, directory 16 file 1); n &gt;= 0x80 indexes party slot n - 0x80 via <see cref="XenoWorld.PartyIdentity"/>
    /// (8006f2e8, matching <see cref="Xeno.Field.FieldTextWindow"/>).</summary>
    public static Func<int, string?> NameResolver(XenoWorld world, string[] kernelNames) => slot =>
    {
        if (slot >= 0x80) slot = world.PartyIdentity(slot - 0x80);
        return (uint)slot < 0x80 && slot < kernelNames.Length ? world.Names.Resolve(slot, kernelNames[slot]) : null;
    };
}
