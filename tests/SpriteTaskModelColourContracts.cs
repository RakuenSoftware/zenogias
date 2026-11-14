using Godot;
using System;
using System.Linq;
using Xeno.Battle;
using Xeno.Disc;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Original ability31 child52 (spawned by header40 at1f7) reaches f3@28c then f2@295 on its 48 untextured
/// Gouraud polygons. Isolated native-effect presentation, not a played campaign, learned ability or combat outcome.</summary>
public partial class SpriteTaskModelColourContracts : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null; int result = 1;
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").SetPhysicsProcess(false);
            var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            var bank = BattleEffectBanks.Ability(disc, 31);
            var spawn = BattleEffectDecoder.Reachable(bank.Data, [0x40]).Values.Single(i => i.Offset == 0x1f7);
            if (spawn.Child != 0x52 || BattleEffectVm.HeaderType(bank.Data, 0x52) != 15) throw new Exception("Original effect child provenance differs.");
            var vm = new BattleEffectVm(new BattleFx.RetailCases.Host(0));
            var parent = new BattleEffectTask { Name = "original ability31 isolated parent" }; parent.Initialize(); parent.Target = parent; parent.Set16(0x2c, 0x1000); vm.Actor = parent; vm.Targets.Add(parent);
            var first = vm.Spawn(parent, bank.Data, 0x52);
            var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
            using var document = Json.ParseString("""{"schema":1,"models":[],"objects":[],"walkmeshes":[]}""").AsGodotDictionary();
            SpriteTaskModels.AddActors(document, 0, 2);
            if (field.LoadField(document, new()) != Error.Ok) throw new Exception("Model effect fixture did not load.");
            var vram = new PsxVram(); var pictures = XenoVramPictures.ForDisc(field, new VramPictureSet(vram), new());
            var models = new SpriteTaskModels(field, vram, pictures, _ => Vector3.Zero, (key, text) => GD.Print("MODEL_PACKET_DIAGNOSTIC " + key + " " + text), 0, 2);
            BattleEffectTask? second = null; int verified = 0; Godot.Mesh? mesh = null;
            for (int frame = 0; frame < 48; frame++)
            {
                if (frame == 15) second = vm.Spawn(parent, bank.Data, 0x52);
                vm.Frame(); models.Present(vm.Tasks, vm.DrawBuffer);
                if (first.Model == null) continue;
                var source = PsxTmd.Decode(first.Model, first.ModelAt)[0];
                if (source.Primitives.Length != 48 || source.Primitives.Any(p => p.Textured || p.Lit || !p.Gouraud)) throw new Exception("Original fade geometry differs.");
                var view = field.Actors["0"].GetNode<ModelInstance>("Model");
                if (mesh != null && view.Mesh != mesh) throw new Exception("Per-frame fade created another mesh."); mesh = view.Mesh;
                byte[] packets = first.PacketColours[vm.DrawBuffer] ?? BattleModelPackets.Prepared(source);
                using var arrays = mesh.SurfaceGetArrays(0); var colours = arrays[(int)Godot.Mesh.ArrayType.Color].AsColorArray(); int vertex = 0;
                for (int primitive = 0; primitive < source.Primitives.Length; primitive++)
                {
                    int[] order = source.Primitives[primitive].Corners == 4 ? [0, 1, 2, 3, 2, 1] : [0, 1, 2];
                    foreach (int corner in order)
                    {
                        int at = primitive * BattleModelPackets.Stride + corner * 3;
                        for (int channel = 0; channel < 3; channel++)
                            if (Math.Abs(colours[vertex][channel] * 255 - packets[at + channel]) > 1) throw new Exception($"Native packet corner differs: primitive{primitive} corner{corner} channel{channel}.");
                        vertex++;
                    }
                }
                if (vertex != colours.Length || colours.Distinct().Count() < 2) throw new Exception("Native Gouraud corners collapsed.");
                if (first.PacketColours[0] != null) verified++;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (verified == 0 || second?.Model == null || models.Drawing != 2 || field.ModelMeshes.Count != 1) throw new Exception("Original fade did not reach both private instances.");
            var firstView = field.Actors["0"].GetNode<ModelInstance>("Model"); var secondView = field.Actors["1"].GetNode<ModelInstance>("Model");
            if (firstView.Mesh == secondView.Mesh || firstView.Mesh == field.ModelMeshes[0] || secondView.Mesh == field.ModelMeshes[0]) throw new Exception("Native effect colours share mutable geometry.");
            models.Present([second], vm.DrawBuffer);
            if (models.Drawing != 1 || firstView.Mesh != field.ModelMeshes[0]) throw new Exception("Retired effect retained its private colours.");
            models.Present([], vm.DrawBuffer);
            if (models.Drawing != 0 || secondView.Mesh != field.ModelMeshes[0]) throw new Exception("Effect pool did not restore source colours.");
            // Original ability79 also contains a lit-untextured TMD. Without a qualified lighting buffer, ordinary
            // type2/15 must keep their previous source drawing instead of inheriting this unlit fade's unshaded policy.
            var litBank = BattleEffectBanks.Ability(disc, 79); var litModel = PsxTmd.Decode(litBank.Data, 0x2f28)[0];
            if (!litModel.Primitives.Any(p => !p.Textured && p.Lit)) throw new Exception("Original lit-untextured scope fixture differs.");
            foreach (int type in new[] { 2, 7, 15 })
            {
                var litTask = new BattleEffectTask { Name = "original unqualified lit TMD", Model = litBank.Data, ModelAt = 0x2f28, ModelKind = SpriteModelKind.Tmd };
                litTask.Initialize(); litTask.Set32(0x3c, 2); litTask.Set32(0x40, (uint)type << 13);
                models.Present([litTask], vm.DrawBuffer);
                var visible = field.Actors.Values.Single(actor => actor.Visible);
                if (visible.GetNode<ModelInstance>("Model").Mesh != field.ModelMeshes[^1]) throw new Exception("An unqualified lit model acquired unshaded packet colours.");
                models.Present([], vm.DrawBuffer);
            }
            GD.Print($"SPRITE_MODEL_PACKET_COLOURS ability=31 parent=40 child=52 f3=28c f2=295 polygons=48 native_fade_frames={verified} per_corner=1 private=1 bounded_meshes=1 retirement=1 unknown_lighting_preserved=1 failed=0"); result = 0;
        }
        catch (Exception error) { GD.PrintErr("SPRITE_MODEL_PACKET_COLOURS error " + error); }
        GetTree().Quit(result);
    }
}
