using System.Collections.Generic;

namespace Xeno.Disc;

/// <summary>A particle sprite cut from the shared particle page: size, anchor offset and its texels (u, v) on the page's lower 192 rows.</summary>
public readonly record struct FieldParticleShape(int Width, int Height, int OffsetX, int OffsetY, int U, int V);

/// <summary>Pictures and drawing constants the field scene takes besides its models.</summary>
public static class FieldScenePictures
{
    /// <summary>Shared particle page: page 0x1f (960,256, 4-bit) through CLUT 0x3dd0 (256,247), shared TIM 5 at (960,320).</summary>
    public const int ParticlePage = 31, ParticleClut = 15824;
    /// <summary>Character contact shadow: page 0x5a (640,256, 4-bit, additive) CLUT (256,243), texels (0,224)-(16,240).</summary>
    public const int ShadowPage = 26 | 2 << 5, ShadowClut = 243 * 64 + 16;

    /// <summary>Particle shapes: the field overlay's table at 800af27c (0x18 bytes a shape: half-width and half-height, the
    /// anchor offset, then the four texel corners), which 800a8eac reads to build a particle's quad (corners (offset +-
    /// half) * 16 model units, texels v + 0x40 on the shared particle page). Shape 2 is (32, 32) at (0, 64).</summary>
    public static readonly FieldParticleShape[] ParticleShapes =
    [
        new(64,64,0,0,0,0), new(64,64,0,-64,64,0), new(32,32,0,0,0,64), new(32,32,0,0,32,64), new(32,32,0,0,64,64), new(254,31,256,0,0,96),
        new(16,32,0,-32,224,0), new(16,96,0,-96,240,0), new(96,16,-96,0,240,1), new(64,64,0,0,128,0), new(32,32,0,0,96,64), new(64,64,0,0,0,128),
        new(64,64,0,0,64,128), new(32,32,0,0,128,64), new(32,32,0,0,160,64), new(32,32,0,0,192,0), new(32,32,0,0,192,32), new(64,64,0,-64,128,128),
        new(32,32,0,0,192,64), new(64,64,0,0,192,128), new(16,16,0,0,224,32),
    ];

    /// <summary>
    /// Every picture the scene binds, by name: the model atlases (and whole pages of scrolling models), then the
    /// contact shadow, the particle shapes and the compass art. All are read from the field's VRAM through
    /// <see cref="VramPictureSet"/>, so a write to the words one samples decodes it again.
    /// </summary>
    public static Dictionary<string, RgbaImage> Collect(FieldSceneData data)
    {
        var set = data.Textures;
        set.Picture("actor-shadow", vram => vram.DecodePage(ShadowPage, ShadowClut, 0, 224, 16, 16), VramPictureSet.PageWords(ShadowPage, 0, 224, 16, 16), Clut(ShadowClut, 16));
        var particleWords = VramPictureSet.PageWords(ParticlePage, 0, 64, 256, 192);
        for (int index = 0; index < ParticleShapes.Length; index++)
        {
            var shape = ParticleShapes[index];
            set.Picture("particle-" + index, vram =>
            {
                // Sprite texel coordinates are 8-bit: a shape running past the page edge wraps to its other side (GPU u/v
                // wrap within the 256x256 page).
                var particles = vram.DecodePage(ParticlePage, ParticleClut);
                var image = new RgbaImage(shape.Width, shape.Height);
                for (int row = 0; row < shape.Height; row++)
                    for (int column = 0; column < shape.Width; column++)
                        System.Array.Copy(particles.Pixels, (((shape.V + 64 + row) & 255) * 256 + ((shape.U + column) & 255)) * 4, image.Pixels, (row * shape.Width + column) * 4, 4);
                return image;
            }, particleWords, Clut(ParticleClut, 16));
        }
        var compass = data.Compass;
        set.Picture("compass-dial", compass.Dial.Decode, compass.Dial.Reads);
        set.Picture("compass-letters", vram => compass.Glyphs.Decode(vram).Crop(0, 0, 16, 40), compass.Glyphs.Reads);
        set.Picture("compass-pointer", vram => compass.Glyphs.Decode(vram).Crop(0, 40, 16, 24), compass.Glyphs.Reads);
        set.Picture("compass-shadow", compass.Shadow.Decode, compass.Shadow.Reads);
        var result = new Dictionary<string, RgbaImage>(System.StringComparer.Ordinal);
        foreach (string key in set.Order) result[key] = set.Pictures[key];
        return result;
    }

    private static (int X, int Y, int Width, int Height) Clut(int clut, int colours) => ((clut & 63) * 16, clut >> 6 & 0x3ff, colours, 1);
}
