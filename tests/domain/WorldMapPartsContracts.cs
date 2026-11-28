// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>Slots 8 and 11 against the retail rows of tests/validate_worldmap_gears.py (camera cases): slot 11's words
/// (8009be0c, the runner status, +0x20, +4, +0x50; <see cref="WorldMapScreenOffset"/>) every row, and the landmark draw's
/// matrices of the Yggdrasil's turning instances 2 and 3 (<see cref="WorldMapShipParts.Local"/> against their +0x20 and place,
/// <see cref="WorldMapShipParts.Drawn"/> against the composed matrix retail's chain loop 800849ac..80084bac leaves at
/// 1f8000f0, and <see cref="WorldMapShipParts.Hull"/> against instance 0 as the Yggdrasil task left it).</summary>
internal static class WorldMapPartsContracts
{
    public static int ScreenRows, LocalRows, DrawnRows, HullRows, HiddenRows, OwnDrawnRows, HiddenHullRows;

    private static string? _lastKind;

    private static int I(JsonElement row, int index) => row[index].GetInt32();

    public static void Check(string at, JsonElement f, WorldMapEncounters owner)
    {
        if (f.TryGetProperty("screen", out var screen))
        {
            var s = owner.ScreenOffset ?? throw new Exception($"{at}: slot 11 was not started.");
            int[] own = [s.CentreY, s.Status, s.State, s.Message, s.Accumulated];
            if (!Enumerable.Range(0, 5).All(i => own[i] == I(screen, i))) throw new Exception($"{at}: slot 11 [{string.Join(',', own)}], retail {screen}.");
            ScreenRows++;
        }
        if (!f.TryGetProperty("parts_draw", out var draw)) return;
        var parts = owner.ShipParts ?? throw new Exception($"{at}: slot 8 was not started.");
        var map = owner.Package; var instances = draw.GetProperty("instances"); var composed = draw.GetProperty("composed");
        static int[] Rotation(in BattlingMatrix m) => [m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22];
        foreach (int index in new[] { 2, 3 })
        {
            var retail = instances.GetProperty(index.ToString());
            parts.Local(map, index, out var local);
            int[] place = [local.Tx, local.Ty, -local.Tz];
            if (!Rotation(local).SequenceEqual(retail.GetProperty("matrix").EnumerateArray().Select(v => v.GetInt32())) || !place.SequenceEqual(retail.GetProperty("place").EnumerateArray().Select(v => v.GetInt32())))
                throw new Exception($"{at}: instance {index} matrix [{string.Join(',', Rotation(local))}] place [{string.Join(',', place)}], retail {retail}.");
            if (retail.GetProperty("parent").GetInt32() != (parts.Hung ? 0 : -1)) throw new Exception($"{at}: instance {index} hangs from {retail.GetProperty("parent")}, ours {(parts.Hung ? 0 : -1)}.");
            LocalRows++;
            var drawn = composed.GetProperty(index.ToString());
            if (drawn.ValueKind == JsonValueKind.Null) { HiddenRows++; continue; }
            // The composition over retail's instance 0 as the draw found it.
            var zero = instances.GetProperty("0"); var m = zero.GetProperty("matrix"); var p = zero.GetProperty("place");
            var parent = new BattlingMatrix
            {
                M00 = (short)I(m, 0), M01 = (short)I(m, 1), M02 = (short)I(m, 2), M10 = (short)I(m, 3), M11 = (short)I(m, 4), M12 = (short)I(m, 5),
                M20 = (short)I(m, 6), M21 = (short)I(m, 7), M22 = (short)I(m, 8), Tx = I(p, 0), Ty = I(p, 1), Tz = -I(p, 2),
            };
            parts.Drawn(map, index, parent, out var result);
            int[] ours = [.. Rotation(result), result.Tx, result.Ty, result.Tz];
            if (!ours.SequenceEqual(drawn.EnumerateArray().Select(v => v.GetInt32()))) throw new Exception($"{at}: instance {index} drawn [{string.Join(',', ours)}], retail {drawn}.");
            DrawnRows++;
        }
        // Instance 0 as the Yggdrasil task writes it every frame (80090620..80090660 and its RotMatrixYXZ).
        // The init writes the 20.12 place (8008e3f0 / 8008e534); the set-up of a battle's return leaves the placement (8007244c)
        // until the ship's resume runs.
        string kind = f.GetProperty("kind").GetString()!;
        BattlingMatrix? hullOwn = null; string mover = "";
        if (owner.Ship is { } ship && kind != "init")
        {
            var hull = WorldMapShipParts.Hull(ship.Pitch, ship.Heading, ship.Roll, ship.X, ship.Y, ship.Z);
            if (kind == "resume")
            {
                var p0 = owner.Package.Placements[0];
                hull = default; BattlingMath.RotMatrixYXZ((short)p0.RotationX, (short)p0.RotationY, (short)p0.RotationZ, ref hull);
                hull.Tx = p0.X; hull.Ty = p0.Y; hull.Tz = p0.Z;
            }
            // The frame after it runs the ship's resume 8008e4f4 instead of its update, which stores +0x28..+0x30 as they are
            // (8008e524..8008e540, 20.12) and turns instance 0 (8008e614..8008e654).
            else if (_lastKind == "resume") { hull.Tx = ship.X; hull.Ty = ship.Y; hull.Tz = -ship.Z; }
            hullOwn = hull; mover = $"ship state {ship.State:x}";
        }
        // The scripted departure (WorldMapYggdrasil states 0x28..0x2a, 0x30..0x39).
        else if (owner.Departure is { } departure && kind != "init") { hullOwn = departure.Hull(); mover = $"departure state {departure.State:x}"; }
        // A hidden hull (instance 0's +0 set: the dock's 0x21 / 0x22, the surfacing's 0x24) is not drawn, and the states that hide it
        // stop turning it (its matrix keeps the last write): only a drawn hull is compared.
        if (hullOwn is { } && instances.GetProperty("0").GetProperty("hidden").GetInt32() != 0) { HiddenHullRows++; hullOwn = null; }
        if (hullOwn is { } hullMatrix)
        {
            var zero = instances.GetProperty("0");
            int[] mine = [.. Rotation(hullMatrix), hullMatrix.Tx, hullMatrix.Ty, -hullMatrix.Tz];
            int[] retail = [.. zero.GetProperty("matrix").EnumerateArray().Select(v => v.GetInt32()), .. zero.GetProperty("place").EnumerateArray().Select(v => v.GetInt32())];
            if (!mine.SequenceEqual(retail)) throw new Exception($"{at}: instance 0 [{string.Join(',', mine)}], retail [{string.Join(',', retail)}] ({mover}).");
            HullRows++;
            // The parts as the scene draws them: composed over our own instance 0.
            foreach (int index in new[] { 2, 3 })
            {
                var drawn = composed.GetProperty(index.ToString());
                if (drawn.ValueKind == JsonValueKind.Null) continue;
                parts.Drawn(map, index, hullMatrix, out var result);
                int[] full = [.. Rotation(result), result.Tx, result.Ty, result.Tz];
                if (!full.SequenceEqual(drawn.EnumerateArray().Select(v => v.GetInt32()))) throw new Exception($"{at}: instance {index} drawn over our hull [{string.Join(',', full)}], retail {drawn} ({mover}).");
                OwnDrawnRows++;
            }
        }
        _lastKind = kind;
    }

    public static void Report()
    {
        if (ScreenRows + LocalRows > 0) Console.WriteLine($"XENO_WORLDMAP_PARTS_CONTRACT_PASS screen_rows={ScreenRows} local_rows={LocalRows} drawn_rows={DrawnRows} hull_rows={HullRows} own_drawn_rows={OwnDrawnRows} hidden_rows={HiddenRows} hidden_hull_rows={HiddenHullRows}");
    }
}
