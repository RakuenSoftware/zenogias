// SPDX-License-Identifier: AGPL-3.0-only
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
            await HeavenCentUnderSharedLight(disc);
            await DepthCuePacketOwnership();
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

    private async System.Threading.Tasks.Task HeavenCentUnderSharedLight(XenoDisc disc)
    {
        // Resolve original Bart technique record23 through the production overlay table.
        int resource = new BattleOverlayTables(disc).TechniqueDrawing(3, 23).Effect;
        GD.Print($"HEAVEN_CENT_MODEL_SOURCE character=3 record=23 resource={resource} model=d5c");
        var bank = BattleEffectBanks.Ability(disc, resource);
        var source = PsxTmd.Decode(bank.Data, 0xd5c)[0];
        if (BattleEffectVm.HeaderType(bank.Data, 0xe8) != 15 || source.Primitives.Any(p => p.Textured || p.Lit)) throw new Exception("Original Heaven Cent model provenance differs.");
        var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        using var document = Json.ParseString("""{"schema":1,"models":[],"objects":[],"walkmeshes":[]}""").AsGodotDictionary();
        SpriteTaskModels.AddActors(document, 9400, 2);
        if (field.LoadField(document, new()) != Error.Ok || field.SetVertexLight(new(new(.2f, .2f, .2f), [Vector3.Up], [Vector3.One])) != Error.Ok) throw new Exception("Shared-light fixture did not load.");
        var vram = new PsxVram(); var pictures = XenoVramPictures.ForDisc(field, new VramPictureSet(vram), new());
        var models = new SpriteTaskModels(field, vram, pictures, _ => Vector3.Zero, (_, text) => GD.Print(text), 9400, 2);
        BattleEffectTask Make()
        {
            var task = new BattleEffectTask { Name = "original Heaven Cent isolated model", Model = bank.Data, ModelAt = 0xd5c, ModelKind = SpriteModelKind.Tmd };
            task.Initialize(); task.Set32(0x3c, 2); task.Set32(0x40, 15u << 13); task.PacketColours[0] = BattleModelPackets.Prepared(source); return task;
        }
        var first = Make(); var second = Make(); Godot.Mesh? firstMesh = null, secondMesh = null; Material? firstMaterial = null;
        for (int frame = 0; frame < 4; frame++)
        {
            BattleModelPackets.Recolour(source, first.PacketColours[0]!, frame * -8, frame * -4, 0);
            models.Present([first, second]);
            var a = field.Actors["9400"].GetNode<ModelInstance>("Model"); var b = field.Actors["9401"].GetNode<ModelInstance>("Model");
            if (a.Mesh == b.Mesh || a.Mesh == field.ModelMeshes[0] || b.Mesh == field.ModelMeshes[0] || field.ModelMeshes.Count != 1) throw new Exception("Lit-source packet instances share mutable geometry.");
            if (frame > 0 && (a.Mesh != firstMesh || b.Mesh != secondMesh || a.Mesh!.SurfaceGetMaterial(0) != firstMaterial)) throw new Exception("Packet updates replaced private geometry/material.");
            firstMesh = a.Mesh; secondMesh = b.Mesh; firstMaterial = a.Mesh!.SurfaceGetMaterial(0);
            if (firstMaterial is not StandardMaterial3D { ShadingMode: BaseMaterial3D.ShadingModeEnum.Unshaded } || field.ModelMeshes[0].SurfaceGetMaterial(0) is not ShaderMaterial) throw new Exception("Packet update did not preserve the registered lit source.");
            using var arrays = a.Mesh.SurfaceGetArrays(0); var actual = arrays[(int)Godot.Mesh.ArrayType.Color].AsColorArray(); int vertex = 0;
            foreach (var primitive in source.Primitives.Select((p, index) => (p, index)))
                foreach (int corner in primitive.p.Corners == 4 ? new[] { 0, 1, 2, 3, 2, 1 } : new[] { 0, 1, 2 })
                {
                    int offset = primitive.index * BattleModelPackets.Stride + corner * 3;
                    for (int channel = 0; channel < 3; channel++) if (Math.Abs(actual[vertex][channel] * 255 - first.PacketColours[0]![offset + channel]) > 1) throw new Exception("Heaven Cent packet corner differs.");
                    vertex++;
                }
            if (vertex != 42 || actual.Length != vertex) throw new Exception("Heaven Cent emitted vertex count differs.");
            var rows = new Color[]?[] { actual };
            if (field.SetModelVertexColours("9400", rows, unshaded: false) != Error.Ok || a.Mesh.SurfaceGetMaterial(0) != field.ModelMeshes[0].SurfaceGetMaterial(0) || b.Mesh != secondMesh) throw new Exception("Shaded packet update did not restore its registered source shader.");
            if (field.SetModelVertexColours("9400", new Color[]?[] { null }, unshaded: true) != Error.Ok || a.Mesh.SurfaceGetMaterial(0) != field.ModelMeshes[0].SurfaceGetMaterial(0)) throw new Exception("Null packet row did not preserve source lighting.");
            models.Present([first, second]);
            if (a.Mesh != firstMesh || a.Mesh.SurfaceGetMaterial(0) != firstMaterial) throw new Exception("Returning to packet colour did not reuse its private mesh/material.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        models.Present([]);
        foreach (string actor in new[] { "9400", "9401" }) if (field.Actors[actor].GetNode<ModelInstance>("Model").Mesh != field.ModelMeshes[0]) throw new Exception("Retired packet actor retained a private mesh.");
        using (var foreignMaterial = new ShaderMaterial())
        using (var foreignMesh = (ArrayMesh)field.ModelMeshes[0].Duplicate())
        {
            foreignMesh.SurfaceSetMaterial(0, foreignMaterial);
            using var arrays = foreignMesh.SurfaceGetArrays(0); var colours = arrays[(int)Godot.Mesh.ArrayType.Color].AsColorArray();
            if (field.ReplaceModelMesh("9400", foreignMesh) != Error.Ok || field.SetModelVertexColours("9400", new Color[]?[] { colours }, unshaded: true) != Error.InvalidData || field.Actors["9400"].GetNode<ModelInstance>("Model").Mesh != foreignMesh) throw new Exception("Unknown shader accepted or mutated by packet colour update.");
            if (field.ReplaceModelMesh("9400", field.ModelMeshes[0]) != Error.Ok) throw new Exception("Unknown-shader fixture did not restore its source.");
        }
        GD.Print($"SPRITE_MODEL_PACKET_SHARED_LIGHT ability={resource} child=e8 model=d5c vertices=42 frames=4 private=2 restore_false_null_retire=1 unknown_shader_rejected=1 failed=0");
        field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async System.Threading.Tasks.Task DepthCuePacketOwnership()
    {
        var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        using var document = Json.ParseString("""
            {"schema":1,"models":[{"blocks":[{"groups":[
              {"texture":"t","depth_cue":true,"vertices":[0,0,0,1,0,0,0,1,0],"uv":[0,0,1,0,0,1],"colors":[1,1,1,1,1,1,1,1,1,1,1,1]},
              {"texture":"t","depth_cue":true,"vertices":[0,0,1,1,0,1,0,1,1],"uv":[0,0,1,0,0,1],"colors":[1,1,1,1,1,1,1,1,1,1,1,1],"light_normals":[0,1,0,0,1,0,0,1,0]}]}]}],
             "objects":[{"id":0,"model":0,"position":[0,0,0]},{"id":1,"model":0,"position":[2,0,0]}],"walkmeshes":[]}
            """).AsGodotDictionary();
        using var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8); image.Fill(Colors.White);
        using var texture = ImageTexture.CreateFromImage(image);
        if (field.LoadField(document, new() { ["t"] = texture }) != Error.Ok || field.SetVertexLight(new(new(.2f, .2f, .2f), [Vector3.Up], [Vector3.One])) != Error.Ok) throw new Exception("Packet depth-cue fixture did not load.");
        var cue = new ModelDepthCue(Colors.White, Colors.Black, .5f, 1);
        var a = field.Actors["0"].GetChild<ModelInstance>(0); var b = field.Actors["1"].GetChild<ModelInstance>(0);
        var shared = field.ModelMeshes[0]; var lit = shared.SurfaceGetMaterial(1);
        Color[] row = [Colors.Red, Colors.Green, Colors.Blue];
        void Check(int count, string context)
        {
            field._Process(0);
            if (field.DepthCuedSurfaces != count || b.Mesh != shared || shared.SurfaceGetMaterial(1) != lit) throw new Exception($"Packet depth-cue ownership: {context}; cued={field.DepthCuedSurfaces}, expected={count}.");
        }
        if (field.SetModelDepthCue(cue) != Error.Ok || lit is not ShaderMaterial) throw new Exception("Shared source lighting/cue did not prepare."); Check(2, "baseline");
        if (field.SetModelVertexColours("0", new Color[]?[] { null, null }, unshaded: false) != Error.Ok) throw new Exception("Null/shaded packet rows refused."); Check(2, "null rows");
        var privateMesh = a.Mesh;
        if (field.SetModelVertexColours("0", new Color[]?[] { null, row }, unshaded: true) != Error.Ok) throw new Exception("Late unshaded packet row refused."); Check(3, "late unshaded row");
        var privateMaterial = a.Mesh!.SurfaceGetMaterial(1);
        if (field.SetModelVertexColours("0", new Color[]?[] { null, row }, unshaded: true) != Error.Ok || a.Mesh != privateMesh || a.Mesh.SurfaceGetMaterial(1) != privateMaterial) throw new Exception("Repeated packet row replaced private drawing."); Check(3, "repeat");
        if (field.SetModelVertexColours("0", new Color[]?[] { row, row }, unshaded: false) != Error.Ok || a.Mesh!.SurfaceGetMaterial(1) != lit) throw new Exception("Shaded row did not restore source shader."); Check(2, "shaded rows");
        if (field.SetModelVertexColours("0", new Color[]?[] { null, null }, unshaded: true) != Error.Ok) throw new Exception("Null packet row restoration refused."); Check(2, "restored null rows");
        if (field.SetModelVertexColours("0", null) != Error.Ok || a.Mesh != shared) throw new Exception("Packet source mesh did not restore.");
        if (field.SetModelDepthCue(null) != Error.Ok) throw new Exception("Cue disable refused."); Check(0, "cue disabled");
        if (field.SetModelDepthCue(cue) != Error.Ok) throw new Exception("Cue re-enable refused."); Check(2, "source registration after clear");
        GD.Print("SPRITE_MODEL_PACKET_DEPTH_CUE baseline=2 late_unshaded=3 shaded_restore=2 source_after_clear=2 other_actor_untouched=1 failed=0");
        field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
