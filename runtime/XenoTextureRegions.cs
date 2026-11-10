using Godot;
using System;
using System.Collections.Generic;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>Texture copies (e1) that are not one whole replaced picture.
/// A picture that several independently written VRAM rectangles share holds the last copy made to each
/// rectangle, so a patch is the pixels its rectangle can change and is drawn into the live picture, which
/// every material already samples. A copy over the picture a strip animation scrolls replaces what that
/// animation draws from.</summary>
public sealed class XenoTextureRegions
{
    private sealed class Picture { public required ImageTexture Texture; public required Image Pixels; public Image.Format Format; public bool Mipmaps, Changed; }
    private readonly record struct Region(Picture Target, Image Source, Image Cover, Vector2I Position);
    private readonly Dictionary<string, Region[]> _patches = new();
    private readonly Dictionary<Texture2D, Picture> _pictures = new();
    private readonly record struct StripSource(string Animation, string Texture, Texture2D Source);
    private readonly Dictionary<string, StripSource[]> _strips = new();
    private readonly Wol.Engine.World.FieldScene _scene;
    private XenoTextureRegions(Wol.Engine.World.FieldScene scene) { _scene = scene; }
    /// <summary>Bind the installed regions and strip pictures of a field to its loaded pictures.</summary>
    public static XenoTextureRegions? Load(Wol.Engine.World.FieldScene scene, GDictionary document, GDictionary textures)
    {
        bool drawn = document.TryGetValue("texture_regions", out var source), scrolled = document.TryGetValue("texture_strip_sources", out var stripSource);
        if (!drawn && !scrolled) return null;
        var regions = new XenoTextureRegions(scene); var images = new Dictionary<string, Image>();
        if (scrolled)
        {
            using var sources = stripSource.AsGodotDictionary();
            foreach (var patch in sources)
            {
                using var list = patch.Value.AsGodotArray(); var bound = new StripSource[list.Count];
                for (int index = 0; index < bound.Length; index++)
                {
                    using var entry = list[index].AsGodotDictionary(); string texture = entry["texture"].AsString();
                    if (scene.TextureStripTexture(texture) == null || !textures.TryGetValue(entry["source"], out var resource) || resource.AsGodotObject() is not Texture2D picture) throw new ArgumentException("A strip picture names a missing texture: " + entry["source"].AsString());
                    bound[index] = new(entry["animation"].AsString(), texture, picture);
                }
                regions._strips.Add(patch.Key.AsString(), bound);
            }
        }
        if (!drawn) return regions;
        using var patches = source.AsGodotDictionary();
        Image Pixels(Variant name)
        {
            string key = name.AsString(); if (images.TryGetValue(key, out var known)) return known;
            if (!textures.TryGetValue(name, out var resource) || resource.AsGodotObject() is not Texture2D texture) throw new ArgumentException("A texture region names a missing picture: " + key);
            var image = texture.GetImage(); if (image.HasMipmaps()) image.ClearMipmaps(); image.Convert(Image.Format.Rgba8); images.Add(key, image); return image;
        }
        foreach (var patch in patches)
        {
            using var list = patch.Value.AsGodotArray(); var bound = new Region[list.Count];
            for (int index = 0; index < bound.Length; index++)
            {
                using var entry = list[index].AsGodotDictionary();
                if (!textures.TryGetValue(entry["texture"], out var resource) || resource.AsGodotObject() is not ImageTexture texture) throw new ArgumentException("A texture region names a missing target: " + entry["texture"].AsString());
                if (!regions._pictures.TryGetValue(texture, out var target))
                {
                    var pixels = texture.GetImage(); bool mipmaps = pixels.HasMipmaps(); var format = pixels.GetFormat(); if (mipmaps) pixels.ClearMipmaps(); pixels.Convert(Image.Format.Rgba8);
                    target = new Picture { Texture = texture, Pixels = pixels, Format = format, Mipmaps = mipmaps }; regions._pictures.Add(texture, target);
                }
                Image image = Pixels(entry["image"]), cover = Pixels(entry["mask"]); using var position = entry["position"].AsGodotArray(); var origin = new Vector2I(position[0].AsInt32(), position[1].AsInt32());
                if (image.GetSize() != cover.GetSize() || origin.X < 0 || origin.Y < 0 || origin.X + image.GetWidth() > target.Pixels.GetWidth() || origin.Y + image.GetHeight() > target.Pixels.GetHeight()) throw new ArgumentException("A texture region lies outside its picture.");
                bound[index] = new(target, image, cover, origin);
            }
            regions._patches.Add(patch.Key.AsString(), bound);
        }
        return regions;
    }
    /// <summary>Draw the regions of one patch; a patch without regions changes nothing here.</summary>
    public Error Apply(string patch)
    {
        if (_strips.TryGetValue(patch, out var sources))
            foreach (var strip in sources) { var replaced = _scene.SetTextureStripSource(strip.Animation, strip.Texture, strip.Source); if (replaced != Error.Ok) return replaced; }
        if (!_patches.TryGetValue(patch, out var regions)) return Error.Ok;
        foreach (var region in regions)
        {
            region.Target.Pixels.BlitRectMask(region.Source, region.Cover, new(Vector2I.Zero, region.Source.GetSize()), region.Position); region.Target.Changed = true;
        }
        foreach (var region in regions)
        {
            var target = region.Target; if (!target.Changed) continue; target.Changed = false;
            // The loaded texture keeps its own format and mipmap chain.
            using var drawn = (Image)target.Pixels.Duplicate(); if (drawn.GetFormat() != target.Format) drawn.Convert(target.Format);
            if (target.Mipmaps && drawn.GenerateMipmaps() != Error.Ok) return Error.Failed;
            target.Texture.Update(drawn);
        }
        return Error.Ok;
    }
    /// <summary>The pixels now in a picture this field draws into, or null.</summary>
    public Image? Pixels(Texture2D texture) => _pictures.TryGetValue(texture, out var picture) ? picture.Pixels : null;
}
