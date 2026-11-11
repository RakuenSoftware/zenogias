using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Disc;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>
/// Effect tasks that draw a model (+3c mode 2: drawing types 2, 7 and 15, 80025718 / 800257f0) with the TMD f3 gave them:
/// the first TMD object (the one TMD decoder, <see cref="PsxTmd"/>) as one field model block through the one model mesh
/// builder, its textures read from the battle's one VRAM and bound live to it (<see cref="XenoVramPictures"/>); the packets
/// take the task's semi-transparency rate ((+3c &gt;&gt; 5) &amp; 7) - 1 as 800b1720 builds them. Each frame the model actor
/// shows the task's place and the object matrix 80022038 builds (RotMatrix of the object angles +00..+04, scaled by +06 /
/// +08 / +0a, 4096 = 1). A model task takes an actor from a pool laid into the arena document.
/// </summary>
public partial class DiscBattleView
{
    public const int ModelActorBase = 9400, ModelActorCount = 48;
    private readonly Dictionary<BattleEffectTask, string> _modelActors = new();
    private readonly Stack<string> _freeModelActors = new();
    private readonly Dictionary<(byte[] Bank, int At, int Rate), int> _modelIndices = new();
    private readonly Dictionary<string, int> _shownModels = new();
    private VramPictureSet? _effectPictures;
    /// <summary>Model tasks drawn in the last frame.</summary>
    public int ModelsDrawing => _modelActors.Count;
    /// <summary>Module 2 waves drawn in the last frame.</summary>
    public int WavesDrawing { get; private set; }

    private static void AddModelActors(GDictionary document)
    {
        var objects = document["objects"].AsGodotArray();
        for (int n = 0; n < ModelActorCount; n++) objects.Add(new GDictionary { ["id"] = ModelActorBase + n, ["model"] = -1, ["position"] = new Godot.Collections.Array { 0, 0, 0 }, ["sprite"] = false });
    }

    private void PrepareModelActors()
    {
        for (int n = ModelActorCount - 1; n >= 0; n--) _freeModelActors.Push((ModelActorBase + n).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The engine model of a task's TMD at its rate (built once per bank offset and rate).</summary>
    private int ModelIndex(BattleEffectTask task, int rate)
    {
        var key = (task.Model!, task.ModelAt, rate);
        if (_modelIndices.TryGetValue(key, out int index)) return index;
        var tmd = PsxTmd.Decode(task.Model!, task.ModelAt);
        var model = PsxTmd.ToFieldModel(tmd[0], rate < 0 ? null : rate, out int skipped);
        if (skipped > 0) Report($"tmd{task.ModelAt}", $"model_primitives task={task.Name} lines_sprites={skipped} reason=\"TMD lines and sprites of an effect model are not drawn\"");
        _effectPictures ??= new VramPictureSet(Vram);
        int known = _effectPictures.Order.Count;
        var mesh = FieldModelMeshes.Build(model, _effectPictures);
        var textures = new GDictionary();
        for (int at = 0; at < _effectPictures.Order.Count; at++)
        {
            string name = _effectPictures.Order[at];
            if (Pictures.Texture(name) is { } live) { textures[name] = live; continue; }
            var texture = FieldDiscDocument.Texture(_effectPictures.Pictures[name]);
            var reads = new List<Rect2I>(); foreach (var (x, y, w, h) in _effectPictures.Reads(name)) reads.Add(new Rect2I(x, y, w, h));
            var set = _effectPictures; Pictures.Bind(name, texture, reads.ToArray(), () => set.Render(name).Pixels);
            textures[name] = texture;
        }
        index = Field.ModelMeshes.Count;
        if (Field.LoadModels(FieldDiscDocument.Models([mesh], null), textures) != Error.Ok || Field.ModelMeshes.Count != index + 1) throw new InvalidOperationException($"The effect model of task {task.Name} (TMD at 0x{task.ModelAt:x}) did not load.");
        return _modelIndices[key] = index;
    }

    /// <summary>Once per battle frame: every model task's actor shows its model, place and object matrix.</summary>
    private void PresentModels()
    {
        foreach (var (task, actor) in new List<KeyValuePair<BattleEffectTask, string>>(_modelActors))
            if (task.Released || !Playback.Vm.Tasks.Contains(task) || task.Model == null || (task.U32(0x3c) & 3) != 2) RetireModel(task);
        foreach (var task in Playback.Vm.Tasks)
        {
            if (task.Released || task.Model == null || (task.U32(0x3c) & 3) != 2 || task.DrawRoutine != 0) continue;
            int type = (int)((task.U32(0x40) >> 13) & 0xf);
            if (type is not (2 or 7 or 15)) continue;
            if (type == 15) Report("type15", $"model_recolour task={task.Name} reason=\"type 15's recolour of the model primitives (800b2aec) is not drawn; the model shows its own colours\"");
            if (!_modelActors.TryGetValue(task, out var actor))
            {
                if (!_freeModelActors.TryPop(out actor!)) throw new InvalidOperationException($"Battle effect task {task.Name}: all {ModelActorCount} model actors are drawing.");
                _modelActors[task] = actor;
            }
            int bits = (int)((task.U32(0x3c) >> 5) & 7);
            int model = ModelIndex(task, bits == 0 ? -1 : (bits - 1) & 3);
            if (!_shownModels.TryGetValue(actor, out int shown) || shown != model)
            {
                if (Field.SetModel(actor, model) != Error.Ok) throw new InvalidOperationException($"Model actor {actor} cannot take model {model}.");
                _shownModels[actor] = model;
            }
            var node = Field.Actors[actor]; node.Visible = true;
            Field.SetActorPosition(actor, WorldPlace(task));
            // 80022038: RotMatrix(object angles) scaled per column by the object's scale (4096 = 1); y down to the engine's y up.
            var m = BattleCamera.RotMatrix(task.ObjectS16(0), task.ObjectS16(2), task.ObjectS16(4));
            float sx = task.ObjectS16(6) / 4096f, sy = task.ObjectS16(8) / 4096f, sz = task.ObjectS16(0xa) / 4096f;
            var basis = new Basis(
                new Vector3(m.M11 / 4096f * sx, -m.M21 / 4096f * sx, m.M31 / 4096f * sx),
                new Vector3(-m.M12 / 4096f * sy, m.M22 / 4096f * sy, -m.M32 / 4096f * sy),
                new Vector3(m.M13 / 4096f * sz, -m.M23 / 4096f * sz, m.M33 / 4096f * sz));
            // The engine's model rotation marks the pose for its presentation; the full matrix then replaces it.
            if (Field.SetActorModelRotation(actor, Vector3.Axis.X, 0) != Error.Ok) throw new InvalidOperationException($"Model actor {actor} has no model view.");
            if (node.GetNodeOrNull<ModelInstance>("Model") is { } view) view.Basis = basis;
        }
    }

    private void RetireModel(BattleEffectTask task)
    {
        if (!_modelActors.Remove(task, out var actor)) return;
        Field.Actors[actor].Visible = false;
        _freeModelActors.Push(actor);
    }
}
