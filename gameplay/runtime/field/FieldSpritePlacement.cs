// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using Xeno.Disc;

namespace Xeno.Field;

/// <summary>
/// Where 80076ac0 puts a field sprite drawing in VRAM. With clut bank 0 (every field caller) it reads the slot's page
/// origin from the archive's placement table (800b1f78 + slot*8: x, y) and calls 80024524 / 80024294 with CLUT
/// (0x100 + 16 * clut x, 0x1e0 + slot); 80024294 also hands clut x to 8002435c as the palette variant (gp+0x48 -> record
/// +0x3c bits 20..23). Clut banks 1 and 2 (80076d48..80076d9c) place it at (0x280 / 0x2a0, 0x100 + 64 * slot) with CLUT
/// (0x100, 0xe0 / 0xe3 + slot). The draw uploads the variant's palettes to the CLUT (8001db70..8001dc10, when record +0x3c
/// bit 30 is set by 800222bc on a new bank) and every piece samples palette p at (CLUT x + 16p, CLUT y).
/// </summary>
public readonly record struct FieldSpritePlacement(int Member, int Slot, (int X, int Y) Origin, (int X, int Y) Clut, int Variant)
{
    public static FieldSpritePlacement For(FieldArchive archive, in FieldSpriteSetup setup)
    {
        int slot = setup.VramSlot;
        switch (setup.ClutBank)
        {
            case 0:
            {
                if (slot < 0 || slot * 8 + 4 > archive.Raw.Length) throw new InvalidDataException($"Sprite VRAM slot {slot} has no placement row (800b1f78).");
                var origin = (BinaryPrimitives.ReadInt16LittleEndian(archive.Raw[(slot * 8)..]), BinaryPrimitives.ReadInt16LittleEndian(archive.Raw[(slot * 8 + 2)..]));
                return new(setup.BankMember, slot, origin, (0x100 + 16 * setup.ClutX, 0x1e0 + slot), setup.ClutX & 15);
            }
            case 1: return new(setup.BankMember, slot, (0x280, 0x100 + 64 * slot), (0x100, 0xe0 + slot), 0);
            default: return new(setup.BankMember, slot, (0x2a0, 0x100 + 64 * slot), (0x100, 0xe3 + slot), 0);
        }
    }

    /// <summary>The palette upload of the draw (8001dbb4..8001dc10 -> 800251c8, LoadImage): the variant's PaletteCount x 16
    /// words to the CLUT, written through <paramref name="vram"/> so every picture that samples them is decoded again.</summary>
    public void UploadPalettes(SpriteBank bank, PsxVram vram)
    {
        var words = bank.PaletteWords(Variant);
        if (words.Length == 0) return;
        if (Clut.X < 0 || Clut.Y < 0 || Clut.X + words.Length > PsxVram.Width || Clut.Y >= PsxVram.Height) throw new InvalidDataException($"Sprite palettes ({Clut.X},{Clut.Y}) x {words.Length} leave VRAM.");
        vram.Write(Clut.X, Clut.Y, words.Length, 1, words);
    }

    /// <summary>The sheet the decoder samples: page origin, the palettes in VRAM.</summary>
    public SpriteSheet Sheet(PsxVram vram) => new(vram, Origin, null, Clut);
}
