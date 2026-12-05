// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The steps of the GTE's normal-colour operations (NCS / NCT with sf = 12, lm on): IR = LLM.n &gt;&gt; 12 in 1/1000h of the
/// light row times the normal (4096 = 1 each), the colour MAC &gt;&gt; 4 in 1/80h of an unchanged texel, saturated at FFh.
/// The one statement of them for the engine's per-vertex light (scenes/field/GteLight.cs) and its retail check.
/// </summary>
public static class GteColourSteps
{
    public const float Normal = 4096, Shade = 128, Limit = 255f / 128;
}
