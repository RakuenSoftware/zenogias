using System;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.GearVm;

/// <summary>The host of a retail case: what the sandbox run saw (kernel random) and refusals for what a single instruction
/// never reaches. Partial: each handler family adds the host members it needs in its own file.</summary>
internal sealed partial class GearCaseHost(JsonElement item) : IGearHost
{
    public JsonElement Item { get; } = item;
    public (int Triangle, int Height) Ground(int x, int y, int z, int hint) => throw new InvalidOperationException("no ground in a retail case");
    public int Random() => Item.GetProperty("random").GetInt32();
}
