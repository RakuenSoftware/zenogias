using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Wol.Engine.World;
using Xeno;
using Xeno.Disc;

/// <summary>
/// Pixel parity of the disc rig builder (<see cref="GearRigScene"/> over <see cref="GearRigSource"/>) against the converted
/// install's rig glTF (reference pipeline, <see cref="XenogearsAssets.RigContent"/>), both in their base pose. Each rig is
/// rendered alone in the same 320x320 view (camera framed on the converted rig's bounds, three sides) with the same plain
/// material on every surface (unshaded, its own texture, nearest filter, alpha scissor 0.5, both faces), so the comparison
/// covers geometry, UVs, texture pixels and the bone pose. Args: --disc-root=PATH --out=DIR --rigs=field:R,battle:F.B:NAME,...
/// (NAME: weltall / gearG for a party Gear, enemyE for the enemy set's Gear entry E).
/// </summary>
public partial class RigParity : Node
{
    public override async void _Ready()
    {
        int code = 1;
        try
        {
            string output = "", rigs = "field:0";
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--out=", StringComparison.Ordinal)) output = arg[6..];
                else if (arg.StartsWith("--rigs=", StringComparison.Ordinal)) rigs = arg[7..];
            }
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            var viewport = new SubViewport { Size = new(320, 320), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, TransparentBg = false };
            AddChild(viewport);
            var environment = new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.2f, 0, 0.2f) } }; viewport.AddChild(environment);
            var camera = new Camera3D { Current = true, Fov = 40, Near = 0.05f, Far = 500 }; viewport.AddChild(camera);
            var field = new FieldScene(); viewport.AddChild(field); field.SetPhysicsProcess(false);
            byte[]? overlay = null; int all = 0, failed = 0;
            foreach (string spec in rigs.Split(','))
            {
                var parts = spec.Split(':'); string id; GearRigData data;
                if (parts[0] == "field") { int r = int.Parse(parts[1]); id = parts[1]; data = GearRigSource.Load(disc, r); }
                else
                {
                    int fieldId = int.Parse(parts[1].Split('.')[0]), formation = int.Parse(parts[1].Split('.')[1]); string name = parts[2];
                    id = $"battle-{fieldId}-{formation}-{name}";
                    if (name == "weltall" || name.StartsWith("gear", StringComparison.Ordinal))
                        data = GearRigSource.PartyGear(disc, overlay ??= XenoDisc.Unpack(disc.DirectoryFile(GearRigSource.BattleOverlayDirectory, GearRigSource.BattleOverlayFile)), name == "weltall" ? 0 : int.Parse(name[4..]));
                    else
                    {
                        int set = new Xeno.Disc.BattleFormation(BattleArenaSource.Formation(FieldArchive.Load(disc, fieldId).Encounters, formation)).EnemySet;
                        data = GearRigSource.EnemyGear(disc, set, int.Parse(name[5..]));
                    }
                }
                var reference = assets.RigContent(id) ?? throw new InvalidOperationException($"The converted install has no rig {id}.");
                var built = GearRigScene.Build(data, field);
                var images = new List<Image>(); Aabb bounds = default;
                foreach (var (root, label) in new[] { (reference.Scene, "ref"), (built, "disc") })
                {
                    viewport.AddChild(root); Plain(root);
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (label == "ref") bounds = Bounds(root);
                    float size = bounds.Size.Length(); var centre = bounds.GetCenter();
                    for (int view = 0; view < 3; view++)
                    {
                        var direction = (view switch { 0 => new Vector3(0, 0.3f, 1), 1 => new Vector3(1, 0.3f, 0), _ => new Vector3(-0.7f, 0.5f, -0.7f) }).Normalized();
                        camera.LookAtFromPosition(centre + direction * size * 1.4f, centre);
                        // The view's texture shows the previous frame's camera for one frame: draw twice before reading.
                        for (int frame = 0; frame < 3; frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); }
                        var image = viewport.GetTexture().GetImage(); images.Add(image);
                        if (output != "") image.SavePng($"{output}/rig-{id}-{label}-{view}.png");
                    }
                    viewport.RemoveChild(root); root.QueueFree();
                }
                for (int view = 0; view < 3; view++)
                {
                    var a = images[view]; var b = images[3 + view]; int differ = 0, covered = 0;
                    for (int y = 0; y < a.GetHeight(); y++) for (int x = 0; x < a.GetWidth(); x++)
                    {
                        var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
                        if (p != new Color(0.2f, 0, 0.2f) || q != new Color(0.2f, 0, 0.2f)) covered++;
                        if (Math.Abs(p.R8 - q.R8) > 1 || Math.Abs(p.G8 - q.G8) > 1 || Math.Abs(p.B8 - q.B8) > 1) differ++;
                    }
                    all++; if (differ != 0) failed++;
                    GD.Print($"RIG_PARITY rig={id} view={view} differing_pixels={differ} of {a.GetWidth() * a.GetHeight()} covered={covered}");
                }
            }
            GD.Print($"RIG_PARITY_DONE views={all} differing_views={failed}");
            code = failed == 0 ? 0 : 1;
        }
        catch (Exception error) { GD.PrintErr("RIG_PARITY error " + error); }
        GetTree().Quit(code);
    }

    // The same plain material on every surface: unshaded, the surface's own texture, nearest, alpha scissor, both faces.
    private static void Plain(Node root)
    {
        foreach (var node in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            var mesh = (MeshInstance3D)node;
            for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            {
                var source = mesh.GetActiveMaterial(surface) as BaseMaterial3D;
                mesh.SetSurfaceOverrideMaterial(surface, new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = source?.AlbedoTexture, TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
                    Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor, AlphaScissorThreshold = 0.5f, CullMode = BaseMaterial3D.CullModeEnum.Disabled, TextureRepeat = false,
                });
            }
        }
    }

    private static Aabb Bounds(Node root)
    {
        Aabb? total = null;
        foreach (var node in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            var mesh = (MeshInstance3D)node; var box = mesh.GlobalTransform * mesh.GetAabb();
            total = total is { } t ? t.Merge(box) : box;
        }
        return total ?? new Aabb(Vector3.Zero, Vector3.One);
    }
}
