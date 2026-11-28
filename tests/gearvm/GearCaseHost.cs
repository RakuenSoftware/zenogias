// SPDX-License-Identifier: AGPL-3.0-only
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
    public int FollowGround(GearController controller, int x, int y, int z) => throw new InvalidOperationException("no ground in a retail case");
    public int LandingGround(GearController controller, int x, int z) => throw new InvalidOperationException("no landing in a retail case");
    public int Random() => Item.GetProperty("random").GetInt32();

    /// <summary>Before the step: each handler family rebuilds the state its setup seeded (case key "memory"). After it:
    /// each compares what retail recorded (key "recorded") and may translate pointer fields into retail form.</summary>
    public void Prepare(GearController controller, Xeno.Battle.GearVm vm) { PrepareTracks(controller, vm); PrepareBattle(controller, vm); PrepareCamera(controller, vm); PrepareScreen(controller, vm); }
    public void Compare(GearController controller, Xeno.Battle.GearVm vm, System.Collections.Generic.List<string> differences) { CompareTracks(controller, vm, differences); CompareBattle(controller, vm, differences); CompareCamera(controller, vm, differences); CompareScreen(controller, vm, differences); }
    partial void PrepareTracks(GearController controller, Xeno.Battle.GearVm vm);
    partial void PrepareBattle(GearController controller, Xeno.Battle.GearVm vm);
    partial void PrepareCamera(GearController controller, Xeno.Battle.GearVm vm);
    partial void PrepareScreen(GearController controller, Xeno.Battle.GearVm vm);
    partial void CompareScreen(GearController controller, Xeno.Battle.GearVm vm, System.Collections.Generic.List<string> differences);
    partial void CompareCamera(GearController controller, Xeno.Battle.GearVm vm, System.Collections.Generic.List<string> differences);
    partial void CompareTracks(GearController controller, Xeno.Battle.GearVm vm, System.Collections.Generic.List<string> differences);
    partial void CompareBattle(GearController controller, Xeno.Battle.GearVm vm, System.Collections.Generic.List<string> differences);
}
