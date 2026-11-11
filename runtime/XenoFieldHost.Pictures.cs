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

    public void BackgroundPictureChanged() => throw new NotSupportedException($"Background words (fe 80 / fe 81 / fe 82, 800b0080..800b00b2) have no disc-path panorama yet.");
}
