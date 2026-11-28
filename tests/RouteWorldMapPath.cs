// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Tests;

/// <summary>
/// World-map route planning for the route driver (FIELD 1024 steps <c>to:FIELD</c> and <c>path:X:Z</c>): a grid search from
/// where the party, Gear or ship stands now over the terrain edge test the live mover uses (<see cref="WorldMapMover.Edge"/>
/// with its passability row), so a leg can start wherever a script left the vessel. The result is a list of waypoints the
/// ordinary button steering walks one after another; nothing in the map state is read beyond the package and positions.
/// </summary>
internal static class RouteWorldMapPath
{
    /// <summary>Grid spacing in map units: half a terrain cell, below the mover's longest step (0x68).</summary>
    public const int Spacing = 64;
    private const int MaxExpanded = 600_000, MaxLeg = 768;

    /// <summary>The passability row the active mover tests: a ridden Gear 2, a ship its own (sea 4/5, flight 7), on foot the leader's.</summary>
    public static int Mover(WorldMapEncounters map) => map.Gear is { State: 1 } ? 2 : map.Ship is { State: not 1 } ship ? ship.Mover : map.TravelMode;

    /// <summary>The exit of the active group that leads to <paramref name="field"/> (optionally entry), or null.</summary>
    public static WorldMapExit? Exit(WorldMapEncounters map, int field, int entry = -1, int group = -1)
    {
        if (group < 0) group = map.ExitGroup;
        if (group < 0 || group >= map.Package.ExitGroups.Length) return null;
        foreach (var exit in map.Package.ExitGroups[group])
            if (exit.Field == field && (entry < 0 || exit.Entry == entry) && exit.Kind != WorldMapExitKind.Message) return exit;
        return null;
    }

    /// <summary>The cylinders the mover's own test (8008c040) stops at, read from the list registered this frame: the moving
    /// objects (task slots from <see cref="WorldMapSeaObjectSet.FirstSlot"/>: the Thames, the drift, the standing objects) and the
    /// parked Yggdrasil (task 7, registered only while it stands, 8008eb30); place in map units and the summed radii plus the
    /// test's 0x10 rim. The party's own tasks are left out.</summary>
    public static List<(int X, int Z, int Reach)> Obstacles(WorldMapEncounters map, int ownRadius)
    {
        var found = new List<(int X, int Z, int Reach)>();
        var list = map.SeaObjects?.Cylinders ?? map.Ship?.Cylinders;
        if (list == null) return found;
        for (int index = 0; index < (short)list.Count; index++)
        {
            var c = list.Entries[index];
            if (c.Owner < WorldMapSeaObjectSet.FirstSlot && c.Owner != 7) continue;
            found.Add((c.X >> 12, c.Z >> 12, c.Radius + ownRadius + 0x10));
        }
        return found;
    }

    /// <summary>The moving object (task slot 15 or 16, exit records 8009b6c4 / 8009b6d4, 8008e078) whose exit leads to
    /// <paramref name="field"/>: its slot and its cylinder registered this frame (place in map units, radius), or null.</summary>
    public static (int Slot, int X, int Z, int Radius)? ObjectCylinder(WorldMapEncounters map, int field)
    {
        int slot = (int)WorldMapSeaObjectSet.FirstSlot;
        foreach (var exit in WorldMapSeaObjectSet.Exits(map.Package.Program))
        {
            if (exit.Field == field && map.SeaObjects?.Cylinders is { } list)
                for (int index = 0; index < (short)list.Count; index++)
                    if (list.Entries[index].Owner == slot) return (slot, list.Entries[index].X >> 12, list.Entries[index].Z >> 12, list.Entries[index].Radius);
            slot++;
        }
        return null;
    }

    private static List<(int X, int Z, int Reach)> _obstacles = new();

    private static bool Clear(WorldMapPackage map, int x, int z)
    {
        foreach (var (ox, oz, reach) in _obstacles)
        {
            int dx = ox - x, dz = oz - z; WorldMapSeaObjects.WrapUnits(map, ref dx, ref dz);
            if ((long)dx * dx + (long)dz * dz < (long)reach * reach) return false;
        }
        return true;
    }

    private static bool Open(WorldMapPackage map, int mover, int x, int z)
    {
        int px = x << 12, pz = z << 12; WorldMapMover.Wrap(ref px, ref pz, map);
        return map.MayEnter(mover, map.TerrainType(px, pz)) && Clear(map, x, z);
    }

    /// <summary>Whether the mover's own edge test accepts the straight step (at most <see cref="Spacing"/>·√2 units).</summary>
    private static bool Edge(WorldMapPackage map, int mover, int x, int z, int dx, int dz)
    {
        double length = Math.Sqrt(dx * dx + dz * dz);
        if (length == 0) return true;
        int vx = (int)Math.Round(dx / length * 4096), vz = (int)Math.Round(dz / length * 4096);
        if (!Clear(map, x + dx, z + dz) || !Clear(map, x + dx / 2, z + dz / 2)) return false;
        return WorldMapMover.Edge(map, mover, x << 12, z << 12, vx, vz, (int)(length * 4096), out _, out _) == 0;
    }

    /// <summary>A straight line the mover accepts in steps of half the grid.</summary>
    private static bool Line(WorldMapPackage map, int mover, (int X, int Z) a, (int X, int Z) b)
    {
        int dx = b.X - a.X, dz = b.Z - a.Z; int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dz * dz) / (Spacing / 2.0)));
        var at = a;
        for (int k = 1; k <= steps; k++)
        {
            var next = (a.X + dx * k / steps, a.Z + dz * k / steps);
            if (!Edge(map, mover, at.X, at.Z, next.Item1 - at.X, next.Item2 - at.Z)) return false;
            at = next;
        }
        return true;
    }

    /// <summary>A* over the grid anchored at the start. The goal is the point (<paramref name="rect"/> null) or any open grid
    /// point inside the rectangle shrunk by a quarter of its size (a confirm press must land inside it).</summary>
    public static List<(int X, int Z)>? Plan(WorldMapPackage map, int mover, (int X, int Z) from, (int X, int Z) to, (int X, int Z, int W, int D)? rect, out string note,
        List<(int X, int Z, int Reach)>? obstacles = null)
    {
        _obstacles = obstacles ?? new();
        var points = PlanGoal(map, mover, from, to, rect, out note);
        if (points != null) return points;
        string first = note;
        // A cylinder the party already stands in does not hold it: the Yggdrasil's own (owner 7) is where the disembark leaves
        // the party, and the walkers' table 8009b180 lets every step move against it (entries 3..5; the Gear 8008cb28..8008cb80,
        // the leader 8008a9dc..8008aa4c).
        int count = _obstacles.Count;
        _obstacles = _obstacles.FindAll(o => { int dx = o.X - from.X, dz = o.Z - from.Z; WorldMapSeaObjects.WrapUnits(map, ref dx, ref dz); return (long)dx * dx + (long)dz * dz >= (long)o.Reach * o.Reach; });
        string left = _obstacles.Count < count ? $"inside={count - _obstacles.Count} " : "";
        if (left != "" && (points = PlanGoal(map, mover, from, to, rect, out note)) != null) { note = left + note; return points; }
        // The grid is anchored at the start, and a narrow way can fall between its points (a landing on a strip of shore):
        // then the grid is anchored half a step aside, at the nearest places the mover reaches straight from the start
        // (those nearer the target first), and the leg walks there first.
        (int X, int Z)[] asides = [(Spacing / 2, 0), (-Spacing / 2, 0), (0, Spacing / 2), (0, -Spacing / 2),
            (Spacing / 2, Spacing / 2), (Spacing / 2, -Spacing / 2), (-Spacing / 2, Spacing / 2), (-Spacing / 2, -Spacing / 2)];
        foreach (var (ax, az) in asides.OrderBy(o => Math.Abs(o.X) + Math.Abs(o.Z)).ThenBy(o => Math.Pow(from.X + o.X - to.X, 2) + Math.Pow(from.Z + o.Z - to.Z, 2)))
        {
            (int X, int Z) anchor = (from.X + ax, from.Z + az);
            if (!Open(map, mover, anchor.X, anchor.Z) || !Line(map, mover, from, anchor)) continue;
            points = PlanGoal(map, mover, anchor, to, rect, out note);
            if (points == null) continue;
            if (points[0] != anchor) points.Insert(0, anchor);
            note = $"{left}anchor=({anchor.X},{anchor.Z}) {note}";
            return points;
        }
        note = first;
        return null;
    }

    /// <summary>The grid search from <paramref name="from"/>: a confirm press must land inside the rectangle, so first its inner
    /// half; a rectangle whose open part is only a strip (a town's walkable edge) then any open point 24 units inside its edge.</summary>
    private static List<(int X, int Z)>? PlanGoal(WorldMapPackage map, int mover, (int X, int Z) from, (int X, int Z) to, (int X, int Z, int W, int D)? rect, out string note)
    {
        var points = Plan(map, mover, from, to, rect, null, out note, rect is { } r ? (r.W / 4, r.D / 4) : (0, 0));
        if (points == null && rect is { } strip) points = Plan(map, mover, from, to, rect, null, out note, (Math.Min(strip.W / 4, 24), Math.Min(strip.D / 4, 24)));
        return points;
    }

    /// <summary>
    /// The vessel's landing for an exit only its party reaches (a town the Yggdrasil cannot enter): the nearest place on the
    /// vessel's way where the disembark search finds a heading (8008e0f0: a 0x68-unit Gear step, mover row 2, every 0x100) and
    /// the Gear's landing there walks (mover 2) to the exit's rectangle. The sea vessel disembarks only on its own terrain
    /// (state 3, <see cref="WorldMapControlRules.ShipTerrain"/>; 8008eec4), the flying one where a Gear may stand under it
    /// (8008eb84). The place must also land from a few units around it, where the steering stops.
    /// </summary>
    public static List<(int X, int Z)>? PlanLanding(WorldMapPackage map, int mover, bool flying, (int X, int Z) from, (int X, int Z, int W, int D) rect, out string note,
        List<(int X, int Z, int Reach)>? obstacles = null)
    {
        _obstacles = obstacles ?? new();
        var rules = map.Controls ?? throw new InvalidOperationException("The map has no native control rules.");
        (int X, int Z) centre = (rect.X + rect.W / 2, rect.Z + rect.D / 2);
        // The Gear's reach of the rectangle: every grid point (anchored at its centre) that walks to it, searched outward.
        var reach = new HashSet<(int, int)>(); var queue = new Queue<(int I, int J)>(); int gearExpanded = 0;
        (int X, int Z) GearPlace(int i, int j) => (centre.X + i * Spacing, centre.Z + j * Spacing);
        for (int i = -(rect.W / 2 / Spacing); i <= rect.W / 2 / Spacing; i++)
            for (int j = -(rect.D / 2 / Spacing); j <= rect.D / 2 / Spacing; j++)
                if (Open(map, rules.DisembarkMover, GearPlace(i, j).X, GearPlace(i, j).Z) && reach.Add((i, j))) queue.Enqueue((i, j));
        if (reach.Count == 0 && Open(map, rules.DisembarkMover, centre.X, centre.Z)) { reach.Add((0, 0)); queue.Enqueue((0, 0)); }
        (int, int)[] ways = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];
        while (queue.TryDequeue(out var node) && ++gearExpanded < 60_000)
        {
            var here = GearPlace(node.I, node.J);
            foreach (var (di, dj) in ways)
            {
                var there = GearPlace(node.I + di, node.J + dj);
                if (Math.Abs(there.X - centre.X) > 4096 || Math.Abs(there.Z - centre.Z) > 4096 || reach.Contains((node.I + di, node.J + dj))) continue;
                if (!Open(map, rules.DisembarkMover, there.X, there.Z) || !Edge(map, rules.DisembarkMover, there.X, there.Z, here.X - there.X, here.Z - there.Z)) continue;
                reach.Add((node.I + di, node.J + dj)); queue.Enqueue((node.I + di, node.J + dj));
            }
        }
        bool Lands(int x, int z)
        {
            int px = x << 12, pz = z << 12; WorldMapMover.Wrap(ref px, ref pz, map);
            int terrain = map.TerrainType(px, pz);
            if (flying ? !map.MayEnter(rules.DisembarkMover, terrain) : terrain != rules.ShipTerrain) return false;
            int heading = WorldMapShip.DisembarkSearch(map, rules, px, pz);
            if (heading < 0) return false;
            // The party stands where the Gear walks out (8008d1c4..8008d20c) along the heading.
            double lx = x + Math.Sin(heading * Math.PI / 2048) * (rules.DisembarkDistance >> 12), lz = z - Math.Cos(heading * Math.PI / 2048) * (rules.DisembarkDistance >> 12);
            int ci = (int)Math.Floor((lx - centre.X) / Spacing), cj = (int)Math.Floor((lz - centre.Z) / Spacing);
            for (int i = ci; i <= ci + 1; i++)
                for (int j = cj; j <= cj + 1; j++)
                    if (reach.Contains((i, j)) && Line(map, rules.DisembarkMover, ((int)lx, (int)lz), GearPlace(i, j))) return true;
            return false;
        }
        bool Landing((int X, int Z) p) => Lands(p.X, p.Z) && Lands(p.X + 12, p.Z) && Lands(p.X - 12, p.Z) && Lands(p.X, p.Z + 12) && Lands(p.X, p.Z - 12);
        var points = Plan(map, mover, from, centre, null, Landing, out note, (0, 0));
        note = $"landing gear_reach={reach.Count} " + note;
        return points;
    }

    private static List<(int X, int Z)>? Plan(WorldMapPackage map, int mover, (int X, int Z) from, (int X, int Z) to, (int X, int Z, int W, int D)? rect,
        Func<(int X, int Z), bool>? goal, out string note, (int X, int Z) margin)
    {
        var record = map.Program.MapRecords[map.Configuration];
        int width = record.ChunksX << 11, depth = record.ChunksZ << 11;
        int Key(int i, int j) => (i + 4096) * 8192 + (j + 4096);
        (int X, int Z) Place(int i, int j) => (from.X + i * Spacing, from.Z + j * Spacing);
        bool Goal((int X, int Z) p) => goal != null ? goal(p) : rect is { } r
            ? p.X >= r.X + margin.X && p.X <= r.X + r.W - margin.X && p.Z >= r.Z + margin.Z && p.Z <= r.Z + r.D - margin.Z
            : Math.Abs(p.X - to.X) <= Spacing / 2 && Math.Abs(p.Z - to.Z) <= Spacing / 2;
        double H((int X, int Z) p) { double dx = p.X - to.X, dz = p.Z - to.Z; return Math.Sqrt(dx * dx + dz * dz); }
        var open = new PriorityQueue<(int I, int J), double>(); var cost = new Dictionary<int, double>(); var parent = new Dictionary<int, int>();
        cost[Key(0, 0)] = 0; open.Enqueue((0, 0), H(from)); int expanded = 0; (int I, int J)? found = null;
        (int, int)[] ways = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];
        while (open.TryDequeue(out var node, out _))
        {
            var here = Place(node.I, node.J);
            if (Goal(here)) { found = node; break; }
            if (++expanded > MaxExpanded) break;
            double g = cost[Key(node.I, node.J)];
            foreach (var (di, dj) in ways)
            {
                int ni = node.I + di, nj = node.J + dj; var there = Place(ni, nj);
                if (there.X < 0 || there.Z < 0 || there.X >= width || there.Z >= depth) continue;
                double step = di != 0 && dj != 0 ? Spacing * 1.41421356 : Spacing;
                int key = Key(ni, nj);
                if (cost.TryGetValue(key, out double known) && known <= g + step) continue;
                if (!Open(map, mover, there.X, there.Z) || !Edge(map, mover, here.X, here.Z, there.X - here.X, there.Z - here.Z)) continue;
                cost[key] = g + step; parent[key] = Key(node.I, node.J); open.Enqueue((ni, nj), g + step + H(there));
            }
        }
        if (found is not { } end) { note = $"no path from ({from.X},{from.Z}) to ({to.X},{to.Z}) mover={mover} expanded={expanded}"; return null; }
        var cells = new List<(int X, int Z)>();
        for (int key = Key(end.I, end.J); ; key = parent[key])
        {
            cells.Add(Place(key / 8192 - 4096, key % 8192 - 4096));
            if (!parent.ContainsKey(key)) break;
        }
        cells.Reverse();
        // Already inside the goal: the mover tests its exits only after a step (8008cc94 / ExitTest after an accepted step), so the
        // leg still moves, to the rectangle's middle or half a grid step aside, and the label shows there.
        if (cells.Count == 1 && rect is { } inside)
        {
            (int X, int Z)[] nudges = [to, (from.X + Spacing / 2, from.Z), (from.X - Spacing / 2, from.Z), (from.X, from.Z + Spacing / 2), (from.X, from.Z - Spacing / 2)];
            foreach (var nudge in nudges)
                if (Math.Abs(nudge.X - from.X) + Math.Abs(nudge.Z - from.Z) >= 16 && nudge.X > inside.X && nudge.X < inside.X + inside.W && nudge.Z > inside.Z && nudge.Z < inside.Z + inside.D && Line(map, mover, from, nudge))
                { cells.Add(nudge); break; }
        }
        // The last point: the exact target when the grid reached it and the straight finish is open, else the grid goal.
        if (rect == null && goal == null && Line(map, mover, cells[^1], to)) cells.Add(to);
        // Waypoints: the farthest grid point still in straight reach (bounded so 8-way steering does not wander off a line).
        var points = new List<(int X, int Z)>(); int at = 0;
        while (at < cells.Count - 1)
        {
            int next = at + 1;
            for (int k = cells.Count - 1; k > at + 1; k--)
            {
                double dx = cells[k].X - cells[at].X, dz = cells[k].Z - cells[at].Z;
                if (Math.Sqrt(dx * dx + dz * dz) <= MaxLeg && Line(map, mover, cells[at], cells[k])) { next = k; break; }
            }
            points.Add(cells[next]); at = next;
        }
        if (points.Count == 0) points.Add(cells[^1]);
        note = $"mover={mover} obstacles={string.Join(" ", _obstacles.ConvertAll(o => $"{o.X}:{o.Z}r{o.Reach}"))} expanded={expanded} grid={cells.Count} waypoints={string.Join(" ", points.ConvertAll(p => $"{p.X}:{p.Z}"))}";
        return points;
    }
}
