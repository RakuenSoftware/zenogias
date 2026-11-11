using System;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno;

/// <summary>The picture family of the field host: every VRAM call goes to the one word store of the field
/// (<see cref="XenoVramPictures.Words"/>, the VRAM the field loader built), whose live owner decodes the pictures that read
/// a written rectangle again.</summary>
public sealed partial class XenoFieldHost
{
    /// <summary>The field's live VRAM owner (disc path).</summary>
    public XenoVramPictures? Vram { get; init; }
    /// <summary>Directory-4 files by the engine's number (80028470(4, 0) + 800295d8).</summary>
    public Func<int, byte[]>? FieldFile { get; init; }
    private PsxVram Words => (Vram ?? throw new InvalidOperationException("The field has no live VRAM owner.")).Words;

    public FieldPictures Pictures => Field.Pictures;
    public void MoveImage(int x, int y, int width, int height, int dx, int dy) => Words.Move((short)x, (short)y, (short)width, (short)height, dx, dy);
    public void ClearImage(int x, int y, int width, int height, int red, int green, int blue) => Words.Fill(x, y, width, height, red, green, blue);
    public ushort[] StoreImage(int x, int y, int width, int height) => Words.Read(x, y, width, height);
    public void LoadImage(int x, int y, int width, int height, ushort[] words) => Words.Write(x, y, width, height, words);
    public byte[] ReadFieldFile(int number) => (FieldFile ?? throw new InvalidOperationException("The field host reads no disc files.")).Invoke(number);

    /// <summary>80070340: the TIM through the one TIM upload (<see cref="PsxVram.Upload"/>).</summary>
    public void UploadTim(byte[] file, int x, int y, int clutX, int clutY, int clutWidth, int clutHeight)
    {
        var tim = PsxTim.Read(file);
        (int, int)? clutAt = clutY == -1 ? null : (clutX, clutY);
        (int, int)? clutSize = tim.Clut is { } clut && (clutWidth != 0 || clutHeight != 0) ? (clutWidth != 0 ? clutWidth : clut.Width, clutHeight != 0 ? clutHeight : clut.Height) : null;
        Words.Upload(tim, (x, y), clutAt, clutSize);
    }

    private Wol.Engine.World.BackgroundLayer Layer(string resource)
    {
        foreach (var layer in Scene.BackgroundLayers) if (layer.Resource == resource) return layer;
        throw new InvalidOperationException("The disc field has no background layer " + resource + ".");
    }

    /// <summary>
    /// The background words to the engine's background layers, as the field draw reads them (800274cc): fe 80's panorama
    /// is the texels (x, y, width, height) of its depth through palette row (0, palette), decoded from the live VRAM (and
    /// again whenever those words change), turned by its turns word; fe 81's distance (800b0098) and height (800b0094) in
    /// 1/64 units, the height up; fe 82's three colours, the panorama's distance scaling (800b00ae step, 800b00b0 offset,
    /// 1/64) and the gradient's lower anchor (800b00ac / 256).
    /// </summary>
    public void BackgroundPictureChanged(FieldBackgroundChange change)
    {
        var p = Pictures; Godot.Error result;
        switch (change)
        {
            case FieldBackgroundChange.Panorama:
            {
                if (p.PanoramaHeight == 0) return;
                var vram = Vram ?? throw new InvalidOperationException("The field has no live VRAM owner.");
                int x = p.PanoramaX, y = p.PanoramaY, texels = p.PanoramaWidth, height = p.PanoramaHeight, depth = p.PanoramaDepth, clut = p.PanoramaPalette << 6;
                var words = vram.Words; int packing = 4 >> Math.Min(depth, 2);
                var texture = FieldDiscDocument.Texture(words.DecodeSpan(x, y, texels, height, depth, clut));
                var reads = new System.Collections.Generic.List<Godot.Rect2I> { new(x, y, (texels + packing - 1) / packing, height) };
                if (depth < 2) reads.Add(new(0, p.PanoramaPalette, depth == 0 ? 16 : 256, 1));
                vram.Bind(FieldDiscDocument.PanoramaTexture, texture, reads.ToArray(), () => words.DecodeSpan(x, y, texels, height, depth, clut).Pixels);
                var layer = Layer(FieldDiscDocument.PanoramaLayer);
                result = Scene.SetBackgroundPanoramaPicture(layer, texture, new Godot.Vector2(texels, height));
                if (result == Godot.Error.Ok) result = Scene.SetBackgroundPanorama(layer, (short)p.PanoramaTurns);
                break;
            }
            case FieldBackgroundChange.Anchor:
                result = Scene.SetBackgroundAnchor(p.Anchor98 / 64f, -p.Anchor94 / 64f);
                break;
            default:
            {
                foreach (var layer in Scene.BackgroundLayers)
                    if (layer.Mode == Wol.Engine.World.BackgroundMode.Panorama) { layer.DistanceScaleStep = (short)p.GradientAe / 64f; layer.DistanceScaleOffset = (short)p.GradientB0 / 64f; layer.DistanceScaleLevels = 256; layer.DistanceScaleQuantum = 1 / 64f; }
                Godot.Color Band(int at) => new(p.Gradient[at] / 255f, p.Gradient[at + 1] / 255f, p.Gradient[at + 2] / 255f);
                result = Scene.SetBackgroundColors(Layer(FieldDiscDocument.GradientLayer), Band(0), Band(4), Band(8), (short)p.GradientAc / 256f);
                break;
            }
        }
        if (result != Godot.Error.Ok) throw new InvalidOperationException($"Background {change} (800b0080..800b00b2) was refused by the scene: {result}.");
    }
}
