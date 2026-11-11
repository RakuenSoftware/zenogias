using Godot;
using System.Collections.Generic;

namespace Xeno;

/// <summary>
/// The battle ribbons' quads on the field's 320 x 224 dialogue layer: each a POLY_FT4 with arbitrary corners (the engine's
/// screen quads are axis-aligned), drawn opaque from an 8 x 8 texture (the captured swatch) with nearest sampling.
/// </summary>
public partial class BattleRibbonLayer : Control
{
    public readonly record struct Quad(Vector2 C0, Vector2 C1, Vector2 C2, Vector2 C3, Vector2 Uv0, Vector2 Uv1, Vector2 Uv2, Vector2 Uv3);
    private readonly List<(Texture2D Texture, Quad Quad)> _quads = new();

    public BattleRibbonLayer() { MouseFilter = MouseFilterEnum.Ignore; TextureFilter = TextureFilterEnum.Nearest; }

    public void Show(IReadOnlyList<(Texture2D Texture, Quad Quad)> quads) { _quads.Clear(); _quads.AddRange(quads); QueueRedraw(); }

    public override void _Draw()
    {
        var white = new[] { Colors.White, Colors.White, Colors.White, Colors.White };
        foreach (var (texture, q) in _quads)
            DrawPrimitive(new Vector2[] { q.C0, q.C1, q.C3, q.C2 }, white, new Vector2[] { q.Uv0, q.Uv1, q.Uv3, q.Uv2 }, texture);
    }
}
