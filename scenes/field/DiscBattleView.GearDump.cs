// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System.Text;

namespace Xeno;

// Debug only (facing1): dumps each Gear body's skeleton, controller, view and node transforms for the retail draw oracle.
public partial class DiscBattleView
{
    private int _gearDumpCalls;
    private void DumpGears()
    {
        string? spec = System.Environment.GetEnvironmentVariable("XENO_GEAR_DUMP"); if (spec == null) return;
        int call = _gearDumpCalls++; var parts = spec.Split(':'); string dir = parts[0];
        bool wanted = false; foreach (var t in parts[1].Split(',')) if (int.Parse(t) == call) wanted = true;
        if (!wanted) return;
        var gears = Playback.Gears; if (gears == null) return;
        var v = FrameView(); var sb = new StringBuilder();
        sb.Append("{\"call\":").Append(call).Append(",\"view\":[").Append($"{v[0,0]},{v[0,1]},{v[0,2]},{v[1,0]},{v[1,1]},{v[1,2]},{v[2,0]},{v[2,1]},{v[2,2]},{v.TX},{v.TY},{v.TZ}").Append("],\"gears\":[");
        bool first = true;
        for (int slot = 0; slot < _gearBodies.Length; slot++)
        {
            if (_gearBodies[slot] is not { } body || gears.Controllers[slot] is not { } c) continue;
            var s = c.Skeleton;
            if (!first) sb.Append(','); first = false;
            sb.Append("{\"slot\":").Append(slot).Append(",\"ctrl\":\"").Append(System.Convert.ToHexString(c.Record)).Append("\",\"skel\":\"").Append(System.Convert.ToHexString(s.Records)).Append("\",\"parents\":[").Append(string.Join(",", s.Parents)).Append("],\"chain\":\"");
            for (Node? q = body; q != null && q != Field; q = q.GetParent()) if (q is Node3D q3) sb.Append($"{q3.Name}:{q3.Rotation.Y:0.000}/{q3.Scale.X:0.000} ");
            string aid = slot < Xeno.Combat.BattleState.SlotCount ? Encounter.State[slot].ActorId : "";
            sb.Append($"heading={Field.ActorHeadings.GetValueOrDefault(aid)}\",\"nodes\":[");
            for (int r = 0; r < s.Count; r++)
            {
                Node3D? n = r == 0 ? body : body.FindChild($"Bone{r - 1}", true, false) as Node3D;
                var g = n?.GlobalTransform ?? Transform3D.Identity;
                var b = g.Basis;
                if (r > 0) sb.Append(',');
                sb.Append($"[{b.X.X},{b.Y.X},{b.Z.X},{b.X.Y},{b.Y.Y},{b.Z.Y},{b.X.Z},{b.Y.Z},{b.Z.Z},{g.Origin.X},{g.Origin.Y},{g.Origin.Z},{(n?.FindChild($"Part{r - 1}", false, false) is MeshInstance3D m && m.IsVisibleInTree() ? 1 : 0)}]");
            }
            sb.Append("]}");
        }
        sb.Append("]}");
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, $"gears-{call}.json"), sb.ToString());
    }
}
