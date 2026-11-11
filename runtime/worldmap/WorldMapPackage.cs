using System;
using System.Text.Json;

namespace Xeno;

public enum WorldMapExitKind : byte { Confirm, Contact, Dock, Progress, Message }
public readonly record struct WorldMapEntry(int Id, int X, int Z);
/// <summary>One 16-byte exit record in map units (80094238). A Message region names no destination.</summary>
public readonly record struct WorldMapExit(int X, int Z, int Width, int Depth, int Field, int FieldFlags, int Entry, int Name, WorldMapExitKind Kind);
/// <summary>One 0x260-byte encounter region: the battle source that holds its formations and the four weight rows 80075e7c reads.</summary>
public sealed class WorldMapEncounterRegion
{
    public int Source;
    public readonly byte[] Weights = new byte[4 * 16];
}

/// <summary>Typed tables of one story world map, bound once from the installed package. Positions are the retail
/// 20.12 map coordinates; a cell is 128 map units.</summary>
public sealed class WorldMapPackage
{
    public int Configuration { get; private set; }
    public WorldMapYggdrasilRules? Yggdrasil { get; private set; }
    /// <summary>Player control of the Yggdrasil and the map Gears; packages installed before it was converted have none.</summary>
    public WorldMapControlRules? Controls { get; private set; }
    public int Width { get; private set; }
    public int Depth { get; private set; }
    private byte[] _cells = [];
    private readonly int[] _originX = new int[16], _originZ = new int[16], _normalX = new int[16], _normalZ = new int[16];
    private int[]? _slideX, _slideZ;
    private readonly bool[] _passable = new bool[8 * 8];
    public WorldMapEntry[] Entries { get; private set; } = [];
    public readonly WorldMapExit[][] ExitGroups = new WorldMapExit[4][];
    public string[] Names { get; private set; } = [];
    public int FootPeriod { get; private set; }
    public int AboardPeriod { get; private set; }
    public int FadeFrames { get; private set; }
    public int RemappedTerrain { get; private set; }
    public readonly int[] Stages = new int[3];
    public readonly byte[] RegionRemap = new byte[16];
    public readonly WorldMapEncounterRegion[] Regions = new WorldMapEncounterRegion[16];

    public static WorldMapPackage Load(JsonElement document, byte[] cells)
    {
        if (document.GetProperty("schema").GetInt32() != 1) throw new ArgumentException("Unknown world-map package schema.");
        var package = new WorldMapPackage { Configuration = document.GetProperty("configuration").GetInt32() };
        var layout = document.GetProperty("cells"); package.Width = layout.GetProperty("width").GetInt32(); package.Depth = layout.GetProperty("depth").GetInt32();
        string[] expected = ["split", "positive_terrain", "negative_terrain", "region"]; var columns = layout.GetProperty("layout");
        if (columns.GetArrayLength() != expected.Length) throw new ArgumentException("Unknown world-map cell layout.");
        for (int column = 0; column < expected.Length; column++) if (columns[column].GetString() != expected[column]) throw new ArgumentException("Unknown world-map cell layout.");
        if (document.GetProperty("cell_units").GetInt32() != 128 || package.Width != 256 || package.Depth != 256 || cells.Length != package.Width * package.Depth * 4) throw new ArgumentException("Invalid world-map cell table.");
        package._cells = cells;
        for (int cell = 0; cell < cells.Length; cell += 4) if (cells[cell] > 15 || cells[cell + 1] > 7 || cells[cell + 2] > 7 || cells[cell + 3] > 15) throw new ArgumentException("Invalid world-map cell.");
        var splits = document.GetProperty("splits"); var origins = splits.GetProperty("origins"); var normals = splits.GetProperty("normals");
        if (origins.GetArrayLength() != 16 || normals.GetArrayLength() != 16) throw new ArgumentException("Invalid world-map split table.");
        for (int shape = 0; shape < 16; shape++)
        {
            package._originX[shape] = origins[shape][0].GetInt32(); package._originZ[shape] = origins[shape][1].GetInt32();
            package._normalX[shape] = normals[shape][0].GetInt32(); package._normalZ[shape] = normals[shape][1].GetInt32();
        }
        // 80094088: the slide normals of the split shapes (8009b264); packages installed before the mover was converted have none.
        if (splits.TryGetProperty("slides", out var slides))
        {
            if (slides.GetArrayLength() != 16) throw new ArgumentException("Invalid world-map slide table.");
            package._slideX = new int[16]; package._slideZ = new int[16];
            for (int shape = 0; shape < 16; shape++) { package._slideX[shape] = slides[shape][0].GetInt32(); package._slideZ[shape] = slides[shape][1].GetInt32(); }
        }
        var passability = document.GetProperty("passability");
        if (passability.GetArrayLength() != 8) throw new ArgumentException("Invalid world-map passability table.");
        for (int mode = 0; mode < 8; mode++)
        {
            if (passability[mode].GetArrayLength() != 8) throw new ArgumentException("Invalid world-map passability row.");
            for (int terrain = 0; terrain < 8; terrain++) package._passable[mode * 8 + terrain] = passability[mode][terrain].GetInt32() switch { 0 => false, 1 => true, _ => throw new ArgumentException("Invalid world-map passability entry.") };
        }
        var entries = document.GetProperty("entries"); package.Entries = new WorldMapEntry[entries.GetArrayLength()]; int index = 0;
        foreach (var entry in entries.EnumerateArray()) package.Entries[index++] = new(entry.GetProperty("id").GetInt32(), entry.GetProperty("x").GetInt32(), entry.GetProperty("z").GetInt32());
        var names = document.GetProperty("names"); package.Names = new string[names.GetArrayLength()]; index = 0;
        foreach (var name in names.EnumerateArray()) package.Names[index++] = name.GetString()!;
        var groups = document.GetProperty("exit_groups"); string[] travel = ["foot", "gear", "yggdrasil", "progress"];
        if (groups.GetArrayLength() != 4) throw new ArgumentException("A world map has four exit groups.");
        for (int group = 0; group < 4; group++)
        {
            if (groups[group].GetProperty("travel").GetString() != travel[group]) throw new ArgumentException("Unknown world-map exit group.");
            var exits = groups[group].GetProperty("exits"); var records = package.ExitGroups[group] = new WorldMapExit[exits.GetArrayLength()]; index = 0;
            foreach (var exit in exits.EnumerateArray())
            {
                var kind = exit.GetProperty("kind").GetString() switch
                {
                    "confirm" => WorldMapExitKind.Confirm, "contact" => WorldMapExitKind.Contact, "dock" => WorldMapExitKind.Dock, "progress" => WorldMapExitKind.Progress, "message" => WorldMapExitKind.Message,
                    var other => throw new ArgumentException("Unknown world-map exit kind: " + other)
                };
                int name = exit.GetProperty("name").GetInt32(); if ((uint)name >= package.Names.Length) throw new ArgumentException("A world-map exit names no installed text.");
                records[index++] = new(exit.GetProperty("x").GetInt32(), exit.GetProperty("z").GetInt32(), exit.GetProperty("width").GetInt32(), exit.GetProperty("depth").GetInt32(), exit.GetProperty("field").GetInt32(), exit.GetProperty("field_flags").GetInt32(), exit.GetProperty("entry").GetInt32(), name, kind);
            }
        }
        var encounters = document.GetProperty("encounters");
        package.FootPeriod = encounters.GetProperty("foot_period").GetInt32(); package.AboardPeriod = encounters.GetProperty("aboard_period").GetInt32(); package.FadeFrames = encounters.GetProperty("fade_frames").GetInt32();
        package.RemappedTerrain = encounters.GetProperty("remapped_terrain").GetInt32();
        if (package.FootPeriod <= 0 || package.AboardPeriod <= 0 || package.FadeFrames < 0 || (uint)package.RemappedTerrain > 7) throw new ArgumentException("Invalid world-map encounter rules.");
        var stages = encounters.GetProperty("stages"); if (stages.GetArrayLength() != 3) throw new ArgumentException("A world map has three encounter stage thresholds.");
        for (int stage = 0; stage < 3; stage++) package.Stages[stage] = stages[stage].GetInt32();
        var remap = encounters.GetProperty("region_remap"); if (remap.GetArrayLength() != 16) throw new ArgumentException("Invalid world-map region remap.");
        for (int region = 0; region < 16; region++) { int value = remap[region].GetInt32(); if ((uint)value > 15) throw new ArgumentException("Invalid world-map region remap."); package.RegionRemap[region] = (byte)value; }
        var regions = encounters.GetProperty("regions"); if (regions.GetArrayLength() != 16) throw new ArgumentException("A world map has sixteen encounter regions.");
        for (int region = 0; region < 16; region++)
        {
            var record = package.Regions[region] = new() { Source = regions[region].GetProperty("source").GetInt32() }; var rows = regions[region].GetProperty("weights");
            if (rows.GetArrayLength() != 4) throw new ArgumentException("An encounter region has four weight rows.");
            for (int row = 0; row < 4; row++)
            {
                if (rows[row].GetArrayLength() != 16) throw new ArgumentException("An encounter weight row has sixteen formations.");
                for (int formation = 0; formation < 16; formation++) record.Weights[row * 16 + formation] = rows[row][formation].GetByte();
            }
        }
        // The Yggdrasil task's rules; packages installed before they were converted have none.
        if (document.TryGetProperty("yggdrasil", out var yggdrasil) && yggdrasil.ValueKind == JsonValueKind.Object) package.Yggdrasil = WorldMapYggdrasilRules.Load(yggdrasil);
        if (document.TryGetProperty("controls", out var controls) && controls.ValueKind == JsonValueKind.Object)
            package.Controls = WorldMapControlRules.Load(controls, (package.Yggdrasil ?? throw new ArgumentException("World-map controls need the Yggdrasil rules (the kernel ratan2 octant).")).Arctangent);
        return package;
    }

    private int Cell(int x, int z)
    {
        int column = x >> 19, row = z >> 19;
        if ((uint)column >= (uint)Width || (uint)row >= (uint)Depth) throw new ArgumentOutOfRangeException(nameof(x), "The point is outside the world map.");
        return (row * Width + column) * 4;
    }

    /// <summary>80093f18: the terrain type on the point's side of its cell's split line.</summary>
    public int TerrainType(int x, int z)
    {
        int cell = Cell(x, z), shape = _cells[cell];
        int side = ((((x >> 3) & 0xffff) - _originX[shape]) * _normalX[shape] >> 12) + ((((z >> 3) & 0xffff) - _originZ[shape]) * _normalZ[shape] >> 12);
        return side > 0 ? _cells[cell + 1] : _cells[cell + 2];
    }

    /// <summary>80094088 over 80093fe4: the slide normal {x, z} of the split shape of the point's cell.</summary>
    public (int X, int Z) SlideNormal(int x, int z)
    {
        if (_slideX == null || _slideZ == null) throw new InvalidOperationException("The installed world-map package predates the converted terrain mover (no slide normals).");
        int shape = _cells[Cell(x, z)];
        return (_slideX[shape], _slideZ[shape]);
    }

    /// <summary>80094028: bits 26..29 of the vertex word under the point.</summary>
    public int Region(int x, int z) => _cells[Cell(x, z) + 3];

    /// <summary>80075e94..80075ec8: on the remapped terrain type the region comes from the table at 8009a3a0.</summary>
    public int EncounterRegion(int x, int z)
    {
        int region = Region(x, z);
        return TerrainType(x, z) == RemappedTerrain ? RegionRemap[region] : region;
    }

    /// <summary>80094060: whether a travel mode may enter a terrain type.</summary>
    public bool MayEnter(int mode, int terrain) => _passable[mode * 8 + terrain];

    /// <summary>80073448: the first entry with the id; an unknown id resolves to the map origin.</summary>
    public (int X, int Z) Entry(int id)
    {
        foreach (var entry in Entries) if (entry.Id == id) return (entry.X << 12, entry.Z << 12);
        return (0, 0);
    }

    /// <summary>80094238: index of the first record of the group that contains the point (both edges inclusive), or -1.</summary>
    public int ExitAt(int group, int x, int z)
    {
        x = (x >> 12) & 0xffff; z = (z >> 12) & 0xffff; var records = ExitGroups[group];
        for (int index = 0; index < records.Length; index++)
        {
            ref readonly var exit = ref records[index];
            if (x >= exit.X && exit.X + exit.Width >= x && z >= exit.Z && exit.Z + exit.Depth >= z) return index;
        }
        return -1;
    }

    /// <summary>80094238 as its callers see it: the shown exit's name (8009bd24), the message region's text (800a2e68) and the
    /// exit record (800ad7d8, here its index in the group), each -1 when the point lies in none. The first record that
    /// contains the point decides; a message region (kind 4) shows its text and no name.</summary>
    public (int Shown, int Message, int Record) ExitShown(int group, int x, int z)
    {
        int index = ExitAt(group, x, z);
        if (index < 0) return (-1, -1, -1);
        var exit = ExitGroups[group][index];
        return exit.Kind == WorldMapExitKind.Message ? (-1, exit.Name, -1) : (exit.Name, -1, index);
    }

    /// <summary>80075ecc..80075f04: the weight row for a story progress value.</summary>
    public int EncounterRow(int progress)
    {
        if ((uint)progress >= 0xffff) throw new ArgumentOutOfRangeException(nameof(progress), "Story progress lies past the encounter stage table.");
        int row = 0; while (row < 3 && progress >= Stages[row]) row++;
        return row;
    }
}
