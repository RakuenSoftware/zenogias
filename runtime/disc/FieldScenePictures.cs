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

    /// <summary>Particle shapes; dimensions and UVs per Noah field/particles/particles.cpp (MIT).</summary>
    public static readonly FieldParticleShape[] ParticleShapes =
    [
        new(64,64,0,0,0,0), new(64,64,0,-64,64,0), new(64,64,0,-64,64,0), new(32,32,0,0,32,64), new(32,32,0,0,64,64), new(254,31,256,0,0,96),
        new(16,32,0,-32,224,0), new(16,96,0,-96,240,0), new(96,16,-96,0,240,1), new(64,64,0,0,128,0), new(32,32,0,0,96,64), new(64,64,0,0,0,128),
        new(64,64,0,0,64,128), new(32,32,0,0,128,64), new(32,32,0,0,160,64), new(32,32,0,0,192,0), new(32,32,0,0,192,32), new(64,64,0,-64,128,128),
        new(32,32,0,0,192,64), new(64,64,0,0,192,128), new(16,16,0,0,224,32),
    ];

    /// <summary>
    /// Every picture the scene binds, by name: the model atlases (and whole pages of scrolling models), then the
    /// contact shadow, the particle shapes and the compass art.
    /// </summary>
    public static Dictionary<string, RgbaImage> Collect(FieldSceneData data)
    {
        var result = new Dictionary<string, RgbaImage>(System.StringComparer.Ordinal);
        foreach (string key in data.Textures.Order) result[key] = data.Textures.Pictures[key];
        result["actor-shadow"] = data.Vram.DecodePage(ShadowPage, ShadowClut).Crop(0, 224, 16, 16);
        var particles = data.Vram.DecodePage(ParticlePage, ParticleClut);
        for (int index = 0; index < ParticleShapes.Length; index++)
        {
            var shape = ParticleShapes[index];
            // Sprite texel coordinates are 8-bit: a shape running past the page edge wraps to its other side (GPU u/v
            // wrap within the 256x256 page).
            var image = new RgbaImage(shape.Width, shape.Height);
            for (int row = 0; row < shape.Height; row++)
                for (int column = 0; column < shape.Width; column++)
                    System.Array.Copy(particles.Pixels, (((shape.V + 64 + row) & 255) * 256 + ((shape.U + column) & 255)) * 4, image.Pixels, (row * shape.Width + column) * 4, 4);
            result["particle-" + index] = image;
        }
        result["compass-dial"] = data.Compass.Dial; result["compass-letters"] = data.Compass.Letters;
        result["compass-pointer"] = data.Compass.Pointer; result["compass-shadow"] = data.Compass.Shadow;
        return result;
    }
}
