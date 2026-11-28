// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Combat;
using Xeno.Disc;
using Xeno.Field;
using Xeno.Menu;

namespace Xeno.Tests.BattleUi;

/// <summary>
/// hitnumbers --cases=FILE: each case of retail_hit_numbers.py (800bd2e4 and the object passes of the battle frame under
/// unicorn) run through <see cref="BattleDamageDisplays"/> (the same dispatches at the same frames, one update pass per frame
/// newest first, the kernel random from the case's seed); each pass's objects, the routine each runs and every kernel random
/// draw must come in retail's order (the case's "updates" log) and drawn by <see cref="BattleHitDrawing"/> with the case's camera, GTE offset and
/// screen distance; the world entry's packets (canonical lines, GPU order) and the VRAM words they sample must equal retail's.
/// </summary>
internal static class HitNumbers
{
    public static int Run(XenoDisc disc, string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var source = BattleHudSource.Load(disc, new PsxVram(), [0, -1, -1]);
        var tables = new BattleHitTables(new BattleOverlayTables(disc));
        int cases = 0, failed = 0, packets = 0, texels = 0, draws = 0, updatesCompared = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            string name = item.GetProperty("name").GetString()!;
            var c = item.GetProperty("camera").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var camera = new GteMatrix((short)c[0], (short)c[1], (short)c[2], (short)c[3], (short)c[4], (short)c[5], (short)c[6], (short)c[7], (short)c[8], c[9], c[10], c[11]);
            var offset = item.GetProperty("offset"); int ofx = offset[0].GetInt32(), ofy = offset[1].GetInt32(), h = item.GetProperty("h").GetInt32();
            var bodies = new HitBody?[BattleState.SlotCount];
            foreach (var b in item.GetProperty("bodies").EnumerateObject())
            {
                var p = b.Value.GetProperty("position");
                bodies[int.Parse(b.Name)] = new HitBody(p[0].GetInt32(), p[1].GetInt32(), p[2].GetInt32(), b.Value.TryGetProperty("side", out var side) && side.GetBoolean());
            }
            uint seed = item.TryGetProperty("seed", out var sd) ? (uint)sd.GetInt32() : 0x1234;
            int attacker = item.TryGetProperty("attacker", out var at) ? at.GetInt32() : 0;
            var world = new XenoWorld(); world.Roster.AddInactive(new(0)); world.Roster.SetActive([0]); foreach (var fielded in world.Roster.Active) fielded.Available = true;
            var battle = world.BeginBattle();
            for (int slot = 3; slot < BattleState.SlotCount; slot++) if (bodies[slot] != null) battle[slot].SetEnemy(new(20 + slot));
            var displays = battle.Displays;
            List<string>? log = null;
            displays.Random = () => { log?.Add("rand"); seed = unchecked(seed * 1103515245u + 12345u); return (int)(seed >> 16 & 0x7fff); };
            void Dispatch(JsonElement hits)
            {
                var row = new DamagePacket[BattleState.SlotCount];
                for (int slot = 0; slot < row.Length; slot++) row[slot] = new() { Type = -1, Amount = 0, Total = 0, TotalKind = 0xff };
                foreach (var hit in hits.EnumerateObject())
                    row[int.Parse(hit.Name)] = new() { Type = hit.Value.GetProperty("kind").GetInt32(), Amount = hit.Value.GetProperty("amount").GetInt32(), Total = hit.Value.GetProperty("total").GetInt32(), TotalKind = hit.Value.GetProperty("total_kind").GetInt32() };
                displays.Dispatch(battle, attacker, row, slot => bodies[slot]);
            }
            Dispatch(item.GetProperty("hits"));
            var later = item.TryGetProperty("later", out var l) ? l.EnumerateObject().ToDictionary(p => int.Parse(p.Name), p => p.Value) : new();
            int frames = item.GetProperty("frames").GetInt32();
            var problems = new List<string>();
            var retailUpdates = item.TryGetProperty("updates", out var u) ? u.EnumerateArray().Select(f => f.EnumerateArray().Select(e => e.GetString()!).ToArray()).ToArray() : null;
            for (int frame = 0; frame < frames; frame++)
            {
                // One update pass (8001c964) as the battle frame runs it: the objects newest first, each logged with the routine
                // it runs and the kernel random draws it makes, against retail's log of the same pass.
                log = new List<string>();
                var serials = new List<long>(); displays.Collect(serials); serials.Sort(static (a, b) => b.CompareTo(a));
                foreach (long serial in serials)
                {
                    int slot = Enumerable.Range(0, BattleState.SlotCount).FirstOrDefault(s => (displays.ActiveMask & (1 << s)) != 0 && displays[s].Order == serial, -1);
                    log.Add(slot >= 0 ? displays[slot].Stage switch { HitStage.Drift => "drift", HitStage.Hold => "hold", HitStage.Fade => "fade", _ => "miss" } : "copy");
                    displays.Update(serial);
                }
                displays.EndPass();
                if (retailUpdates != null && (frame >= retailUpdates.Length || !log.SequenceEqual(retailUpdates[frame])))
                    problems.Add($"frame {frame} updates ours [{string.Join(' ', log)}] retail [{(frame < retailUpdates.Length ? string.Join(' ', retailUpdates[frame]) : "-")}]");
                draws += log.Count(e => e == "rand"); log = null;
                if (later.TryGetValue(frame, out var hits)) Dispatch(hits);
            }
            if (retailUpdates != null) updatesCompared += frames;
            var ours = new List<MenuPacket>();
            BattleHitDrawing.Draw(displays, source.Glyphs, tables, camera, ofx, ofy, h, ours);
            world.EndBattle();
            var retail = item.GetProperty("packets").EnumerateArray().ToList();
            if (ours.Count != retail.Count) problems.Add($"packets ours={ours.Count} retail={retail.Count}");
            for (int i = 0; i < Math.Min(ours.Count, retail.Count); i++)
            {
                var ourLines = ours[i].Lines().ToArray(); var retailLines = retail[i].GetProperty("lines").EnumerateArray().Select(x => x.GetString()!).ToArray();
                if (!ourLines.SequenceEqual(retailLines)) { problems.Add($"#{i} ours [{string.Join(" | ", ourLines)}] retail [{string.Join(" | ", retailLines)}]"); continue; }
                packets++;
                if (retail[i].GetProperty("texels") is { ValueKind: JsonValueKind.Object } t)
                {
                    var (rows, clut) = HudFrames.Texels(source.Vram, ours[i].Words);
                    if (!rows.SequenceEqual(t.GetProperty("rows").EnumerateArray().Select(r => r.GetString()!)) || clut != t.GetProperty("clut").GetString()) problems.Add($"#{i} texels differ ({ourLines[0]})");
                    else texels++;
                }
            }
            cases++;
            if (problems.Count == 0) Console.WriteLine($"BATTLE_HIT_NUMBERS_CASE {name} packets={ours.Count} EQUAL");
            else { failed++; Console.WriteLine($"BATTLE_HIT_NUMBERS_CASE {name} DIFFER"); foreach (var p in problems.Take(8)) Console.WriteLine("  " + p); }
        }
        Console.WriteLine($"BATTLE_HIT_NUMBERS cases={cases} equal={cases - failed} differ={failed} packets={packets} textured={texels} update_passes={updatesCompared} random_draws={draws}");
        return failed == 0 ? 0 : 1;
    }
}
