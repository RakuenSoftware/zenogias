// SPDX-License-Identifier: AGPL-3.0-only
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
    /// <summary>The disc's directory table (sector 40, <see cref="Xeno.Disc.XenoDisc.Directories"/>).</summary>
    public System.Collections.Generic.IReadOnlyList<short>? Directories { get; set; }
    public int DirectoryWord(int index) => (Directories ?? throw new InvalidOperationException("The field host has no disc directory table."))[index] & 0xffff;
    public byte[] ReadFieldFile(int number) => (FieldFile ?? throw new InvalidOperationException("The field host reads no disc files.")).Invoke(number);

    /// <summary>80070340: the TIM through the one TIM upload (<see cref="PsxVram.Upload"/>).</summary>
    public void UploadTim(byte[] file, int x, int y, int clutX, int clutY, int clutWidth, int clutHeight)
    {
        var tim = PsxTim.Read(file);
        (int, int)? clutAt = clutY == -1 ? null : (clutX, clutY);
        (int, int)? clutSize = tim.Clut is { } clut && (clutWidth != 0 || clutHeight != 0) ? (clutWidth != 0 ? clutWidth : clut.Width, clutHeight != 0 ? clutHeight : clut.Height) : null;
        Words.Upload(tim, (x, y), clutAt, clutSize);
    }

    /// <summary>The field as decoded at load (source models, picture set) and the textures the scene loaded by name.</summary>
    public FieldSceneData? SceneData { get; init; }
    public Godot.Collections.Dictionary? SceneTextures { get; init; }
    private readonly System.Collections.Generic.Dictionary<int, Wol.Engine.World.ModelInstance> _scrolling = new();

    /// <summary>
    /// fe 1b: a model whose texels scroll draws whole texture pages. The first shift rebuilds the actor's model from its
    /// source with whole pages (<see cref="FieldModelMeshes.Build"/>, every new page picture bound to the live VRAM owner)
    /// and prepares it for page-periodic texture coordinates; every shift then moves them by (du, dv) / 256 of a page.
    /// </summary>
    public void ShiftModelTexture(int actor, int du, int dv)
    {
        if (!_scrolling.TryGetValue(actor, out var model))
        {
            var data = SceneData ?? throw new InvalidOperationException("fe 1b needs the field's decoded models.");
            var textures = SceneTextures ?? throw new InvalidOperationException("fe 1b needs the field's loaded textures.");
            var vram = Vram ?? throw new InvalidOperationException("The field has no live VRAM owner.");
            var row = data.Objects.Find(o => o.Id == actor) ?? throw new InvalidOperationException($"fe 1b: actor {actor} has no object row.");
            if (row.Sprite || row.Model < 0 || row.Model >= data.SourceModels.Length) throw new InvalidOperationException($"fe 1b: actor {actor} draws no model (8008b5d4 shifts model primitives).");
            int before = data.Textures.Order.Count;
            var mesh = FieldModelMeshes.Build(data.SourceModels[row.Model], data.Textures, fullPages: true, lighting: new Xeno.Disc.FieldLighting(data.View), unwrittenColour: (row.Flags & 0xc) == 0, litBuild: (row.Flags & 0xc) != 0);
            foreach (var block in mesh.Blocks) foreach (var group in block.Groups) group.Cull ??= "front";
            foreach (string key in data.Textures.Order.GetRange(before, data.Textures.Order.Count - before))
            {
                var texture = FieldDiscDocument.Texture(data.Textures.Pictures[key]); textures[key] = texture;
                var reads = new System.Collections.Generic.List<Godot.Rect2I>(); foreach (var (x, y, w, h) in data.Textures.Reads(key)) reads.Add(new(x, y, w, h));
                string name = key; vram.Bind(name, texture, reads.ToArray(), () => data.Textures.Render(name).Pixels);
            }
            int index = Scene.ModelMeshes.Count;
            var loaded = Scene.LoadModels(FieldDiscDocument.Models([mesh], null), textures);
            if (loaded != Godot.Error.Ok) throw new InvalidOperationException($"fe 1b: actor {actor}'s whole-page model did not load: {loaded}.");
            string id = actor.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var replaced = Scene.ReplaceModelMesh(id, Scene.ModelMeshes[index]);
            if (replaced != Godot.Error.Ok) throw new InvalidOperationException($"fe 1b: actor {actor}'s model cannot draw whole pages ({replaced}).");
            if (Scene.PrepareModelStyle(id, out var prepared) != Godot.Error.Ok || prepared == null || prepared.PrepareTextureCoordinates(Godot.Vector2.One) != Godot.Error.Ok)
                throw new InvalidOperationException($"fe 1b: actor {actor}'s model texture coordinates cannot scroll by whole pages.");
            _scrolling[actor] = model = prepared;
            Godot.GD.Print($"XENO_UV_SHIFT actor={actor} model={row.Model} whole_pages={data.Textures.Order.Count - before} first=({(sbyte)du},{(sbyte)dv})");
        }
        var shifted = model.TranslateTextureCoordinates(new Godot.Vector2((sbyte)du / 256f, (sbyte)dv / 256f));
        if (shifted != Godot.Error.Ok) throw new InvalidOperationException($"fe 1b: actor {actor}'s texture shift ({(sbyte)du}, {(sbyte)dv}) was refused: {shifted}.");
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
