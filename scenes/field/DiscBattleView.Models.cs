// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battle;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>Effect tasks that draw a model: the one presenter (<see cref="SpriteTaskModels"/>) over the battle's VRAM.</summary>
public partial class DiscBattleView
{
    /// <summary>
    /// The model actors laid into the battle document (the engine adds no actor after load). Retail has no such pool: every
    /// effect task is a heap block (80023a48 -> 800233a4 -> 80031bdc) and each mode-2 task draws its own model, so the pool
    /// is sized like the sprite tasks' (<see cref="EffectActorCount"/>). Measured: formation 420.14's enemy Gear (slot 3)
    /// timeline effects 1 and 2 (children 4ah/50h/62h, spawned continually) keep 55 model tasks live at once, each ending with its
    /// program, so 48 actors ran out while retail drew them all.
    /// </summary>
    public const int ModelActorBase = 9400, ModelActorCount = 192;
    private SpriteTaskModels? _models;
    /// <summary>Model tasks drawn in the last frame.</summary>
    public int ModelsDrawing => _models?.Drawing ?? 0;
    /// <summary>Module 2 waves drawn in the last frame.</summary>
    public int WavesDrawing { get; private set; }

    private static void AddModelActors(GDictionary document) => SpriteTaskModels.AddActors(document, ModelActorBase, ModelActorCount);

    private void PrepareModelActors() => _models = new SpriteTaskModels(Field, Vram, Pictures, WorldPlace, Report, ModelActorBase, ModelActorCount);

    /// <summary>Once per battle frame: every model task's actor shows its model, place and object matrix.</summary>
    private void PresentModels() => _models!.Present(Playback.Vm.Tasks, Playback.Vm.DrawBuffer);
}
