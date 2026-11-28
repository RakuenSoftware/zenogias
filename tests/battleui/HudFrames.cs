// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Combat;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno.Tests.BattleUi;

/// <summary>
/// hudframes --cases=FILE: each case of retail_hud_frames.py (the retail interface set-up and per-frame HUD under unicorn)
/// drawn by <see cref="BattleHudFrame"/> from the same battle state; the packets (canonical lines, GPU order) and the VRAM
/// words every textured packet samples (texel rows and CLUT row) must equal the retail ones.
/// </summary>
internal static class HudFrames
{
    public static int Run(XenoDisc disc, string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int cases = 0, packets = 0, texels = 0, failed = 0;
        var overlayTables = new BattleOverlayTables(disc); var bank = new BattleBank(disc);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            string name = item.GetProperty("name").GetString()!;
            var party = new BattleHudMember[3]; var characters = new[] { -1, -1, -1 };
            int turn = item.TryGetProperty("turn", out var tu) ? tu.GetInt32() : -1;
            var skip = item.TryGetProperty("skip", out var sk) ? sk.EnumerateArray().Select(e => e.GetString()!).ToHashSet() : new HashSet<string>();
            var techniques = new BattleHudTechniques[3]; var options = new BattleHudOptions[3]; var ammunition = new (int, int, int, int)[3];
            int index = 0; var mappings = new int[3][]; var enabled = new int[3]; GearCommandPanel? turnPanel = null;
            foreach (var m in item.GetProperty("party").EnumerateArray())
            {
                if (m.ValueKind == JsonValueKind.Null) { index++; continue; }
                int I(string key, int fallback = 0) => m.TryGetProperty(key, out var v) ? v.GetInt32() : fallback;
                bool mounted = m.TryGetProperty("mounted", out var mv) && mv.GetBoolean();
                characters[index] = I("character");
                // 801e5014: the slot's mapping from its loadout (entity +56h), its disabled commands from entity +7ah.
                mappings[index] = overlayTables.Mapping(I("loadout", I("character")), I("character")); enabled[index] = I("disabled");
                GearCommandPanel? panel = null;
                if (mounted && m.TryGetProperty("gear", out var g))
                {
                    int G(string key) => g.TryGetProperty(key, out var v) ? v.GetInt32() : 0;
                    // 8007ff14: the fuel-cost cells from the Gear's first three attack records (+24h), the panel from the latch.
                    var records = bank.GearAttacks(G("gear")); var costs = new int[3];
                    for (int r = 0; r < 3; r++) costs[r] = BitConverter.ToUInt16(records, 0x28 * r + 0x24);
                    mappings[index] = (int[])mappings[index].Clone(); GearTurnCells.Write(mappings[index], costs);
                    if (!GearCommandPanel.Latch(out var values, index, G("gear7c"), G("gear80"), I("fuel"), I("max_fuel", 1), G("engine"), G("scale"), G("trait0"), G("trait2"), I("loadout", I("character")),
                            G("agility"), G("loss"), (uint)I("hp"), (uint)I("max_hp"), G("hyper"), false, G("pilot_level"), G("gear"), G("level")) || !GearCommandPanel.TryBuild(values, out panel))
                        throw new InvalidDataException($"{name}: the Gear panel does not latch.");
                }
                // 8007ff14 builds no panel for character 7.
                if (index == turn && I("character") != 7) turnPanel = panel;
                // The technique list's view of the slot (retail_hud_frames.seed: chi / gear_chi, ep, max_ep, ether).
                {
                    int gearId = m.TryGetProperty("gear", out var gg) && gg.TryGetProperty("gear", out var gi) ? gi.GetInt32() : 0;
                    techniques[index] = new(I("character"), mounted, mounted ? I("gear_chi") : I("chi"), mounted ? bank.GearAttacks(gearId) : bank.CharacterAttacks(I("character")),
                        I("loadout", I("character")), gearId, I("ep"), I("max_ep"), I("ether"), disc.DirectoryFile(35, mounted ? 0 : -1));
                    options[index] = new(I("options"), I("disabled"), gearId, bank.GearAttacks(gearId), disc.DirectoryFile(35, 1));
                }
                if (m.TryGetProperty("ammo", out var am))
                {
                    int Count(int id) => id != 0 && am[2].TryGetProperty(id.ToString(), out var c) ? c.GetInt32() : 0;
                    int first = am[0].GetInt32(), third = am[1].GetInt32();
                    ammunition[index] = (first, Count(first), third, Count(third));
                    // 800802c0..800804e8 (XenogearsCombatRules.CommandTable): character 4's entries 0 and 2 are disabled while its
                    // first / third loaded ammunition's count is 0.
                    if (Count(first) == 0) enabled[index] |= 0x8000;
                    if (Count(third) == 0) enabled[index] |= 0x8000 >> 2;
                }
                party[index] = new(true, I("character"), mounted, mounted ? 2 : 1, I("hp"), I("max_hp"), I("ap_stock"), I("fuel"), I("max_fuel", 1), I("readiness"), I("saved", 100), I("status7c"), I("status84"), I("status86"),
                    State: index == turn ? 1 : 0, Commanding: index == turn);
                index++;
            }
            var source = BattleHudSource.Load(disc, new PsxVram(), characters);
            // The cockpit decoration rolls on the kernel seed (8005a1fc) the oracle recorded at its first decorated frame.
            uint seed = 0;
            if (item.TryGetProperty("pages", out var recorded))
                foreach (var step in recorded.EnumerateArray()) if (step.TryGetProperty("decorated", out var d) && d.GetInt32() != 0) { seed = step.GetProperty("seed").GetUInt32(); break; }
            var frame = new BattleHudFrame(source, seed);
            if (turnPanel != null) frame.Cockpit.BeginTurn(turnPanel);
            // The interface events the oracle ran before its frames (retail_hud_frames.interface_events).
            frame.Labels = source.Labels();
            int set = item.TryGetProperty("enemy_set", out var es) ? es.GetInt32() : 1;
            var setFile = disc.DirectoryFile(13, set * 2);
            var names = setFile.AsSpan(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(setFile.AsSpan(0x30))).ToArray();
            byte[] Name(int index) => BattleInterfaceSource.Entry(names, index) ?? throw new InvalidDataException($"Enemy set {set} has no name {index}.");
            if (item.TryGetProperty("deathblow", out var db))
            {
                frame.Deathblow = source.DeathblowDisplay();
                int slot = db.GetProperty("slot").GetInt32();
                foreach (var step in item.GetProperty("db_steps").EnumerateArray())
                {
                    var codes = step.GetProperty("codes").EnumerateArray().Select(c => (byte)c.GetInt32()).ToArray();
                    var flags = step.GetProperty("disabled").EnumerateArray().Select(c => c.GetInt32()).ToArray();
                    frame.Deathblow.Input(codes, step.GetProperty("triggered").GetInt32(), characters[slot], step.GetProperty("loadout").GetInt32(), step.GetProperty("learned").GetInt32(), k => flags[k] != 0);
                    if (step.GetProperty("triggered").GetInt32() != 0 && frame.Deathblow.Chain >= 0 && frame.Deathblow.Chain != step.GetProperty("chain").GetInt32())
                        Console.WriteLine($"  {name}: chain ours={frame.Deathblow.Chain} retail={step.GetProperty("chain").GetInt32()}");
                }
            }
            if (item.TryGetProperty("gear_deathblow", out var gd))
            {
                frame.Deathblow = source.DeathblowDisplay(); frame.Deathblow.BeginGearTurn();
                int I(string key, int fallback) => gd.TryGetProperty(key, out var v) ? v.GetInt32() : fallback;
                var flags = gd.TryGetProperty("disabled", out var df) ? df.EnumerateArray().Select(c => c.GetInt32()).ToArray() : [0, 0, 0];
                var fuels = gd.TryGetProperty("fuel", out var ff) ? ff.EnumerateArray().Select(c => c.GetInt32()).ToArray() : Enumerable.Range(0, 15).Select(r => 10 * (r + 1)).ToArray();
                bool marked = !gd.TryGetProperty("marked", out var mk) || mk.GetBoolean();
                int step = 0; var steps = item.GetProperty("gear_steps").EnumerateArray().ToArray();
                foreach (var code in gd.GetProperty("inputs").EnumerateArray())
                {
                    int result = frame.Deathblow.GearInput(code.GetInt32(), step, I("level", 0), marked, I("gear", 0), I("abilities", 0), k => flags[k] != 0, row => fuels[row]);
                    if (result != steps[step].GetProperty("result").GetInt32() || frame.Deathblow.Chain != steps[step].GetProperty("chain").GetInt32())
                        Console.WriteLine($"  {name}: step {step} result ours={result} retail={steps[step].GetProperty("result").GetInt32()} chain ours={frame.Deathblow.Chain} retail={steps[step].GetProperty("chain").GetInt32()}");
                    step++;
                }
            }
            if (item.TryGetProperty("enemy_name", out var en)) frame.Labels.EnemyName(Name(en.GetProperty("name").GetInt32()));
            if (item.TryGetProperty("message", out var ms))
            {
                // 80071964 (the message into label 7), 80079e18(7).
                int text = ms.GetInt32();
                frame.Labels.Name(7, BattleInterfaceSource.Entry(source.Messages, text) ?? throw new InvalidDataException($"No battle message {text}."));
                frame.Labels.Show(7);
            }
            if (item.TryGetProperty("attack_names", out var an))
            {
                frame.Labels.BeginTurn();
                foreach (var row in an.GetProperty("rows").EnumerateArray()) frame.Labels.Name(Name(row.GetInt32()));
                if (an.TryGetProperty("show", out var shown)) foreach (var label in shown.EnumerateArray()) frame.Labels.Show(label.GetInt32());
            }
            int mode = item.TryGetProperty("mode", out var mo) ? mo.GetInt32() : 1;
            // The battle's Item list (800d2ce0 / 800d2cb0) the case seeded.
            var places = new int[BattleHudLists.Places]; var counts = new int[BattleHudLists.Places];
            if (item.TryGetProperty("items", out var inventory))
            {
                int place = 0;
                foreach (var pair in inventory.EnumerateArray()) { places[place] = pair[0].GetInt32(); counts[place] = pair[1].GetInt32(); place++; }
            }
            bool hidden = item.TryGetProperty("hidden", out var hi) && hi.GetInt32() != 0;
            // Idle frames before the turn, as the oracle drew them.
            if (turn >= 0 && item.TryGetProperty("idle", out var idle))
            {
                var waiting = party.Select(m => m with { State = 0, Commanding = false }).ToArray();
                for (int i = 0; i < idle.GetInt32(); i++) frame.Draw(waiting, mode, hidden);
            }
            // The turn as the oracle's driver ran it: per frame the turn loop's step (the command area from the state the
            // oracle recorded: page, AP, ring and counter linked), the HUD draw, two frame ticks (8008a9c0(0) and (1)); then
            // the frame drawn once more.
            if (turn >= 0 && item.TryGetProperty("pages", out var pages))
                foreach (var step in pages.EnumerateArray())
                {
                    int page = step.GetProperty("page").GetInt32(); bool open = step.GetProperty("ring").GetInt32() != 0;
                    // work2 + 97h: the AP dividers stay while a list has cleared the ring (work2 + cbh).
                    bool dividers = step.TryGetProperty("dividers", out var dv) && dv.GetInt32() != 0;
                    frame.Command(!open && !dividers ? null
                        : new BattleCommandArea(page, mappings[turn], enabled[turn], page is 0x64 or 0x65, step.GetProperty("ap").GetInt32(), step.GetProperty("turn_ap").GetInt32(), step.GetProperty("counter").GetInt32() != 0, Ring: open));
                    if (step.TryGetProperty("panel", out var shown))
                        frame.Cockpit.Set(shown.GetInt32() != 0, step.GetProperty("decorated").GetInt32() != 0, party[turn].Fuel, party[turn].MaxFuel);
                    if (step.TryGetProperty("buffer", out var buffer) && buffer.GetInt32() != frame.Buffer) throw new InvalidDataException($"{name}: buffer index ours={frame.Buffer} retail={buffer.GetInt32()}.");
                    if (step.TryGetProperty("lists", out var events)) foreach (var e in events.EnumerateArray()) List(frame, e, mode, places, counts, techniques, options, ammunition[turn]);
                    // work2 + c6h and the arrows' flags as the turn step left them.
                    if (step.TryGetProperty("arrows_on", out var on))
                    {
                        frame.Arrows.Enable(on.GetInt32() != 0); int d = 0;
                        foreach (var flag in step.GetProperty("arrows").EnumerateArray()) frame.Arrows.Show(d++, flag.GetInt32() != 0);
                    }
                    // work2 + cbh also gates the command-area gauge.
                    var now = party.Select((m, i) => i == turn ? m with { Commanding = open } : m).ToArray();
                    frame.Draw(now, mode, hidden); frame.Tick(); frame.Tick(); party = now;
                }
            var ours = frame.Draw(party, mode, hidden).Drawn().ToList();
            // Packets linked from a call site the case names as not drawn by this frame (the command pages') are left out.
            var retail = item.GetProperty("packets").EnumerateArray().Where(p => !skip.Contains(p.GetProperty("linker").GetString()!)).ToList();
            var problems = new List<string>();
            if (ours.Count != retail.Count) problems.Add($"packets ours={ours.Count} retail={retail.Count}");
            for (int i = 0; i < Math.Min(ours.Count, retail.Count); i++)
            {
                var ourLines = ours[i].Lines().ToArray(); var retailLines = retail[i].GetProperty("lines").EnumerateArray().Select(l => l.GetString()!).ToArray();
                if (!ourLines.SequenceEqual(retailLines)) { problems.Add($"#{i} ours [{string.Join(" | ", ourLines)}] retail [{string.Join(" | ", retailLines)}]"); continue; }
                packets++;
                if (retail[i].GetProperty("texels") is { ValueKind: JsonValueKind.Object } t)
                {
                    var (rows, clut) = Texels(source.Vram, ours[i].Words);
                    var retailRows = t.GetProperty("rows").EnumerateArray().Select(r => r.GetString()!).ToArray();
                    if (!rows.SequenceEqual(retailRows) || clut != t.GetProperty("clut").GetString()) problems.Add($"#{i} texels differ ({ourLines[0]})");
                    else texels++;
                }
            }
            cases++;
            if (problems.Count == 0) Console.WriteLine($"BATTLE_HUD_FRAME {name} packets={ours.Count} EQUAL");
            else { failed++; Console.WriteLine($"BATTLE_HUD_FRAME {name} DIFFER"); foreach (var p in problems.Take(12)) Console.WriteLine("  " + p); }
        }
        Console.WriteLine($"BATTLE_HUD_FRAMES cases={cases} equal={cases - failed} differ={failed} packets={packets} textured={texels}");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>One list routine the oracle's turn frame ran (retail_hud_frames.LIST_EVENTS), made on <paramref name="lists"/>.</summary>
    private static void List(BattleHudFrame frame, JsonElement e, int mode, int[] places, int[] counts, BattleHudTechniques[]? techniques, BattleHudOptions[]? options, (int, int, int, int) ammunition)
    {
        int A(int i) => e[i].GetInt32();
        var lists = frame.Lists;
        switch (e[0].GetString())
        {
            case "arrows": frame.Arrows.Build(frame.Buffer); break;
            case "reshow": lists.Reshow(A(1), A(2)); break;
            case "ammo": { var (f, fc, t, tc) = ammunition; lists.Ammunition(f, fc, t, tc, mode); break; }
            case "ammo-shown": lists.ShowAmmunition(); break;
            case "ammo-hide": lists.HideAmmunition(A(1) != 0); break;
            case "window": lists.Window(A(1), A(2), A(3), A(4), A(5), mode); break;
            case "close": lists.Close(A(1)); break;
            case "hide": lists.Hide(); break;
            case "hide4": lists.Hide(4); break;
            case "techniques": lists.Techniques(techniques![A(1)]); break;
            case "tech-shown": lists.ShowTechniques(); break;
            case "tech-select": lists.SelectTechnique(A(2), A(3)); break;
            case "tech-dots": lists.TechniqueDots(A(1)); break;
            case "tech-rows": lists.TechniqueRows(A(1)); break;
            case "hide3": lists.Hide(3); break;
            case "options": lists.Options(options![A(1)]); break;
            case "opt-select": lists.SelectOption(A(2)); break;
            case "block": lists.Allocate(); break;
            case "labels": lists.Labels(); break;
            case "bar": lists.Bar(A(1), A(2), A(3), A(4), A(5)); break;
            case "strips": lists.Strips(places, counts); break;
            case "shown": lists.Show(); break;
            case "select": lists.Select(A(1), A(2), places, A(3) != 0); break;
            case "dots": lists.Dots(A(1)); break;
            case "rows": lists.Scroll(A(1)); break;
            case "cursor": lists.Cursor(A(1), A(2), A(3)); break;
            default: throw new InvalidDataException($"Unknown list routine {e[0].GetString()}.");
        }
    }

    /// <summary>The VRAM words a textured packet samples (as the oracle prints them): each texel row over the rectangle the
    /// packet's texels span, then the CLUT row (16 or 256 words).</summary>
    internal static (string[] Rows, string Clut) Texels(PsxVram vram, uint[] w)
    {
        int code = (int)(w[0] >> 24); int[] uvAt = code >= 0x3c ? [2, 5, 8, 11] : [2, 4, 6, 8];
        int clut = (int)(w[2] >> 16), page = (int)(w[uvAt[1]] >> 16 & 0xffff);
        var us = uvAt.Select(i => (int)(w[i] & 0xff)).ToArray(); var vs = uvAt.Select(i => (int)(w[i] >> 8 & 0xff)).ToArray();
        int depth = page >> 7 & 3, px = (page & 15) * 64, py = (page >> 4 & 1) * 256, per = depth switch { 0 => 4, 1 => 2, _ => 1 };
        var rows = new List<string>();
        string Hex(int x0, int x1, int y) { var s = new System.Text.StringBuilder(); for (int x = x0; x <= x1; x++) { ushort word = vram[x, y]; s.Append((word & 0xff).ToString("x2")).Append((word >> 8).ToString("x2")); } return s.ToString(); }
        for (int v = vs.Min(); v <= vs.Max(); v++) rows.Add(Hex(px + us.Min() / per, px + us.Max() / per, py + v));
        int n = depth switch { 0 => 16, 1 => 256, _ => 0 };
        return (rows.ToArray(), n == 0 ? "" : Hex((clut & 0x3f) * 16, (clut & 0x3f) * 16 + n - 1, clut >> 6));
    }
}
