// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Wol.Engine.World;
using Xeno.Battling;
using Xeno.Disc;

namespace Xeno;

/// <summary>The terrain as the draw tasks draw it every frame (<see cref="WorldMapTerrainDraw"/>: 800983a0 and 8009932c): its
/// triangles at their depth in the screen layer, texels from the record's VRAM with the fog CLUTs 800979c8 builds, through the
/// CLUT each triangle's depth picked. The scene's static terrain objects (one per chunk) are hidden.</summary>
public sealed partial class WorldMapTasks
{
    private const string TerrainKey = "worldmap.terrain";
    private WorldMapTerrainDraw? _terrain;
    private PsxVram? _terrainVram;
    private int _terrainPhase;
    private bool _terrainObjectsHidden;
    private readonly List<WorldMapTriangle> _terrainTriangles = new();
    private readonly List<ScreenPolygon> _terrainPolygons = new();
    private readonly Dictionary<(int Page, int Clut), ImageTexture> _terrainPages = new();

    private ImageTexture TerrainPage(int page, int clut)
    {
        if (_terrainPages.TryGetValue((page, clut), out var known)) return known;
        var decoded = _terrainVram!.DecodePage(page, clut);
        using var image = Image.CreateFromData(decoded.Width, decoded.Height, false, Image.Format.Rgba8, decoded.Pixels);
        return _terrainPages[(page, clut)] = ImageTexture.CreateFromImage(image);
    }

    private void HideTerrainObjects()
    {
        if (_terrainObjectsHidden) return;
        for (int chunk = 0; chunk < 256; chunk++)
            if (_scene.Actors.TryGetValue(WorldMapScene.TerrainObject(chunk).ToString(CultureInfo.InvariantCulture), out var node)) node.Visible = false;
        _terrainObjectsHidden = true;
    }

    private void HideTerrain() { HideTerrainObjects(); _scene.HideScreenPolygons(TerrainKey); }

    /// <summary>800983a0 and 8009932c with the view 8009c808, the camera target (20.12), the draw clock and the GTE offset y.</summary>
    private void PresentTerrain(in BattlingMatrix view, int targetX, int targetZ, int clock, int centreY)
    {
        HideTerrainObjects();
        if (_terrain == null)
        {
            _terrain = new WorldMapTerrainDraw(_map);
            _terrainVram = WorldMapScene.LoadVram(_music.Sound.Disc, _map); WorldMapTerrainDraw.FogCluts(_map.Program, _terrainVram);
            _terrainPhase = new WorldMapSurfaceClock(_map.Program).Phase;
            // 80072bb0 (the set-up's frame start): both draw environments clear the frame (isbg 1) to (0, 0, 0x70), or to black
            // when the record's exit code 8009d7cc is 2 (80072c74..80072ce4); where no triangle is drawn, that colour shows.
            foreach (var (address, code) in new (long, uint)[] { (0x80072c50, 0x24020001), (0x80072c74, 0x24020002), (0x80072c7c, 0x24020070) })
                if (_map.Program.Code(address) != code) throw new System.IO.InvalidDataException($"Unverified map clear colour: {address:x8} holds {_map.Program.Code(address):x8}, expected {code:x8}.");
            int blue = _map.Program.MapRecords[_map.Configuration].ExitMode == 2 ? 0 : 0x70;
            if (_scene.SetScreenBackground(new Color(0, 0, blue / 255f)) != Error.Ok) throw new InvalidOperationException("The map's clear colour was refused.");
        }
        _terrain.Visibility(view, targetX, targetZ);
        // 800980d4 kept the window at the target's chunk earlier in the same draw task.
        _terrain.Draw(view, targetX, targetZ, (targetX >> 23, targetZ >> 23), clock, _terrainPhase, _map.Program.Projection, centreY, WorldMapTrees.Cue(_map), _terrainTriangles);
        _terrainPolygons.Clear();
        // The triangles sorted by texture: they stand at their own depths, so the scene's depth test orders them as the
        // ordering table does, and a texture's triangles go in one run.
        _terrainTriangles.Sort((a, b) => a.Page != b.Page ? a.Page.CompareTo(b.Page) : a.Clut.CompareTo(b.Clut));
        var white = new Color(1, 1, 1);
        foreach (var t in _terrainTriangles)
        {
            var texture = TerrainPage(t.Page, t.Clut); float width = texture.GetWidth(), height = texture.GetHeight();
            Vector2 Screen(int x, int y) => new(x - WorldMapParticleDraw.OffsetX + SceneCentreX, y - centreY + _shownCentre);
            Vector2 Texel(ushort uv) => new(((uv & 0xff) + .5f) / width, ((uv >> 8) + .5f) / height);
            _terrainPolygons.Add(new ScreenPolygon(texture, [Screen(t.X0, t.Y0), Screen(t.X1, t.Y1), Screen(t.X2, t.Y2)], [Texel(t.Uv0), Texel(t.Uv1), Texel(t.Uv2)], [white, white, white], Math.Max(t.Depth, 1) / 64f));
        }
        if (_terrainPolygons.Count == 0) { _scene.HideScreenPolygons(TerrainKey); return; }
        if (_scene.ShowScreenPolygons(TerrainKey, _terrainPolygons) != Error.Ok) throw new InvalidOperationException("The map's terrain could not be drawn.");
    }
}
