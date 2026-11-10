using System;
using Godot;
using Wol.Engine.World;

namespace Xeno;

/// <summary>
/// Walkmesh-layer policy of the controlled body while retail 80092894 steers it. Every call sets the body's
/// script-entity flags4 bits 3-5 (80092910..8009291c: |= 0x38), the per-layer bits that make 8007c780 skip the
/// triangle material mask for walkmesh layer N (bit N+3); bits 0-2 (disabled layers) are kept. Mode 1 (player
/// approach) clears bits 3-5 when it ends, whether arrived or held still for 65 frames (80092b08..80092b1c,
/// `and ~0x38`); mode 0 (exit approach) leaves them set for the field change. The walking exit
/// (FieldTransitionState) owns flags4 0x38 on its own and does not apply this walkmesh policy yet.
/// </summary>
public static class ApproachLayerPolicy
{
    private const int Layers = 3;
    private static readonly int[] AllLayers = [0, 1, 2];
    private static readonly CollisionLayerRules[] Unrestricted = Build(true), Restricted = Build(false);

    private static CollisionLayerRules[] Build(bool unrestricted)
    {
        var rules = new CollisionLayerRules[1 << Layers];
        Span<int> disabled = stackalloc int[Layers];
        for (int mask = 0; mask < rules.Length; mask++)
        {
            int count = 0;
            for (int layer = 0; layer < Layers; layer++) if ((mask & 1 << layer) != 0) disabled[count++] = layer;
            rules[mask] = new(disabled[..count], unrestricted ? AllLayers : ReadOnlySpan<int>.Empty);
        }
        return rules;
    }

    private static int DisabledMask(FieldScene scene, string actorId)
    {
        if (!scene.ActorCollisionLayers.TryGetValue(actorId, out var current)) return 0;
        int mask = 0;
        for (int layer = 0; layer < Layers; layer++) if (current.Disabled(layer)) mask |= 1 << layer;
        return mask;
    }

    /// <summary>flags4 |= 0x38 on the controlled body.</summary>
    public static Error Begin(FieldScene scene, string actorId) => scene.SetActorCollisionLayers(actorId, Unrestricted[DisabledMask(scene, actorId)]);

    /// <summary>flags4 &amp;= ~0x38 on the body the approach steered.</summary>
    public static Error End(FieldScene scene, string actorId) => scene.SetActorCollisionLayers(actorId, Restricted[DisabledMask(scene, actorId)]);
}
