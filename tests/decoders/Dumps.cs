// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Decoders.Tests;

public static partial class Program
{
    public static void WriteImage(string path, RgbaImage image)
    {
        using var stream = File.Create(path);
        stream.Write(BitConverter.GetBytes(image.Width)); stream.Write(BitConverter.GetBytes(image.Height)); stream.Write(image.Pixels);
    }

    static void DumpSprite(XenoDisc disc, string name, string output)
    {
        var source = SpriteSources(disc).First(item => item.Name == name);
        var bank = new SpriteBank(source.Data());
        Directory.CreateDirectory(output);
        var presentation = source.Kind == "field-special" ? new SpritePresentation(Layering: SpriteLayering.FieldSpecial) : new SpritePresentation();
        var result = SpriteCharacterDefinition.Build(bank, source.Host, null, bank.SheetPictures ? source.Sheet!() : null, 0, presentation);
        File.WriteAllText(Path.Combine(output, "character.json"), JsonSerializer.Serialize(result.Definition));
        foreach (var (number, frame) in result.Frames) WriteImage(Path.Combine(output, $"frame-{number:D3}.rgba"), frame.Image);
        foreach (var (number, layers) in result.Layers) for (int index = 0; index < layers.Length; index++) WriteImage(Path.Combine(output, $"frame-{number:D3}-layer-{index}.rgba"), layers[index]);
        Console.WriteLine($"{name}: {result.Frames.Count} frames, {((Dictionary<string, object?>)result.Definition["animations"]!).Count} clips");
    }
}
