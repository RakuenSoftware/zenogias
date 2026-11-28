// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Battle;
using System.Linq;
using Xeno.Disc;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>
/// Sprite tasks that draw a model (+3c mode 2: drawing types 2, 7 and 15, 80025718 / 800257f0) with the TMD f3 / f5 / f6
/// gave them, for every scene that runs the sprite interpreter (battle and field): the first TMD object (the one TMD decoder,
/// <see cref="PsxTmd"/>) as one field model block through the one model mesh builder, its textures read from the scene's
/// one VRAM and bound live to it (<see cref="XenoVramPictures"/>); the packets take the task's semi-transparency rate
/// ((+3c &gt;&gt; 5) &amp; 7) - 1 as 800b1720 builds them. Each frame the model actor shows the task's place and the object
/// matrix +0c the frame's model draw keeps (80022038: RotMatrix of the object angles +00..+04 with rows or columns scaled by
/// +06 / +08 / +0a, 4096 = 1, and the motion scale +3a). A model task
/// takes an actor from a pool laid into the scene's document.
/// </summary>
public sealed class SpriteTaskModels(FieldScene scene, PsxVram vram, XenoVramPictures pictures, Func<BattleEffectTask, Vector3> place, Action<string, string> report, int actorBase, int actorCount)
{
    private readonly Dictionary<BattleEffectTask, string> _actors = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<string> _free = new();
    private readonly Dictionary<(byte[] Bank, int At, int Rate, bool Scaled), int> _indices = new();
    private readonly Dictionary<string, int> _shown = new();
    private sealed record PacketSource(TmdObject Model, MeshGroup[] Groups, byte[] Prepared, Color[]?[] Colours);
    private readonly Dictionary<int, PacketSource> _packetSources = new();
    private VramPictureSet? _pictures;
    private bool _prepared;
    /// <summary>Model tasks drawn in the last frame.</summary>
    public int Drawing => _actors.Count;

    /// <summary>The pool's actors, laid into the scene document before it loads.</summary>
    public static void AddActors(GDictionary document, int actorBase, int actorCount)
    {
        var objects = document["objects"].AsGodotArray();
        for (int n = 0; n < actorCount; n++) objects.Add(new GDictionary { ["id"] = actorBase + n, ["model"] = -1, ["position"] = new Godot.Collections.Array { 0, 0, 0 }, ["sprite"] = false });
    }

    /// <summary>The engine model of a task's TMD at its rate (built once per bank offset and rate).</summary>
    private int ModelIndex(BattleEffectTask task, int rate)
    {
        // A TMD whose first object f3 scaled in its bank (800b1ea0 marks word +18 bit 8000h) is built again from the scaled vertices.
        bool scaled = task.ModelKind == SpriteModelKind.Tmd && (System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(task.Model!.AsSpan(task.ModelAt + 0xc + 0x18)) & 0x8000) != 0;
        var key = (task.Model!, task.ModelAt, rate, scaled);
        if (_indices.TryGetValue(key, out int index)) return index;
        FieldModel model;
        TmdObject? packetModel = null;
        switch (task.ModelKind)
        {
            case SpriteModelKind.Tmd:
            {
                var tmd = PsxTmd.Decode(task.Model!, task.ModelAt);
                packetModel = tmd[0];
                model = PsxTmd.ToFieldModel(tmd[0], rate < 0 ? null : rate, out int skipped);
                if (skipped > 0) report($"tmd{task.ModelAt}", $"model_primitives task={task.Name} lines_sprites={skipped} reason=\"TMD lines and sprites of an effect model are not drawn\"");
                break;
            }
            // f5 / f6: the one field / sprite-model decoder (a standalone block, or a whole model from its count word).
            case SpriteModelKind.FieldModelBlock: model = FieldModelDecoder.Decode(task.Model![task.ModelAt..], singleBlock: true); break;
            default: model = FieldModelDecoder.Decode(task.Model![(task.ModelAt - 0x10)..]); break;
        }
        if (rate >= 0 && task.ModelKind != SpriteModelKind.Tmd) report($"rate{task.ModelAt}", $"model_rate task={task.Name} reason=\"the semi-transparency rate of a field-format effect model is not applied\"");
        _pictures ??= new VramPictureSet(vram);
        var mesh = FieldModelMeshes.Build(model, _pictures);
        var textures = new GDictionary();
        for (int at = 0; at < _pictures.Order.Count; at++)
        {
            string name = _pictures.Order[at];
            if (pictures.Texture(name) is { } live) { textures[name] = live; continue; }
            var texture = FieldDiscDocument.Texture(_pictures.Pictures[name]);
            var reads = new List<Rect2I>(); foreach (var (x, y, w, h) in _pictures.Reads(name)) reads.Add(new Rect2I(x, y, w, h));
            var set = _pictures; pictures.Bind(name, texture, reads.ToArray(), () => set.Render(name).Pixels);
            textures[name] = texture;
        }
        index = scene.ModelMeshes.Count;
        if (scene.LoadModels(FieldDiscDocument.Models([mesh], null), textures) != Error.Ok || scene.ModelMeshes.Count != index + 1) throw new InvalidOperationException($"The effect model of task {task.Name} (TMD at 0x{task.ModelAt:x}) did not load.");
        if (packetModel != null)
        {
            var groups = mesh.Blocks.SelectMany(b => b.Groups).ToArray();
            _packetSources[index] = new(packetModel, groups, BattleModelPackets.Prepared(packetModel), groups.Select(g => g.Texture == "" && g.PacketCorners.Count != 0 ? new Color[g.VertexCount] : null).ToArray());
        }
        return _indices[key] = index;
    }

    /// <summary>Once per frame: every model task of <paramref name="tasks"/> shows its model, place and object matrix; an
    /// actor whose task left the list or stopped drawing a model is freed.</summary>
    public void Present(IReadOnlyCollection<BattleEffectTask> tasks, int packetBuffer = 0)
    {
        if (!_prepared) { for (int n = actorCount - 1; n >= 0; n--) _free.Push((actorBase + n).ToString(System.Globalization.CultureInfo.InvariantCulture)); _prepared = true; }
        var live = new HashSet<BattleEffectTask>(tasks, ReferenceEqualityComparer.Instance);
        foreach (var (task, actor) in new List<KeyValuePair<BattleEffectTask, string>>(_actors))
            if (task.Released || !live.Contains(task) || task.Model == null || (task.U32(0x3c) & 3) != 2 || task.DrawRoutine != 0 || ((task.U32(0x40) >> 13) & 0xf) is not (2 or 7 or 15)) Retire(task);
        foreach (var task in tasks)
        {
            if (task.Released || task.Model == null || (task.U32(0x3c) & 3) != 2 || task.DrawRoutine != 0) continue;
            int type = (int)((task.U32(0x40) >> 13) & 0xf);
            if (type is not (2 or 7 or 15)) continue;
            if (!_actors.TryGetValue(task, out var actor))
            {
                if (!_free.TryPop(out actor!)) throw new InvalidOperationException($"Sprite task {task.Name}: all {actorCount} model actors are drawing.");
                _actors[task] = actor;
            }
            int bits = (int)((task.U32(0x3c) >> 5) & 7);
            int model = ModelIndex(task, bits == 0 ? -1 : (bits - 1) & 3);
            if (!_shown.TryGetValue(actor, out int shown) || shown != model)
            {
                if (scene.SetModel(actor, model) != Error.Ok) throw new InvalidOperationException($"Model actor {actor} cannot take model {model}.");
                _shown[actor] = model;
                // 800257b0..800257d8: the model is drawn through 8002c700 in column +42 & 4 (0 or 4), both filing each primitive by
                // its average depth: placed so in a scene with an ordering table (the field's), as the field's objects are.
                var ordered = scene.SetModelOrder(actor, ModelOrder.Average);
                if (ordered is not (Error.Ok or Error.Unavailable)) throw new InvalidOperationException($"Model actor {actor}: the ordering rule was refused ({ordered}).");
            }
            if (_packetSources.TryGetValue(model, out var packets))
            {
                byte[] colours = task.PacketColours[packetBuffer] ?? packets.Prepared;
                bool litUntextured = packets.Model.Primitives.Any(p => p.Kind == TmdPrimitiveKind.Polygon && !p.Textured && p.Lit);
                bool knownLighting = type == 7 && task.PacketColours[packetBuffer] != null && !task.PacketLightsUnknown[packetBuffer];
                if (type == 7 && task.PacketLightsUnknown[packetBuffer])
                    report("model_light", $"model_light task={task.Name} reason=\"type 7 retains preceding GTE light registers, which are not available\"");
                else if (litUntextured && !knownLighting)
                {
                    // The native type2/15 lit-untextured draw has not yet been qualified: preserve its previous lighting,
                    // including an unlit polygon grouped into the same mesh, rather than broadly removing Lambert shading.
                    if (!colours.AsSpan().SequenceEqual(packets.Prepared)) report("model_packet_lighting", $"model_recolour task={task.Name} reason=\"lit-untextured model draw lighting remains unqualified\"");
                }
                else if (packets.Groups.Any(g => g.Texture == "" && g.PacketCorners.Count != 0))
                {
                    for (int surface = 0; surface < packets.Groups.Length; surface++)
                    {
                        if (packets.Colours[surface] is not { } row) continue;
                        var mapping = packets.Groups[surface].PacketCorners;
                        for (int vertex = 0; vertex < row.Length; vertex++)
                        {
                            var source = mapping[vertex]; int offset = source.Primitive * BattleModelPackets.Stride + source.Corner * 3; float gain = (float)(source.Gain / 255.0);
                            row[vertex] = new Color(colours[offset] * gain, colours[offset + 1] * gain, colours[offset + 2] * gain, 1);
                        }
                    }
                    if (scene.SetModelVertexColours(actor, packets.Colours, unshaded: true) != Error.Ok)
                        throw new InvalidOperationException($"Model actor {actor} cannot take its native packet colours.");
                }
                // The raw-texture bit only matters on textured polygons; an untextured G3/G4 still uses its corner RGB.
                for (int primitive = 0; primitive < packets.Model.Primitives.Length; primitive++)
                {
                    var p = packets.Model.Primitives[primitive];
                    if (!p.Textured || p.RawTexture) continue;
                    int start = primitive * BattleModelPackets.Stride;
                    if (colours.AsSpan(start, p.Corners * 3).SequenceEqual(packets.Prepared.AsSpan(start, p.Corners * 3))) continue;
                    report("model_recolour_texture", $"model_recolour task={task.Name} reason=\"textured packet RGB modulation (128 = neutral) is not drawn\""); break;
                }
            }
            var node = scene.Actors[actor]; node.Visible = true;
            scene.SetActorPosition(actor, place(task));
            // The object's matrix +0c as the frame's model draw keeps it (80022038, BattleEffectVm.ObjectRotation: rows scaled
            // by +06..+0a, or columns with +40 bit 0, then the motion scale); y down to the engine's y up.
            var m = BattleEffectVm.ObjectMatrix(task);
            var basis = new Basis(
                new Vector3(m.M11 / 4096f, -m.M21 / 4096f, m.M31 / 4096f),
                new Vector3(-m.M12 / 4096f, m.M22 / 4096f, -m.M32 / 4096f),
                new Vector3(m.M13 / 4096f, -m.M23 / 4096f, m.M33 / 4096f));
            // The engine's model rotation marks the pose for its presentation; the full matrix then replaces it.
            if (scene.SetActorModelRotation(actor, Vector3.Axis.X, 0) != Error.Ok) throw new InvalidOperationException($"Model actor {actor} has no model view.");
            if (node.GetNodeOrNull<ModelInstance>("Model") is { } view) view.Basis = basis;
        }
    }

    private void Retire(BattleEffectTask task)
    {
        if (!_actors.Remove(task, out var actor)) return;
        scene.Actors[actor].Visible = false;
        if (scene.SetModelVertexColours(actor, null) is not (Error.Ok or Error.DoesNotExist)) throw new InvalidOperationException($"Model actor {actor} cannot restore its source colours.");
        _free.Push(actor);
    }
}
