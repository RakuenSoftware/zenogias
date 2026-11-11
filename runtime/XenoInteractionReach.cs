using Godot;
using Wol.Engine.World;

namespace Xeno;

/// <summary>Talk and contact reach of a box target (flags0 0x2000) in the source selection loop 8008399c: the
/// controlled body's point must lie inside the target's box grown by 0x10 units on each side (8008237c: half sizes
/// +0x18 / +0x1c, the box opcode 18 stores byte << 1), and the two bodies' height ranges must overlap
/// (80083c14..80083c38: the target's base is not above the body's head and its top is not below the body's feet).
/// Other targets keep the scene's own distance test.</summary>
public static class XenoInteractionReach
{
    private const float Margin = 16f / 64;
    public static bool Reaches(FieldScene field, uint flags0, string actor)
    {
        if ((flags0 & 0x2000) == 0) return true;
        if (field.PlayerId == "" || !field.Actors.TryGetValue(actor, out var target) || !field.Actors.TryGetValue(field.PlayerId, out var body)) return false;
        var box = field.ActorBounds.GetValueOrDefault(actor); if (box == null) return true;
        var offset = target.Position - body.Position; // 8008237c reads the target's own +0x22 / +0x2a
        if (Mathf.Abs(offset.X) > box.Width + Margin || Mathf.Abs(offset.Z) > box.Depth + Margin) return false;
        float bodyHeight = field.ActorBounds.GetValueOrDefault(field.PlayerId)?.Height ?? 1.5f;
        return target.Position.Y <= body.Position.Y + bodyHeight && body.Position.Y <= target.Position.Y + box.Height;
    }
}
