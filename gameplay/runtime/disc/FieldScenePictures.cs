// SPDX-License-Identifier: AGPL-3.0-only
using System.Collections.Generic;

namespace Xeno.Disc;

/// <summary>Pictures and drawing constants the field scene takes besides its models.</summary>
public static class FieldScenePictures
{
    /// <summary>Shared particle page: page 0x1f (960,256, 4-bit) through CLUT 0x3dd0 (256,247), shared TIM 5 at (960,320).</summary>
    public const int ParticlePage = 31, ParticleClut = 15824;
    /// <summary>The particle page's picture name.</summary>
    public const string ParticlePicture = "particle-page";
    /// <summary>Character contact shadow: page 0x5a (640,256, 4-bit, additive) CLUT (256,243), texels (0,224)-(16,240).</summary>
    public const int ShadowPage = 26 | 2 << 5, ShadowClut = 243 * 64 + 16;

    /// <summary>
    /// Every picture the scene binds, by name: the model atlases (and whole pages of scrolling models), then the
    /// contact shadow, the particle page and the compass art. All are read from the field's VRAM through
    /// <see cref="VramPictureSet"/>, so a write to the words one samples decodes it again.
    /// </summary>
    public static Dictionary<string, RgbaImage> Collect(FieldSceneData data)
    {
        var set = data.Textures;
        set.Picture("actor-shadow", vram => vram.DecodePage(ShadowPage, ShadowClut, 0, 224, 16, 16), VramPictureSet.PageWords(ShadowPage, 0, 224, 16, 16), Clut(ShadowClut, 16));
        // The particle page as one picture: every particle packet (800a8eac) samples page (960, 256) 4-bit through CLUT
        // (256, 247) at the texels of its shape (FieldParticleGroups), and the particle draw maps them on it.
        set.Picture(ParticlePicture, vram => vram.DecodePage(ParticlePage, ParticleClut), VramPictureSet.PageWords(ParticlePage, 0, 0, 256, 256), Clut(ParticleClut, 16));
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
