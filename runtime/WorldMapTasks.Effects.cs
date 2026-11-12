using System;
using System.Collections.Generic;
using Godot;
using Wol.Engine.World;
using Xeno.Battling;

namespace Xeno;

/// <summary>
/// The map's particles as 80089c78 draws them (<see cref="WorldMapParticleDraw"/>): each linked packet is a textured quad at
/// its screen corners (GTE screen pixels, offset (0xa0, centre y)) standing at its depth SZ3 in the ordering table, so the
/// scene's depth test sorts it against the terrain and models as the ordering table does (FieldScene.ShowScreenPolygons;
/// 64 map units to a scene unit). The packets are given far slot first and, within a slot, the packet linked last first
/// (the GPU's order). Texels: the packet's draw word (+0x16; 0x9d: the 8-bit page at (0x340, 0x100)) through the CLUT at
/// (0x100, 0x1ff) the packets carry (8008901c: 80043a1c(1, 1, 0x340, 0x100), 80043a58(0x100, 0x1ff)), from the record's
/// textures as <see cref="WorldMapScene"/> uploads them; the colour modulates the texels (0x80 leaves them) and the draw
/// word's abr (bits 5..6) blends with the frame (0 half, 1 add, 2 subtract, 3 add a quarter).
/// </summary>
public sealed partial class WorldMapTasks
{
    private const string EffectsKey = "worldmap.particles";
    /// <summary>The screen centre the scene's camera projects about (camera geometry: vertical field 2 atan(112 / H)).</summary>
    private const int SceneCentreX = 160, SceneCentreY = 112;
    private readonly Dictionary<int, ImageTexture> _particlePages = new();
    private readonly List<ScreenPolygon> _particlePolygons = new();
    private readonly List<WorldMapParticlePacket> _ordered = new();

    /// <summary>The page a packet's draw word names (abr bits masked), through the CLUT (0x100, 0x1ff) the packets carry.</summary>
    private ImageTexture ParticlePage(int page)
    {
        page &= ~0x60;
        if (_particlePages.TryGetValue(page, out var known)) return known;
        var vram = WorldMapScene.LoadVram(_music.Sound.Disc, _map);
        var decoded = vram.DecodePage(page, 0x100 >> 4 | 0x1ff << 6);
        using var image = Image.CreateFromData(decoded.Width, decoded.Height, false, Image.Format.Rgba8, decoded.Pixels);
        return _particlePages[page] = ImageTexture.CreateFromImage(image);
    }

    /// <summary>This frame's particle packets drawn at their depth; <paramref name="centreY"/> is the GTE offset y they were
    /// projected with (the scene's frame is centred at (160, 112)).</summary>
    private void PresentParticles(IReadOnlyList<WorldMapParticlePacket> packets, int centreY)
    {
        _ordered.Clear(); _ordered.AddRange(packets); WorldMapParticleDraw.DrawOrder(_ordered); _particlePolygons.Clear();
        foreach (var k in _ordered)
        {
            var texture = ParticlePage(k.Page); float width = texture.GetWidth(), height = texture.GetHeight();
            Vector2 Screen(int x, int y) => new(x - WorldMapParticleDraw.OffsetX + SceneCentreX, y - centreY + SceneCentreY);
            Vector2 Texel(ushort uv) => new((uv & 0xff) / width, (uv >> 8) / height);
            int abr = k.Page >> 5 & 3;
            var tint = new Color(k.R / 128f, k.G / 128f, k.B / 128f);
            var (blend, strength) = abr switch { 1 => (CanvasItemMaterial.BlendModeEnum.Add, 1f), 2 => (CanvasItemMaterial.BlendModeEnum.Sub, 1f), 3 => (CanvasItemMaterial.BlendModeEnum.Add, .25f), _ => (CanvasItemMaterial.BlendModeEnum.Mix, .5f) };
            tint = abr == 0 ? new Color(tint.R, tint.G, tint.B, strength) : new Color(tint.R * strength, tint.G * strength, tint.B * strength);
            _particlePolygons.Add(new ScreenPolygon(texture, [Screen(k.X0, k.Y0), Screen(k.X1, k.Y1), Screen(k.X2, k.Y2), Screen(k.X3, k.Y3)],
                [Texel(k.Uv0), Texel(k.Uv1), Texel(k.Uv2), Texel(k.Uv3)], [tint, tint, tint, tint], k.Depth / 64f, blend));
        }
        if (_particlePolygons.Count == 0) { _scene.HideScreenPolygons(EffectsKey); return; }
        if (_scene.ShowScreenPolygons(EffectsKey, _particlePolygons) != Error.Ok) throw new InvalidOperationException("The map's particles could not be drawn.");
    }

    private readonly List<WorldMapParticlePacket> _cutscenePackets = new();
    private readonly Dictionary<Node3D, string> _packetLooks = new();
    private readonly Dictionary<(MeshInstance3D, int), BaseMaterial3D> _modelMaterials = new();

    /// <summary>A landmark model as its packets stand in the buffer the frame draws (<see cref="WorldMapInstancePackets"/>): the
    /// colour modulates the texels (0x80 leaves them) and a semi-transparent packet blends by its draw word's abr (0 half,
    /// 1 add, 2 subtract, 3 add a quarter). The texture page and CLUT the writers point the packets at are not applied: the
    /// map document binds each model group to its own decoded page with page-relative texel coordinates, which the loaded
    /// meshes do not keep, so the model keeps its own texels.</summary>
    private void PresentPackets(Node3D node, WorldMapInstancePackets packets, int buffer)
    {
        if (packets.Stride == 0) return;
        var colour = packets.Colour[buffer & 1]; bool semi = packets.SemiTransparent(buffer); int abr = packets.Abr;
        string look = $"{colour}/{semi}/{abr}";
        if (_packetLooks.TryGetValue(node, out var shown) && shown == look) return;
        _packetLooks[node] = look;
        var tint = colour is { } rgb ? new Color(rgb.R / 128f, rgb.G / 128f, rgb.B / 128f) : new Color(1, 1, 1);
        var (blend, strength) = !semi ? (BaseMaterial3D.BlendModeEnum.Mix, 1f) : abr switch { 1 => (BaseMaterial3D.BlendModeEnum.Add, 1f), 2 => (BaseMaterial3D.BlendModeEnum.Sub, 1f), 3 => (BaseMaterial3D.BlendModeEnum.Add, .25f), _ => (BaseMaterial3D.BlendModeEnum.Mix, .5f) };
        tint = semi && abr == 0 ? new Color(tint.R, tint.G, tint.B, strength) : new Color(tint.R * strength, tint.G * strength, tint.B * strength);
        foreach (var mesh in node.FindChildren("*", nameof(MeshInstance3D), true, false))
        {
            if (mesh is not MeshInstance3D model || model.Mesh == null) continue;
            for (int surface = 0; surface < model.Mesh.GetSurfaceCount(); surface++)
            {
                if (!_modelMaterials.TryGetValue((model, surface), out var original))
                {
                    if (model.GetActiveMaterial(surface) is not BaseMaterial3D own) continue;
                    _modelMaterials[(model, surface)] = original = own;
                }
                var material = (BaseMaterial3D)original.Duplicate();
                material.AlbedoColor = original.AlbedoColor * tint; material.BlendMode = blend;
                if (semi) { material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha; material.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled; }
                model.SetSurfaceOverrideMaterial(surface, material);
            }
        }
    }

    /// <summary>The camera target the draw subtracts (8009be28 / 8009be30, map units): here the scene camera's own x and z,
    /// so the short way round the map (80093534) is taken about what the camera sees.</summary>
    private (int X, int Z) CameraTarget()
    {
        var eye = _scene.Camera.GlobalPosition; return ((int)Math.Round(eye.X * 64), (int)Math.Round(-eye.Z * 64));
    }

    /// <summary>The view 8009c808 the playable map's draw would build, read from the scene's camera (its terrain draw is the
    /// scene's). 80089c78 rotates (place x - target x, place y, -(place z - target z)); the scene stands that vector at
    /// (x, -y, z) / 64 from (target x, 0, -target z) / 64. So the rows are the camera's right, down and forward with y negated
    /// (4.12), and the translation is that rotation applied to (target x, 0, -target z) less the scene eye (x, -y, z) * 64.</summary>
    private BattlingMatrix CameraView(int targetX, int targetZ)
    {
        var camera = _scene.Camera; var basis = camera.GlobalBasis; var eye = camera.GlobalPosition;
        static Vector3 Flip(Vector3 scene) => new(scene.X, -scene.Y, scene.Z);
        Vector3 right = Flip(basis.X), down = -Flip(basis.Y), forward = -Flip(basis.Z);
        static short S(float value) => (short)Math.Clamp(Math.Round(value * 4096), -0x8000, 0x7fff);
        var view = new BattlingMatrix { M00 = S(right.X), M01 = S(right.Y), M02 = S(right.Z), M10 = S(down.X), M11 = S(down.Y), M12 = S(down.Z), M20 = S(forward.X), M21 = S(forward.Y), M22 = S(forward.Z) };
        var offset = new Vector3(targetX, 0, -targetZ) - Flip(eye) * 64;
        view.Tx = (int)Math.Round(right.Dot(offset)); view.Ty = (int)Math.Round(down.Dot(offset)); view.Tz = (int)Math.Round(forward.Dot(offset));
        return view;
    }
}
