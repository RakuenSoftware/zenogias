// SPDX-License-Identifier: AGPL-3.0-only
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>The collision cases of retail_collision_cases.py inside the actor harness (<see cref="ActorCases"/>): the
/// controlled actor's step 80084158 up to its move, the talk / contact check 8008399c, the followers 800815f0 and the
/// trail write 80081c54.</summary>
internal static class CollisionCases
{
    public static void Prepare(JsonElement item, FieldInterpreter vm, UnboundFieldHost host)
    {
        var c = item.GetProperty("collision"); var actors = item.GetProperty("actors");
        host.PressedButtons = c.GetProperty("pressed").GetInt32(); vm.ContactLatch = c.GetProperty("latch").GetInt32();
        host.PartyActorsSuspended = c.GetProperty("suspended").GetInt32() != 0; vm.ActorsSettled = true; host.ScratchY = null;
        for (int actor = 0; actor < actors.GetArrayLength(); actor++)
        {
            var words = actors[actor]; var state = host.Actor(actor);
            state.Carrier = (byte)words.GetProperty("carrier").GetInt32(); state.Counter3 = (byte)words.GetProperty("counter3").GetInt32();
            state.Material = (int)words.GetProperty("material").GetUInt32(); state.Ground = (short)words.GetProperty("ground").GetInt32();
            var normal = words.GetProperty("normal"); host.Normals[actor] = (normal[0].GetInt32(), normal[1].GetInt32(), normal[2].GetInt32());
            var record = words.GetProperty("carrier_record");
            state.CarrierRecord = ((ushort)record[0].GetInt32(), (ushort)record[1].GetInt32(), (ushort)record[2].GetInt32(), (short)record[3].GetInt32());
        }
        if (c.TryGetProperty("surface", out var surface) && surface.ValueKind == JsonValueKind.Object) PrepareSurfaces(surface, vm, host);
        var trail = c.GetProperty("trail"); int index = 0;
        foreach (var r in trail.GetProperty("records").EnumerateArray())
        {
            var t = vm.Trail.Records[index++];
            t.Flags0 = r.GetProperty("flags0").GetUInt32(); t.Flags4 = r.GetProperty("flags4").GetUInt32();
            var p = r.GetProperty("position"); t.X = (short)p[0].GetInt32(); t.Y = (short)p[1].GetInt32(); t.Z = (short)p[2].GetInt32();
            t.Ground = (ushort)r.GetProperty("ground").GetInt32(); t.Animation = (ushort)r.GetProperty("animation").GetInt32(); t.Direction = (ushort)r.GetProperty("direction").GetInt32();
            var v = r.GetProperty("velocity"); t.VelocityX = v[0].GetInt32(); t.Lift = v[1].GetInt32(); t.VelocityZ = v[2].GetInt32();
            var n = r.GetProperty("normal"); t.NormalX = n[0].GetInt32(); t.NormalY = n[1].GetInt32(); t.NormalZ = n[2].GetInt32();
            t.Material = (int)r.GetProperty("material").GetUInt32(); t.Layer = (byte)r.GetProperty("layer").GetInt32();
        }
        var indexes = trail.GetProperty("index"); for (int slot = 0; slot < 3; slot++) vm.Trail.Index[slot] = indexes[slot].GetInt32();
        vm.Trail.Recorded = trail.GetProperty("recorded").GetInt32(); vm.Trail.FollowersStand = (short)trail.GetProperty("stand").GetInt32(); vm.Trail.KeepUp = (byte)trail.GetProperty("keep_up").GetInt32();
    }

    /// <summary>The surface kind: each surface actor's mesh block, the world angles (800afa54) and the object turn (800b2184).</summary>
    private static void PrepareSurfaces(JsonElement surface, FieldInterpreter vm, UnboundFieldHost host)
    {
        var world = surface.GetProperty("world"); var turn = surface.GetProperty("turn");
        host.Camera.WorldAngleX = (short)world[0].GetInt32(); host.Camera.WorldAngleY = (short)world[1].GetInt32(); host.Camera.WorldAngleZ = (short)world[2].GetInt32();
        vm.ObjectTurnX = (short)turn[0].GetInt32(); vm.ObjectTurnY = (short)turn[1].GetInt32(); vm.ObjectTurnZ = (short)turn[2].GetInt32();
        var blocks = new System.Collections.Generic.Dictionary<int, Xeno.Disc.FieldModelBlock>();
        foreach (var mesh in surface.GetProperty("meshes").EnumerateObject())
        {
            var vertices = mesh.Value.GetProperty("vertices").EnumerateArray().SelectMany(v => v.EnumerateArray().Select(e => (short)e.GetInt32())).ToArray();
            var primitives = new System.Collections.Generic.List<Xeno.Disc.FieldPrimitive>();
            foreach (var record in mesh.Value.GetProperty("records").EnumerateArray())
            {
                int type = record[0].GetInt32();
                foreach (var p in record[1].EnumerateArray())
                {
                    var i = p.EnumerateArray().Select(e => (ushort)e.GetInt32()).Concat(new ushort[] { 0 }).ToArray();
                    primitives.Add(new(type, (type & 8) != 0 ? 4 : 3, false, false, false, false, false, i[0], i[1], i[2], i[3], 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
                }
            }
            blocks[int.Parse(mesh.Name)] = new() { Flags = 0, Vertices = vertices, Normals = [], SeparateNormals = false, Morphs = [], Primitives = primitives.ToArray() };
        }
        vm.ObjectModel = actor => blocks.TryGetValue(actor, out var block) ? block : null;
    }

    private static string _commits = "";

    public static void Run(JsonElement item, FieldInterpreter vm, UnboundFieldHost host)
    {
        var c = item.GetProperty("collision"); int controlled = item.GetProperty("controlled").GetInt32(); _commits = "";
        switch (c.GetProperty("kind").GetString())
        {
            case "step" or "surface":
                var (top, count, moves) = vm.ControlledContacts(controlled);
                if (moves) _commits = $"{controlled},{top},{count}";
                break;
            case "talk": vm.TalkContact(controlled); break;
            case "follow": vm.Followers(); break;
            case "record": vm.RecordTrail(c.GetProperty("actor").GetInt32()); break;
        }
    }

    public static string? Compare(JsonElement item, FieldInterpreter vm, UnboundFieldHost host)
    {
        host.Calls.RemoveAll(call => call.StartsWith("face(", System.StringComparison.Ordinal));   // 80081f80 runs live in the oracle
        var after = item.GetProperty("after").GetProperty("collision"); var words = after.GetProperty("actors");
        for (int actor = 0; actor < words.GetArrayLength(); actor++)
        {
            var w = words[actor]; var state = host.Actor(actor);
            if (w.GetProperty("carrier").GetInt32() != state.Carrier) return $"actor {actor} +0x74 retail {w.GetProperty("carrier").GetInt32():x}, runtime {state.Carrier:x}";
            if (w.GetProperty("counter3").GetInt32() != state.Counter3) return $"actor {actor} +0xe3 retail {w.GetProperty("counter3").GetInt32():x}, runtime {state.Counter3:x}";
            var r = w.GetProperty("record").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var record = state.CarrierRecord!.Value;
            if (r[0] != record.X || r[1] != record.Y || r[2] != record.Z || r[3] != record.Distance) return $"actor {actor} +0x110 record retail [{string.Join(',', r)}], runtime {record}";
            if (w.TryGetProperty("normal", out var normal) && item.GetProperty("collision").GetProperty("kind").GetString() == "surface")
            {
                var n = host.SurfaceNormal(actor);
                if (normal[0].GetInt32() != n.X || normal[1].GetInt32() != n.Y || normal[2].GetInt32() != n.Z) return $"actor {actor} +0x50 normal retail [{normal}], runtime {n}";
            }
        }
        // 1f8000aa after 80083288's RotTrans calls (8004a564), absent from older case files.
        if (after.TryGetProperty("scratch_y", out var scratch))
        {
            int? expected = scratch.ValueKind == JsonValueKind.Null ? null : scratch.GetInt32();
            if (expected != host.ScratchY) return $"1f8000aa retail {expected?.ToString() ?? "unwritten"}, runtime {host.ScratchY?.ToString() ?? "unwritten"}";
        }
        string retail = string.Join(' ', after.GetProperty("commits").EnumerateArray().Select(a => string.Join(',', a.EnumerateArray().Select(e => e.GetInt32()))));
        if (retail != _commits) return $"80084a40 retail [{retail}], runtime [{_commits}]";
        if (after.GetProperty("latch").GetInt32() != vm.ContactLatch) return $"800adf64 retail {after.GetProperty("latch").GetInt32()}, runtime {vm.ContactLatch}";
        var index = after.GetProperty("index");
        for (int slot = 0; slot < 3; slot++) if (index[slot].GetInt32() != vm.Trail.Index[slot]) return $"800b2360 slot {slot} retail {index[slot].GetInt32()}, runtime {vm.Trail.Index[slot]}";
        if (after.GetProperty("recorded").GetInt32() != vm.Trail.Recorded) return $"800c3910 retail {after.GetProperty("recorded").GetInt32()}, runtime {vm.Trail.Recorded}";
        int at = 0;
        foreach (var r in after.GetProperty("trail").EnumerateArray())
        {
            var t = vm.Trail.Records[at];
            var p = r.GetProperty("position"); var v = r.GetProperty("velocity"); var n = r.GetProperty("normal");
            bool same = r.GetProperty("flags0").GetUInt32() == t.Flags0 && r.GetProperty("flags4").GetUInt32() == t.Flags4 && p[0].GetInt32() == t.X && p[1].GetInt32() == t.Y && p[2].GetInt32() == t.Z
                && r.GetProperty("ground").GetInt32() == t.Ground && r.GetProperty("animation").GetInt32() == t.Animation && r.GetProperty("direction").GetInt32() == t.Direction
                && v[0].GetInt32() == t.VelocityX && v[1].GetInt32() == t.Lift && v[2].GetInt32() == t.VelocityZ && n[0].GetInt32() == t.NormalX && n[1].GetInt32() == t.NormalY && n[2].GetInt32() == t.NormalZ
                && (int)r.GetProperty("material").GetUInt32() == t.Material && r.GetProperty("layer").GetInt32() == t.Layer;
            if (!same) return $"trail record {at} retail {r}, runtime flags {t.Flags0:x}/{t.Flags4:x} at ({t.X},{t.Y},{t.Z}) ground {t.Ground} animation {t.Animation} direction {t.Direction:x} velocity ({t.VelocityX},{t.Lift},{t.VelocityZ}) normal ({t.NormalX},{t.NormalY},{t.NormalZ}) material {t.Material:x} layer {t.Layer}";
            at++;
        }
        return null;
    }
}
