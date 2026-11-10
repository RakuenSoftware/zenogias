using Godot;
using System;
using Wol.Engine.World;

namespace Xeno;

// The drawings are scene nodes, so the field's reference to them is declared beside them: the
// scene-free field state compiles without Godot in the domain contracts.
public sealed partial class XenoFieldState
{
    /// <summary>The fe d4 screen sprite block, once a script of this field uses it.</summary>
    public XenoScreenSprites? ScreenSprites;
}

/// <summary>The field's 33 script-drawn screen sprites (fe d4): one pointer and 32 markers.
/// A sprite is on screen only for the source tick whose script drew it.</summary>
public sealed class XenoScreenSprites
{
    public const string Key = "field.sprites";
    public const int Count = 33;
    private readonly FieldScene _scene;
    private readonly TextureRect[] _drawings = new TextureRect[Count];
    private ulong _drawn;
    public bool Active { get; private set; }
    public XenoScreenSprites(FieldScene scene)
    {
        if (!scene.ScreenQuads.TryGetValue(Key, out var display) || display.Drawings.Count != Count) throw new ArgumentException("The field has no installed screen sprites.");
        _scene = scene; for (int index = 0; index < Count; index++) _drawings[index] = display.Drawings[index];
    }
    /// <summary>Mode 0 rebuilds every sprite at (160,112) in neutral grey; mode 2 frees the block.</summary>
    public Error SetActive(bool active)
    {
        Active = active; _drawn = 0;
        if (!active) { _scene.HideScreenQuads(Key); return Error.Ok; }
        foreach (var drawing in _drawings) { drawing.Visible = false; drawing.Position = new(160, 112); drawing.Modulate = Colors.White; }
        return _scene.ShowScreenQuads(Key);
    }
    /// <summary>Mode 1: place the sprite and queue it for this tick. Retail draws from freed memory once the block is released; nothing is shown here.</summary>
    public Error Draw(long sprite, long x, long y, Vector2 offset)
    {
        if ((ulong)sprite >= Count) return Error.InvalidParameter;
        if (!Active) return Error.Ok;
        _drawings[sprite].Position = new((short)(x + (long)offset.X), (short)(y + (long)offset.Y)); _drawn |= 1UL << (int)sprite; return Error.Ok;
    }
    /// <summary>Mode 3: the SPRT colour bytes modulate the texel, 0x80 being neutral.</summary>
    public Error SetColor(long sprite, long red, long green, long blue)
    {
        if ((ulong)sprite >= Count) return Error.InvalidParameter;
        if (Active) _drawings[sprite].Modulate = new((byte)red / 128f, (byte)green / 128f, (byte)blue / 128f);
        return Error.Ok;
    }
    /// <summary>Publish the sprites this tick's scripts drew and drop the rest.</summary>
    public void EndTick()
    {
        if (Active) for (int index = 0; index < Count; index++) _drawings[index].Visible = (_drawn >> index & 1) != 0;
        _drawn = 0;
    }
    public bool Visible(int sprite) => Active && _drawings[sprite].Visible;
    public Vector2 Position(int sprite) => _drawings[sprite].Position;
    public Color Color(int sprite) => _drawings[sprite].Modulate;
}
