using Xeno.Battle;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>Effect tasks that draw a model: the one presenter (<see cref="SpriteTaskModels"/>) over the battle's VRAM.</summary>
public partial class DiscBattleView
{
    public const int ModelActorBase = 9400, ModelActorCount = 48;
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
