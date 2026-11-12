using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Godot;
using Wol.Engine.World;

namespace Xeno;

/// <summary>
/// The map's particles as 80089c78 draws them: each live particle (<see cref="WorldMapEffects"/>) is a textured quad facing
/// the camera at its place (20.12 map units). Its corners are its shape's four short vectors (8009b040 + shape * 32), scaled
/// by its size (+0x38 x, +0x3a y; 0x1000 the corner's own size) in view space; its texels are the shape's corners
/// (8009aff0 + shape * 8: uv0, uv1, uv2; 8009aff6 + shape * 8: uv3) on the 8-bit page at (0x340, 0x100) through the CLUT at
/// (0x100, 0x1ff) (8008901c: 80043a1c(1, 1, 0x340, 0x100), 80043a58(0x100, 0x1ff)); its colour modulates the texels (0x80
/// leaves them) and its draw word's abr (+0x48 bits 5..6) blends it with the frame (0 half, 1 add, 2 subtract, 3 add a
/// quarter). Drawn as screen quads over the 3D frame (no depth test against the terrain).
/// </summary>
public sealed partial class WorldMapTasks
{
    private const string EffectsKey = "worldmap.particles";
    private ImageTexture? _particlePage;
    private readonly Dictionary<int, AtlasTexture> _particleShapes = new();
    private readonly List<FieldScene.ScreenQuad> _particleQuads = new();

    /// <summary>The page the particle prims point at (their draw word 0x9d with the CLUT 0x100, 0x1ff), from the record's
    /// textures b+3 and b+2 (as <see cref="WorldMapScene"/> uploads them).</summary>
    private ImageTexture ParticlePage()
    {
        if (_particlePage != null) return _particlePage;
        var vram = WorldMapScene.LoadVram(_music.Sound.Disc, _map);
        var page = vram.DecodePage(0x9d, 0x100 >> 4 | 0x1ff << 6);
        using var image = Image.CreateFromData(page.Width, page.Height, false, Image.Format.Rgba8, page.Pixels);
        return _particlePage = ImageTexture.CreateFromImage(image);
    }

    /// <summary>This frame's particles of a cutscene's emitters, drawn as 80089c78 draws them.</summary>
    private void PresentEffects(WorldMapCutscene cutscene)
    {
        if (cutscene.Effects is not { } effects) return;
        var program = _map.Program; var data = effects.Particles; var camera = _scene.Camera;
        var layer = _scene.DialogueLayer; _particleQuads.Clear();
        for (int index = 0; index < WorldMapEffects.ParticleCount; index++)
        {
            int p = index * WorldMapEffects.ParticleSize, shape = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(p + 6));
            if (shape == 0) continue;
            int x = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 8)) >> 12, y = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 0xc)) >> 12, z = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 0x10)) >> 12;
            var centre = new Vector3(x / 64f, -y / 64f, -z / 64f);
            if (camera.IsPositionBehind(centre)) continue;
            float sx = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 0x38)) / 4096f, sy = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 0x3a)) / 4096f;
            // The shape's corners in view space (x right, y down), scaled; their projected extent is the quad.
            var basis = camera.GlobalBasis; Vector2 low = new(float.MaxValue, float.MaxValue), high = new(float.MinValue, float.MinValue);
            for (int corner = 0; corner < 4; corner++)
            {
                long at = 0x8009b040 + shape * 32 + corner * 8;
                float cx = program.Half(at) * sx / 64f, cy = program.Half(at + 2) * sy / 64f;
                var screen = (camera.UnprojectPosition(centre + basis.X * cx - basis.Y * cy) - layer.Position) / layer.Scale;
                low = low.Min(screen); high = high.Max(screen);
            }
            if (!_particleShapes.TryGetValue(shape, out var region))
            {
                int uv0 = (ushort)program.Half(0x8009aff0 + shape * 8), uv1 = (ushort)program.Half(0x8009aff2 + shape * 8), uv2 = (ushort)program.Half(0x8009aff4 + shape * 8);
                int u = uv0 & 0xff, v = uv0 >> 8;
                _particleShapes[shape] = region = new AtlasTexture { Atlas = ParticlePage(), Region = new Rect2(u, v, (uv1 & 0xff) - u + 1, (uv2 >> 8) - v + 1) };
            }
            int colour = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 0x40)), abr = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 0x48)) >> 5 & 3;
            var tint = new Color((colour & 0xff) / 128f, (colour >> 8 & 0xff) / 128f, (colour >> 16 & 0xff) / 128f);
            var (blend, strength) = abr switch { 1 => (CanvasItemMaterial.BlendModeEnum.Add, 1f), 2 => (CanvasItemMaterial.BlendModeEnum.Sub, 1f), 3 => (CanvasItemMaterial.BlendModeEnum.Add, .25f), _ => (CanvasItemMaterial.BlendModeEnum.Mix, .5f) };
            tint = abr == 0 ? new Color(tint.R, tint.G, tint.B, strength) : new Color(tint.R * strength, tint.G * strength, tint.B * strength);
            var size = high - low; if (size.X <= 0 || size.Y <= 0) continue;
            _particleQuads.Add(new(region, low, size, tint, Blend: blend));
        }
        if (_particleQuads.Count == 0) { _scene.HideScreenQuads(EffectsKey); return; }
        if (_scene.ShowScreenQuads(EffectsKey, _particleQuads, Vector2.Zero) != Error.Ok) throw new InvalidOperationException("The map's particles could not be drawn.");
    }
}
