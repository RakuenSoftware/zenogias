using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Disc;

/// <summary>
/// The load screen's pictures (menu request 2, module 7 over the title field) from the kernel menu bundle
/// (<see cref="MenuBundleGlyphs"/>): the labels New Game 0x123, Continue 0x124 and Sound 0x125, the cursor 0x108 and the
/// orb 0x109 / selected orb 0x116. The added Settings entry (not in retail) is spelled with the bundle's own menu alphabet
/// (glyphs 10..35 'A'..'Z', 36..61 'a'..'z'), each letter cropped to its inked columns. Reference:
/// asset_pipeline/title_menu.py.
/// </summary>
public static class TitleMenuSource
{
    public static readonly (string Key, int Glyph)[] Glyphs = [("new_game", 0x123), ("continue", 0x124), ("sound", 0x125), ("cursor", 0x108), ("orb", 0x109), ("orb_selected", 0x116)];
    public const string SettingsWord = "Settings";

    public static Dictionary<string, RgbaImage> Load(XenoDisc disc)
    {
        var menu = MenuBundleGlyphs.Load(disc, "title.ui.");
        var result = new Dictionary<string, RgbaImage>(StringComparer.Ordinal);
        foreach (var (key, glyph) in Glyphs) result[key] = menu.Picture(glyph).Image;
        result["settings"] = Word(menu, SettingsWord);
        return result;
    }

    /// <summary><paramref name="word"/> in the bundle's menu alphabet, letters side by side over their inked columns.</summary>
    public static RgbaImage Word(MenuBundleGlyphs menu, string word)
    {
        var letters = new List<RgbaImage>();
        foreach (char c in word)
        {
            if (!char.IsAsciiLetter(c)) throw new ArgumentException($"The menu alphabet has no glyph for '{c}'.", nameof(word));
            var image = menu.Picture(char.IsAsciiLetterUpper(c) ? 10 + c - 'A' : 36 + c - 'a').Image;
            int left = image.Width, right = -1;
            for (int x = 0; x < image.Width; x++)
                for (int y = 0; y < image.Height; y++)
                    if (image.Pixels[(y * image.Width + x) * 4 + 3] != 0) { left = Math.Min(left, x); right = Math.Max(right, x); }
            if (right < 0) throw new InvalidOperationException($"The menu glyph for '{c}' is blank.");
            // The converter crops to the inked box plus one column on the right.
            int width = right + 2 - left;
            var cropped = new RgbaImage(width, image.Height); cropped.Paste(image, -left, 0);
            letters.Add(cropped);
        }
        var label = new RgbaImage(letters.Sum(l => l.Width), letters.Max(l => l.Height));
        int at = 0;
        foreach (var letter in letters) { label.Paste(letter, at, 0); at += letter.Width; }
        return label;
    }
}
