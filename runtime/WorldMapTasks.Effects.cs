// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Godot;
using Wol.Engine.World;
using Xeno.Battling;
using Xeno.Disc;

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
    /// projected with, the scene camera's projection centre (<see cref="ShowCentre"/>), so the packets stand at their own rows.</summary>
    private void PresentParticles(IReadOnlyList<WorldMapParticlePacket> packets, int centreY)
    {
        _ordered.Clear(); _ordered.AddRange(packets); WorldMapParticleDraw.DrawOrder(_ordered); _particlePolygons.Clear();
        foreach (var k in _ordered)
        {
            var texture = ParticlePage(k.Page); float width = texture.GetWidth(), height = texture.GetHeight();
            Vector2 Screen(int x, int y) => new(x - WorldMapParticleDraw.OffsetX + SceneCentreX, y - centreY + _shownCentre);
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

    private readonly Dictionary<(int Page, int Clut), ImageTexture> _quadPages = new();
    private readonly Dictionary<string, List<ScreenPolygon>> _quadPolygons = new();

    /// <summary>The page a draw word names (abr bits masked) through the CLUT word <paramref name="clut"/>.</summary>
    private ImageTexture QuadPage(int page, int clut)
    {
        page &= ~0x60;
        if (_quadPages.TryGetValue((page, clut), out var known)) return known;
        var vram = WorldMapScene.LoadVram(_music.Sound.Disc, _map);
        var decoded = vram.DecodePage(page, clut);
        using var image = Image.CreateFromData(decoded.Width, decoded.Height, false, Image.Format.Rgba8, decoded.Pixels);
        return _quadPages[(page, clut)] = ImageTexture.CreateFromImage(image);
    }

    /// <summary>A map draw's linked primitives (<see cref="WorldMapQuad"/>, in the GPU's order) at their depth under
    /// <paramref name="key"/>, projected with the GTE offset y <paramref name="centreY"/>: texels from the record's VRAM through
    /// each primitive's CLUT, modulated by its colour (0x80 leaves them); a semi-transparent one blends by its draw word's abr
    /// (0 half, 1 add, 2 subtract, 3 add a quarter), an opaque one replaces the frame where its texel is not 0.</summary>
    private void PresentQuads(string key, IReadOnlyList<WorldMapQuad> quads, int centreY)
    {
        if (!_quadPolygons.TryGetValue(key, out var polygons)) _quadPolygons[key] = polygons = new();
        polygons.Clear();
        foreach (var k in quads) polygons.Add(QuadPolygon(k, centreY));
        if (polygons.Count == 0) { _scene.HideScreenPolygons(key); return; }
        if (_scene.ShowScreenPolygons(key, polygons) != Error.Ok) throw new InvalidOperationException($"The map's {key} could not be drawn.");
    }

    private Vector2 QuadScreen(int x, int y, int centreY) => new(x - WorldMapParticleDraw.OffsetX + SceneCentreX, y - centreY + _shownCentre);

    /// <summary>One <see cref="WorldMapQuad"/> as the scene draws it (see <see cref="PresentQuads"/>).</summary>
    private ScreenPolygon QuadPolygon(in WorldMapQuad k, int centreY)
    {
        var texture = QuadPage(k.Page, k.Clut); float width = texture.GetWidth(), height = texture.GetHeight();
        // The packet's own texel coordinates (texel u at u / width): the scene addresses them as the GPU does (SetAffineTextures).
        Vector2 Texel(ushort uv) => new((uv & 0xff) / width, (uv >> 8) / height);
        var tint = new Color(k.R / 128f, k.G / 128f, k.B / 128f);
        var blend = CanvasItemMaterial.BlendModeEnum.Mix;
        if (k.SemiTransparent)
        {
            int abr = k.Page >> 5 & 3; float strength;
            (blend, strength) = abr switch { 1 => (CanvasItemMaterial.BlendModeEnum.Add, 1f), 2 => (CanvasItemMaterial.BlendModeEnum.Sub, 1f), 3 => (CanvasItemMaterial.BlendModeEnum.Add, .25f), _ => (CanvasItemMaterial.BlendModeEnum.Mix, .5f) };
            tint = abr == 0 ? new Color(tint.R, tint.G, tint.B, strength) : new Color(tint.R * strength, tint.G * strength, tint.B * strength);
        }
        return new ScreenPolygon(texture, [QuadScreen(k.X0, k.Y0, centreY), QuadScreen(k.X1, k.Y1, centreY), QuadScreen(k.X2, k.Y2, centreY), QuadScreen(k.X3, k.Y3, centreY)],
            [Texel(k.Uv0), Texel(k.Uv1), Texel(k.Uv2), Texel(k.Uv3)], [tint, tint, tint, tint], k.Depth / 64f, blend);
    }

    /// <summary>One opaque <see cref="WorldMapGouraudQuad"/>: untextured, its corner colours (0xBBGGRR) interpolated; an
    /// untextured polygon shows its colour itself (texel 1).</summary>
    private ScreenPolygon GouraudPolygon(in WorldMapGouraudQuad k, int centreY)
    {
        static Color C(uint bgr) => new((bgr & 0xff) / 255f, (bgr >> 8 & 0xff) / 255f, (bgr >> 16 & 0xff) / 255f);
        return new ScreenPolygon(null, [QuadScreen(k.X0, k.Y0, centreY), QuadScreen(k.X1, k.Y1, centreY), QuadScreen(k.X2, k.Y2, centreY), QuadScreen(k.X3, k.Y3, centreY)],
            [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], [C(k.C0), C(k.C1), C(k.C2), C(k.C3)], k.Depth / 64f);
    }

    private const string SkyKey = "worldmap.sky";
    private readonly List<WorldMapGouraudQuad> _skyBands = new();
    private readonly List<WorldMapQuad> _skyHorizon = new();

    /// <summary>The sky of a draw task that links it (80073b04 then 800737ec, <see cref="WorldMapSky"/>), in the GPU's order:
    /// the far slot first; within a slot the packet linked last first (the gradient after the horizon, 80071b50 / 80071b58).
    /// The horizon goes through its 128-texel texture window (<see cref="WorldMapSky.Windowed"/>).</summary>
    private void PresentSky(in BattlingMatrix view, int yaw, int centreY)
    {
        int h = _map.Program.Projection; var cue = WorldMapTrees.Cue(_map);
        WorldMapSky.Horizon(_map.Program, view, yaw, h, centreY, cue, _skyHorizon);
        WorldMapSky.Gradient(_map.Program, view, yaw, h, centreY, cue, _skyBands);
        var linked = new List<(int Slot, int Order, ScreenPolygon Polygon)>(); int order = 0;
        foreach (var quad in _skyHorizon) { foreach (var part in WorldMapSky.Windowed(quad)) linked.Add(((quad.Depth >> 2) >> WorldMapSky.Shift, order, QuadPolygon(part, centreY))); order++; }
        foreach (var band in _skyBands) linked.Add(((band.Depth >> 2) >> WorldMapSky.Shift, order++, GouraudPolygon(band, centreY)));
        linked.Sort((a, b) => a.Slot != b.Slot ? b.Slot.CompareTo(a.Slot) : b.Order.CompareTo(a.Order));
        if (linked.Count == 0) { _scene.HideScreenPolygons(SkyKey); return; }
        if (_scene.ShowScreenPolygons(SkyKey, linked.ConvertAll(item => item.Polygon)) != Error.Ok) throw new InvalidOperationException("The map's sky could not be drawn.");
    }

    private readonly List<WorldMapParticlePacket> _cutscenePackets = new();
    private readonly Dictionary<Node3D, string> _packetLooks = new();
    private readonly Dictionary<(MeshInstance3D, int), BaseMaterial3D> _modelMaterials = new();

    /// <summary>A landmark model as its packets stand in the buffer the frame draws (<see cref="WorldMapInstancePackets"/>): the
    /// colour modulates the texels (0x80 leaves them) and a semi-transparent packet blends by its draw word's abr (0 half,
    /// 1 add, 2 subtract, 3 add a quarter). A writer that names a texture page (draw word bits 0..4 and 7..8) and a CLUT draws
    /// every textured primitive from that page through that CLUT at the primitive's own texels: each model group's atlas (the
    /// page-relative rectangles <see cref="VramPictureSet.Atlas"/> packed, <see cref="WorldMapScene.LoadLandmarks"/>) is
    /// decoded again from the named page and CLUT (the group's own CLUT where the writer keeps it) with the same layout, so the
    /// group's atlas texels stand where they stood.</summary>
    private void PresentPackets(Node3D node, int instance, WorldMapInstancePackets packets, int buffer)
    {
        if (packets.Stride == 0) return;
        var colour = packets.Colour[buffer & 1]; bool semi = packets.SemiTransparent(buffer); int abr = packets.Abr;
        int? page = packets.Page is int word ? word & ~0x60 : null; int? clut = packets.Clut;
        string look = $"{colour}/{semi}/{abr}/{page}/{clut}";
        if (_packetLooks.TryGetValue(node, out var shown) && shown == look) return;
        _packetLooks[node] = look;
        var tint = colour is { } rgb ? new Color(rgb.R / 128f, rgb.G / 128f, rgb.B / 128f) : new Color(1, 1, 1);
        var (blend, strength) = !semi ? (BaseMaterial3D.BlendModeEnum.Mix, 1f) : abr switch { 1 => (BaseMaterial3D.BlendModeEnum.Add, 1f), 2 => (BaseMaterial3D.BlendModeEnum.Sub, 1f), 3 => (BaseMaterial3D.BlendModeEnum.Add, .25f), _ => (BaseMaterial3D.BlendModeEnum.Mix, .5f) };
        tint = semi && abr == 0 ? new Color(tint.R, tint.G, tint.B, strength) : new Color(tint.R * strength, tint.G * strength, tint.B * strength);
        List<MeshGroup>? groups = null;
        if (page != null)
        {
            _landmarkModels ??= WorldMapScene.LoadLandmarks(_music.Sound.Disc, _map);
            var landmark = _landmarkModels.Value.Landmarks.Find(item => item.Placement == instance) ?? throw new InvalidOperationException($"Landmark instance {instance} has no model to rewrite the page of.");
            groups = landmark.Block.Groups.FindAll(group => group.Vertices.Count != 0);
        }
        foreach (var mesh in node.FindChildren("*", nameof(MeshInstance3D), true, false))
        {
            if (mesh is not MeshInstance3D model || model.Mesh == null) continue;
            if (groups != null && model.Mesh.GetSurfaceCount() != groups.Count)
                throw new NotSupportedException($"Landmark instance {instance}: {model.Mesh.GetSurfaceCount()} drawn surfaces for {groups.Count} model groups; the page rewrite of its packets cannot be placed.");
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
                if (groups != null && groups[surface].Texture != "") material.AlbedoTexture = RewrittenPage(groups[surface].Texture, page!.Value, clut);
                model.SetSurfaceOverrideMaterial(surface, material);
            }
        }
    }

    private (VramPictureSet Pictures, List<WorldMapLandmark> Landmarks)? _landmarkModels;
    private readonly Dictionary<string, ImageTexture> _rewrittenPages = new();

    /// <summary>The group's atlas (texture-STATUS-CLUT-atlas-…) decoded from <paramref name="page"/> through <paramref name="clut"/>
    /// (the atlas's own CLUT when null) with the atlas's layout.</summary>
    private ImageTexture RewrittenPage(string atlas, int page, int? clut)
    {
        var pictures = _landmarkModels!.Value.Pictures;
        if (!pictures.Layouts.TryGetValue(atlas, out var layout)) throw new NotSupportedException($"Landmark group texture {atlas} is not a page atlas; the packet writers' page rewrite cannot be drawn from it.");
        int own = Convert.ToInt32(atlas.Split('-')[2], 16);
        string key = pictures.Atlas(page, clut ?? own, layout);
        if (_rewrittenPages.TryGetValue(key, out var known)) return known;
        var picture = pictures.Pictures[key];
        using var image = Image.CreateFromData(picture.Width, picture.Height, false, Image.Format.Rgba8, picture.Pixels);
        if (image.GenerateMipmaps() != Error.Ok) throw new InvalidOperationException("Cannot prepare the rewritten page " + key);
        return _rewrittenPages[key] = ImageTexture.CreateFromImage(image);
    }

    /// <summary>The scene camera at retail's view: the camera record 8009bd40 is in the draw space, where a place p stands at
    /// (p.x - target.x, p.y, -(p.z - target.z)) (the landmark draw 800848f4 negates the instance z at 80084a38 and again after
    /// subtracting the target at 80084be4; the particle draw 80089c78 the same), the target 8009be28; the scene is the map
    /// (x, -y, -z) / 64, so a record point (x, y, z) stands at ((target.x + x), -y, z - target.z) / 64. Draw form 0 (80097440) stands at the record's eye and turns by
    /// the angles (RotMatrixX/Y/Z of -pitch, -yaw, -roll), so it looks along (sin yaw cos pitch, -sin pitch, cos yaw cos pitch);
    /// form 1 (80097244) aims from the eye at the record's second point. The projection is the program's H at the centre
    /// (camera geometry), so terrain and the particles 80089c78 projects with the same view register.</summary>
    private void ShowView(int[] target, short[] camera, short pitch, short yaw, int drawForm)
    {
        int fx = target[0] >> 12, fz = target[2] >> 12;
        Vector3 Scene(float x, float y, float z) => new((fx + x) / 64f, -y / 64f, (z - fz) / 64f);
        var eye = Scene(camera[0], camera[1], camera[2]); Vector3 at;
        if (drawForm == 0)
        {
            float turn = yaw * Mathf.Tau / 4096, tilt = pitch * Mathf.Tau / 4096;
            at = Scene(camera[0] + 256 * Mathf.Sin(turn) * Mathf.Cos(tilt), camera[1] - 256 * Mathf.Sin(tilt), camera[2] + 256 * Mathf.Cos(turn) * Mathf.Cos(tilt));
        }
        else at = Scene(camera[4], camera[5], camera[6]);
        var error = _scene.SetCameraView(eye, at);
        if (error != Error.Ok) throw new InvalidOperationException("The map camera was refused: " + error);
    }

    /// <summary>The playable map's scene camera from its camera tasks (<see cref="WorldMapCamera"/>), projected about the GTE
    /// offset y slot 11 left (<see cref="WorldMapScreenOffset.ProjectedY"/>).</summary>
    private void PresentCamera()
    {
        var camera = _owner.Camera ?? throw new InvalidOperationException("The map camera is presented before its tasks start.");
        ShowView(camera.Target, camera.Camera, camera.Pitch, camera.Yaw, camera.DrawForm);
        ShowCentre(_owner.ScreenOffset?.ProjectedY ?? SceneCentreY);
        PresentTerrain(camera.View, camera.Target[0], camera.Target[2], _owner.Surface.Clock, _owner.ScreenOffset?.ProjectedY ?? SceneCentreY);
    }

    private int _shownCentre = SceneCentreY;
    /// <summary>The scene camera's projection centre at the GTE offset (0xa0, <paramref name="centreY"/>): the map's frame (320 by
    /// 216 at VRAM row 0, 80072be4..80072c44, shown from the same display row as the field's) stands at the scene's 224-line
    /// frame's top, so the centre is <paramref name="centreY"/> lines down (x stays at the 320-pixel centre, 0xa0); H is the
    /// program's projection.</summary>
    private void ShowCentre(int centreY)
    {
        if (centreY == _shownCentre && _scene.Camera.Projection == Camera3D.ProjectionType.Frustum) return;
        float near = _scene.Camera.Near, h = _map.Program.Projection;
        _scene.Camera.SetFrustum(2 * SceneCentreY * near / h, new Vector2(0, (centreY - SceneCentreY) * near / h), near, _scene.Camera.Far);
        _shownCentre = centreY;
    }
}
